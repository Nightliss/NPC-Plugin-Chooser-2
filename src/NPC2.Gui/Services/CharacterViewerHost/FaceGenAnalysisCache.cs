using System.Security.Cryptography;
using Mutagen.Bethesda.Plugins;
using NPC2.Core.Models;
using NPC2.Core.Services;
using NPC2.Core.Services.ModIssues;
using NPC2.Gui.ViewModels;
using SkyRender;
using SkyRender.Character;

namespace NPC2.Gui.Services.CharacterViewerHost;

/// <summary>
/// SHA-keyed lazy cache for FaceGen-NIF stats (vertex / triangle / shape /
/// file-size totals) feeding the per-tile overlay on the NPCs tab. Each entry
/// is stamped with the source NIF's SHA256 at capture time; an outdated entry
/// triggers a fresh parse. Persists via <see cref="Settings.FaceGenAnalysisCache"/>
/// and <see cref="ISettingsSaveRequester.RequestThrottledSave"/>.
///
/// <para>SHA rather than path or mtime: BSA extracts land in a per-call temp
/// dir, so neither is stable across (mod, NPC) pairs.</para>
/// </summary>
public sealed class FaceGenAnalysisCache
{
    private readonly Settings _settings;
    private readonly Lazy<ISettingsSaveRequester> _saveRequester;
    private readonly NpcMeshResolver _resolver;
    private readonly BsaHandler _bsaHandler;
    private readonly NifMeshBuilder _meshBuilder;
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<ModSettingViewModel, ModelSnapshot> _models = new();

    public FaceGenAnalysisCache(
        Settings settings,
        Lazy<ISettingsSaveRequester> saveRequester,
        NpcMeshResolver resolver,
        BsaHandler bsaHandler,
        CharacterPreviewCache previewCache)
    {
        _settings = settings;
        _saveRequester = saveRequester;
        _resolver = resolver;
        _bsaHandler = bsaHandler;
        _meshBuilder = previewCache.MeshBuilder;
    }

    /// <summary>Get-or-compute stats for the (mod, NPC) pair. Returns null
    /// when no FaceGen NIF can be located (uninstalled mod, missing FaceGen
    /// geometry, etc.). Safe to call from a worker thread — does its own
    /// SHA + NIF parse synchronously; the caller is expected to be inside
    /// a <c>Task.Run</c> already.</summary>
    public NifMeshBuilder.FaceGenStats? Get(ModSettingViewModel modSetting, FormKey npcFormKey,
        bool measureGeometry, CancellationToken ct = default)
    {
        if (modSetting == null || npcFormKey.IsNull)
        {
            return null;
        }

        ct.ThrowIfCancellationRequested();

        ModSetting model = ModelFor(modSetting);
        string? extractDir = null;
        try
        {
            string? nifPath;
            try
            {
                nifPath = LocateNif(model, npcFormKey, out extractDir);
            }
            catch
            {
                return null;
            }

            if (nifPath == null || !ResolvedFiles.FileExists(nifPath))
            {
                return null;
            }

            ct.ThrowIfCancellationRequested();

            string sha;
            try { sha = ComputeSha256(nifPath); }
            catch { return null; }

            string key = MakeKey(modSetting, npcFormKey);

            // A size-only entry cannot serve a geometry request.
            if (_settings.FaceGenAnalysisCache.TryGetValue(key, out CachedFaceGenStats? cached)
                && string.Equals(cached.Sha, sha, StringComparison.OrdinalIgnoreCase)
                && (cached.MeasuredGeometry || !measureGeometry))
            {
                return new NifMeshBuilder.FaceGenStats(
                    LoadOk: cached.MeasuredGeometry || cached.FileSizeBytes > 0,
                    TotalVertices: cached.Vertices,
                    TotalTriangles: cached.Triangles,
                    ShapeCount: cached.Shapes,
                    FileSizeBytes: cached.FileSizeBytes);
            }

            ct.ThrowIfCancellationRequested();
            NifMeshBuilder.FaceGenStats stats = _meshBuilder.AnalyzeFaceGen(nifPath, measureGeometry);

            _settings.FaceGenAnalysisCache[key] = new CachedFaceGenStats
            {
                Sha = sha,
                Vertices = stats.TotalVertices,
                Triangles = stats.TotalTriangles,
                Shapes = stats.ShapeCount,
                FileSizeBytes = stats.FileSizeBytes,
                MeasuredGeometry = measureGeometry && stats.LoadOk,
            };
            _saveRequester.Value.RequestThrottledSave();

            return stats;
        }
        finally
        {
            if (extractDir != null)
            {
                try { AppFiles.DeleteDirectory(extractDir, recursive: true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    private ModSetting ModelFor(ModSettingViewModel modSetting)
    {
        string signature = string.Join('|', modSetting.CorrespondingFolderPaths.Concat(modSetting.CorrespondingModKeys.Select(k => k.FileName.String)));
        lock (_models)
        {
            if (_models.TryGetValue(modSetting, out ModelSnapshot? snapshot) && snapshot.Signature == signature)
            {
                return snapshot.Model;
            }

            ModelSnapshot fresh = new(signature, modSetting.SaveToModel());
            _models.AddOrUpdate(modSetting, fresh);
            return fresh.Model;
        }
    }

    private sealed record ModelSnapshot(string Signature, ModSetting Model);

    private string? LocateNif(ModSetting model, FormKey npcFormKey, out string? extractDir)
    {
        extractDir = null;
        FormKey appearanceKey = _resolver.ResolveAppearanceNpcKey(npcFormKey, model);
        string relPath = "meshes\\" + Auxilliary.GetFaceGenSubPathStrings(appearanceKey).MeshPath;

        for (int i = model.CorrespondingFolderPaths.Count - 1; i >= 0; i--)
        {
            string? loose = CaseInsensitivePath.ResolveFile(model.CorrespondingFolderPaths[i], relPath);
            if (loose != null)
            {
                return loose;
            }
        }

        if (!_bsaHandler.FileExists(relPath, model.CorrespondingModKeys, out _, out string? bsaPath) || bsaPath == null)
        {
            return null;
        }

        extractDir = Path.Combine(Path.GetTempPath(), "NPC2", Guid.NewGuid().ToString("N"));
        string dest = Path.Combine(extractDir, Path.GetFileName(relPath));
        AppFiles.CreateDirectory(extractDir);
        (bool ok, _) = Task.Run(() => _bsaHandler.ExtractFileAsync(bsaPath, relPath, dest)).GetAwaiter().GetResult();
        return ok ? dest : null;
    }

    /// <summary>Removes every cached entry. Hooked up to a "Clear FaceGen
    /// Analysis Cache" button in Settings.</summary>
    public void Clear()
    {
        if (_settings.FaceGenAnalysisCache.Count == 0)
        {
            return;
        }

        _settings.FaceGenAnalysisCache.Clear();
        _saveRequester.Value.RequestThrottledSave();
    }

    private static string MakeKey(ModSettingViewModel modSetting, FormKey npcFormKey)
    {
        return modSetting.DisplayName + "|" + npcFormKey.ToString();
    }

    private static string ComputeSha256(string filePath)
    {
        using var sha256 = SHA256.Create();
        using FileStream stream = ResolvedFiles.OpenRead(filePath);
        byte[] hash = sha256.ComputeHash(stream);
        return Convert.ToHexStringLower(hash);
    }
}
