using System.Diagnostics;
using Mutagen.Bethesda.Plugins;
using Newtonsoft.Json;
using NPC2.Core.Models;
using NPC2.Core.Services;
using NPC2.Core.Services.Mugshots;
using NPC2.Core.Services.Ui;
using NPC2.Gui.ViewModels;

namespace NPC2.Gui.Services.CharacterViewerHost;

public enum GenerationSource
{
    None,
    FaceFinderCache,
    FaceFinderDownload,
    /// <summary>
    /// FaceFinder confirmed the API has a mugshot for this NPC, but the
    /// caller asked us not to download the bytes — used by the batch flow
    /// when <see cref="Settings.CacheFaceFinderImages"/> is off, so the
    /// roundtrip-per-NPC cost still buys availability info (skipping local
    /// generation for NPCs FaceFinder will serve at view time) without
    /// burning bandwidth on bytes nobody persists or displays.
    /// </summary>
    FaceFinderAvailable,
    InternalRenderer,
}

/// <summary>
/// Outcome of a single-NPC mugshot generation attempt.
/// <para><see cref="Generated"/> = a new file was written this call.
/// <see cref="AlreadyCurrent"/> = an up-to-date file already existed and was
/// reused. Either of those two means the NPC has a mugshot at
/// <see cref="OutputPath"/>; <see cref="Source"/> tells the caller which
/// pipeline produced it. <see cref="Source"/> = <see cref="GenerationSource.None"/>
/// means nothing was produced (caller should try the next pipeline or skip).</para>
/// </summary>
public sealed record GenerationResult(
    bool Generated,
    bool AlreadyCurrent,
    string? OutputPath,
    GenerationSource Source,
    IReadOnlyList<string> MissingMeshes,
    IReadOnlyList<string> MissingTextures,
    string? FaceFinderExternalUrl,
    byte[]? InMemoryImageBytes)
{
    public static readonly GenerationResult None = new(
        Generated: false,
        AlreadyCurrent: false,
        OutputPath: null,
        Source: GenerationSource.None,
        MissingMeshes: Array.Empty<string>(),
        MissingTextures: Array.Empty<string>(),
        FaceFinderExternalUrl: null,
        InMemoryImageBytes: null);

    /// <summary>A FaceGen-vs-records mismatch reason (dark-face risk) detected at
    /// render time, or read back from a cached PNG's metadata. Null when none.
    /// Non-positional so the many existing constructor call sites are unaffected.</summary>
    public string? FaceGenMismatch { get; init; }

    /// <summary>Stale-physics-config notices (an attire mesh links an SMP/HDT
    /// physics XML that doesn't exist) detected at render time, or read back
    /// from a cached PNG's staleness-neutral metadata key. Informational only:
    /// the render is correct, so these never count as missing assets and never
    /// re-stale the mugshot. Non-positional like <see cref="FaceGenMismatch"/>
    /// so existing constructor call sites are unaffected.</summary>
    public IReadOnlyList<string> PhysicsConfigNotices { get; init; } = Array.Empty<string>();

    /// <summary>Missing outfit/headgear assets (attire-override meshes that didn't
    /// resolve/render, plus attire textures the override build couldn't decode),
    /// detected at render time or read back from a cached PNG's metadata. Unlike
    /// <see cref="PhysicsConfigNotices"/> these are real missing assets — they route
    /// to the outfit-asset icon and are re-render-eligible. Non-positional so
    /// existing constructor call sites are unaffected.</summary>
    public IReadOnlyList<string> MissingOutfitAssets { get; init; } = Array.Empty<string>();

    /// <summary>Non-vanilla assets the render pulled from the data folder because
    /// they weren't in the mod's Corresponding Mod Folders (runtime dependencies —
    /// whichever mod supplies them must stay activated), detected at render time
    /// or read back from a cached PNG's staleness-neutral metadata key. Like
    /// <see cref="PhysicsConfigNotices"/> these are informational: the render is
    /// correct, they never count as missing assets, and they never re-stale the
    /// mugshot. Non-positional so existing constructor call sites are unaffected.</summary>
    public IReadOnlyList<string> DataFolderAssets { get; init; } = Array.Empty<string>();

    public bool ProducedFile => OutputPath != null && (Generated || AlreadyCurrent);
    public bool ProducedAnything => ProducedFile || InMemoryImageBytes != null;
}

/// <summary>
/// File-producing core of the per-NPC mugshot pipeline (FaceFinder cache, FaceFinder API, internal
/// renderer), shared by the NPCs-menu tiles and the "Generate All Mugshots" batch. Touches no UI state.
/// </summary>
public sealed class BatchMugshotGenerator
{
    private volatile bool _rendererUnavailable;
    private readonly Settings _settings;
    private readonly InternalMugshotGenerator _internalGenerator;
    private readonly FaceFinderClient _faceFinderClient;
    private readonly MugshotStalenessChecker _stalenessChecker;
    private readonly GeneratedMugshotTracker _autoGenTracker;
    private readonly FaceFinderCacheTracker _faceFinderTracker;
    private readonly EventLogger _eventLogger;
    private readonly NPC2.Core.Services.OutfitDistribution.OutfitDisplayResolver _outfitDisplayResolver;
    private readonly NPC2.Core.Services.CharacterViewerHost.Adapters.NpcChooserBsaProviderAdapter _bsaAdapter;
    private readonly IUiThread _uiThread;

    public BatchMugshotGenerator(
        Settings settings,
        InternalMugshotGenerator internalGenerator,
        FaceFinderClient faceFinderClient,
        MugshotStalenessChecker stalenessChecker,
        GeneratedMugshotTracker autoGenTracker,
        FaceFinderCacheTracker faceFinderTracker,
        EventLogger eventLogger,
        NPC2.Core.Services.OutfitDistribution.OutfitDisplayResolver outfitDisplayResolver,
        NPC2.Core.Services.CharacterViewerHost.Adapters.NpcChooserBsaProviderAdapter bsaAdapter,
        IUiThread uiThread)
    {
        _bsaAdapter = bsaAdapter;
        _uiThread = uiThread;
        _settings = settings;
        _internalGenerator = internalGenerator;
        _faceFinderClient = faceFinderClient;
        _stalenessChecker = stalenessChecker;
        _autoGenTracker = autoGenTracker;
        _faceFinderTracker = faceFinderTracker;
        _eventLogger = eventLogger;
        _outfitDisplayResolver = outfitDisplayResolver;
    }

    /// <summary>Builds the lazy depicted-outfit identity provider the
    /// staleness checker uses for v12+ PNGs. Resolves against the persisted
    /// ModSetting named by <paramref name="modDisplayName"/>;
    /// <paramref name="targetNpcFormKey"/> is the patch target (null = the
    /// rendered NPC is its own target).</summary>
    private Func<string> MakeOutfitIdentityProvider(
        FormKey npcFormKey, FormKey? targetNpcFormKey, string modDisplayName)
    {
        return () =>
        {
            ModSetting? sourceMod = _settings.ModSettings.FirstOrDefault(m => m.DisplayName == modDisplayName);
            (bool includeOutfit, bool _) = _settings.GetEffectiveAttireFlags(npcFormKey);
            return _outfitDisplayResolver.ResolveForDisplay(
                       targetNpcFormKey ?? npcFormKey, npcFormKey, sourceMod, includeOutfit).IdentityStamp
                   + _outfitDisplayResolver.ComputeWigIdentitySuffix(npcFormKey, sourceMod, includeOutfit,
                       targetNpcFormKey);
        };
    }

    /// <summary>
    /// Computes the per-mod mugshot folder root (one level above the
    /// FormKey-named PNG). Used by the per-NPC VM to register the folder on
    /// the associated mod's MugShotFolderPaths after a successful render.
    /// </summary>
    public static string GetAutoGenModFolder(Settings settings, string modName)
    {
        return Path.Combine(Settings.GetEffectiveAutogenMugshotsFolder(settings), modName);
    }

    public static string GetAutoGenSavePath(Settings settings, string modName, FormKey npcFormKey)
    {
        return Path.Combine(
            GetAutoGenModFolder(settings, modName),
            npcFormKey.ModKey.ToString(),
            $"{npcFormKey.ID:X8}.png");
    }

    /// <summary>
    /// Per-mod FaceFinder cache root (one level above the FormKey-named
    /// PNG/WEBP). Used by the per-NPC VM to register the folder on the
    /// associated mod's MugShotFolderPaths after a successful download or
    /// cache hit, so the file is discoverable by the mugshot lookup on the
    /// next NPC switch and on subsequent app launches.
    /// </summary>
    public static string GetFaceFinderModFolder(Settings settings, string modName)
    {
        return Path.Combine(Settings.GetEffectiveFaceFinderMugshotsFolder(settings), modName);
    }

    private static string GetFaceFinderBaseSavePath(Settings settings, string modName, FormKey npcFormKey)
    {
        return Path.Combine(
            GetFaceFinderModFolder(settings, modName),
            npcFormKey.ModKey.ToString(),
            $"{npcFormKey.ID:X8}");
    }

    /// <summary>Cheap check used by tile VMs on construction: returns true
    /// (and the path) when a FaceFinder-cached image exists for this NPC+mod
    /// AND its sidecar metadata is parseable. Sidecar-less caches are
    /// treated as fresh — same policy as <see cref="FaceFinderClient.IsCacheStaleAsync"/>'s
    /// "no metadata = preserve" branch (manually-downloaded files). No HTTP
    /// call. Used to skip the priority loop's HTTP staleness roundtrip when
    /// the user revisits an NPC whose FaceFinder image is already cached.
    /// </summary>
    public bool TryGetExistingFreshFaceFinderPath(
        FormKey npcFormKey, string modName, out string? path)
    {
        path = null;
        if (!_settings.UseFaceFinderFallback)
        {
            return false;
        }

        if (!_settings.CacheFaceFinderImages)
        {
            return false;
        }

        string baseSavePath = GetFaceFinderBaseSavePath(_settings, modName, npcFormKey);
        string? existing = Auxilliary.FindExistingCachedImage(baseSavePath);
        if (existing == null)
        {
            return false;
        }

        string metadataPath = existing + FaceFinderClient.MetadataFileExtension;
        if (!AppFiles.FileExists(metadataPath))
        {
            path = existing;
            return true;
        }

        try
        {
            string json = AppFiles.ReadAllText(metadataPath);
            FaceFinderClient.FaceFinderMetadata? metadata = JsonConvert.DeserializeObject<FaceFinderClient.FaceFinderMetadata>(json);
            if (metadata != null && metadata.Source == "FaceFinder")
            {
                path = existing;
                return true;
            }
        }
        catch
        {
            // Corrupt sidecar — fall through and let the priority loop's
            // API path re-validate.
        }
        return false;
    }

    /// <summary>Uses the local FaceFinder cache when current, otherwise queries the API. With
    /// <paramref name="downloadBytesIfHit"/> false the download is skipped and the result is
    /// <see cref="GenerationSource.FaceFinderAvailable"/>; otherwise the bytes are persisted
    /// (<see cref="Settings.CacheFaceFinderImages"/> on) or returned in <see cref="GenerationResult.InMemoryImageBytes"/>.</summary>
    public async Task<GenerationResult> TryFaceFinderAsync(
        FormKey npcFormKey, string modName, CancellationToken token,
        bool downloadBytesIfHit = true)
    {
        if (!_settings.UseFaceFinderFallback)
        {
            return GenerationResult.None;
        }

        try
        {
            string baseSavePath = GetFaceFinderBaseSavePath(_settings, modName, npcFormKey);

            // Cache check first — staleness is decided per-file via API
            // metadata sidecar so we don't spend an HTTP roundtrip on
            // already-current images.
            string? existingCachedFile = Auxilliary.FindExistingCachedImage(baseSavePath);
            string? metaExternalUrl = null;
            if (_settings.CacheFaceFinderImages && existingCachedFile != null)
            {
                FaceFinderClient.FaceFinderMetadata? metadata = await FaceFinderClient.ReadMetadataAsync(existingCachedFile);
                metaExternalUrl = metadata?.ExternalUrl;

                bool isStale = await _faceFinderClient.IsCacheStaleAsync(
                    existingCachedFile, npcFormKey, modName);
                if (!isStale)
                {
                    return new GenerationResult(
                        Generated: false,
                        AlreadyCurrent: true,
                        OutputPath: existingCachedFile,
                        Source: GenerationSource.FaceFinderCache,
                        MissingMeshes: Array.Empty<string>(),
                        MissingTextures: Array.Empty<string>(),
                        FaceFinderExternalUrl: metaExternalUrl,
                        InMemoryImageBytes: null);
                }
            }

            // No fresh cache — query the API and (if requested) write to disk.
            FaceFinderResult? faceData = await _faceFinderClient.GetFaceDataAsync(npcFormKey, modName);
            if (faceData == null || string.IsNullOrWhiteSpace(faceData.ImageUrl))
            {
                return GenerationResult.None;
            }

            // Availability-only short-circuit: caller wants the API's answer
            // (so it can skip local generation for NPCs FaceFinder will serve
            // at view time) but doesn't want us to download the bytes — used
            // by the batch when CacheFaceFinderImages is off, where there's
            // nothing to persist and nothing to display this session.
            if (!downloadBytesIfHit)
            {
                return new GenerationResult(
                    Generated: false,
                    AlreadyCurrent: false,
                    OutputPath: null,
                    Source: GenerationSource.FaceFinderAvailable,
                    MissingMeshes: Array.Empty<string>(),
                    MissingTextures: Array.Empty<string>(),
                    FaceFinderExternalUrl: faceData.ExternalUrl,
                    InMemoryImageBytes: null);
            }

            using var client = new HttpClient();
            byte[] imageData = await client.GetByteArrayAsync(faceData.ImageUrl, token);

            string? finalSavePath = null;
            if (_settings.CacheFaceFinderImages)
            {
                // Unrecognized bytes (e.g. an HTML error page) throw, as ImageSharp's DetectFormat did,
                // rather than being cached under an image extension.
                string extension = ImageHeaderReader.DetectExtension(imageData)
                                ?? throw new NotSupportedException("Downloaded FaceFinder data is not a recognized image format.");
                finalSavePath = $"{baseSavePath}.{extension}";

                AppFiles.CreateDirectory(Path.GetDirectoryName(finalSavePath)!);
                try
                {
                    await AppFiles.WriteAllBytesAsync(finalSavePath, imageData, token);
                    await _faceFinderClient.WriteMetadataAsync(finalSavePath, faceData);
                    _faceFinderTracker.Track(finalSavePath);
                }
                catch
                {
                    _faceFinderTracker.TrackIfFileExists(finalSavePath);
                    throw;
                }
            }

            return new GenerationResult(
                Generated: finalSavePath != null,
                AlreadyCurrent: false,
                OutputPath: finalSavePath,
                Source: GenerationSource.FaceFinderDownload,
                MissingMeshes: Array.Empty<string>(),
                MissingTextures: Array.Empty<string>(),
                FaceFinderExternalUrl: faceData.ExternalUrl,
                // Surface the bytes only when we didn't persist — caller (the
                // per-NPC tile) can paint from memory; the batch flow ignores
                // this since it only invokes us when caching is on.
                InMemoryImageBytes: finalSavePath == null ? imageData : null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"BatchMugshotGenerator FaceFinder failed for {npcFormKey} ({modName}): {ex.Message}");
            _eventLogger.Log($"BATCH_GEN FaceFinder error for {npcFormKey}: {ex.Message}", "BATCH_GEN_ERROR");
            return GenerationResult.None;
        }
    }

    /// <summary>Variant of <see cref="TryFaceFinderAsync"/> for the
    /// mod-batch path: the caller has already fetched the server-side face
    /// metadata via <see cref="FaceFinderClient.GetAllFacesForModAsync"/>,
    /// so we skip the per-NPC API probe and compare the supplied
    /// <paramref name="serverUpdatedAt"/> directly against the cached
    /// sidecar's timestamp. Same return-shape contract as TryFaceFinderAsync
    /// so the batch loop's outcome counters stay symmetric (FaceFinderCache /
    /// FaceFinderAvailable / FaceFinderDownload).</summary>
    public async Task<GenerationResult> ProcessKnownFaceAsync(
        FormKey npcFormKey,
        string modName,
        string imageUrl,
        DateTime serverUpdatedAt,
        string? externalUrl,
        bool downloadBytesIfHit,
        CancellationToken token)
    {
        if (!_settings.UseFaceFinderFallback)
        {
            return GenerationResult.None;
        }

        try
        {
            string baseSavePath = GetFaceFinderBaseSavePath(_settings, modName, npcFormKey);

            // Cache check — direct timestamp compare against the metadata
            // sidecar. Skips the IsCacheStaleAsync HTTP roundtrip since the
            // caller already has the authoritative server timestamp.
            string? existingCachedFile = Auxilliary.FindExistingCachedImage(baseSavePath);
            if (_settings.CacheFaceFinderImages && existingCachedFile != null)
            {
                FaceFinderClient.FaceFinderMetadata? metadata = await FaceFinderClient.ReadMetadataAsync(existingCachedFile);
                if (metadata != null && metadata.UpdatedAt >= serverUpdatedAt)
                {
                    return new GenerationResult(
                        Generated: false,
                        AlreadyCurrent: true,
                        OutputPath: existingCachedFile,
                        Source: GenerationSource.FaceFinderCache,
                        MissingMeshes: Array.Empty<string>(),
                        MissingTextures: Array.Empty<string>(),
                        FaceFinderExternalUrl: metadata.ExternalUrl ?? externalUrl,
                        InMemoryImageBytes: null);
                }
            }

            // Availability-only short-circuit — same semantics as
            // TryFaceFinderAsync: caller asked us to not pay the download
            // cost. The batch's CacheFaceFinderImages=off branch uses this.
            if (!downloadBytesIfHit)
            {
                return new GenerationResult(
                    Generated: false,
                    AlreadyCurrent: false,
                    OutputPath: null,
                    Source: GenerationSource.FaceFinderAvailable,
                    MissingMeshes: Array.Empty<string>(),
                    MissingTextures: Array.Empty<string>(),
                    FaceFinderExternalUrl: externalUrl,
                    InMemoryImageBytes: null);
            }

            using var client = new HttpClient();
            byte[] imageData = await client.GetByteArrayAsync(imageUrl, token);

            string? finalSavePath = null;
            if (_settings.CacheFaceFinderImages)
            {
                // Unrecognized bytes (e.g. an HTML error page) throw, as ImageSharp's DetectFormat did,
                // rather than being cached under an image extension.
                string extension = ImageHeaderReader.DetectExtension(imageData)
                                ?? throw new NotSupportedException("Downloaded FaceFinder data is not a recognized image format.");
                finalSavePath = $"{baseSavePath}.{extension}";

                AppFiles.CreateDirectory(Path.GetDirectoryName(finalSavePath)!);
                try
                {
                    await AppFiles.WriteAllBytesAsync(finalSavePath, imageData, token);
                    await _faceFinderClient.WriteMetadataAsync(finalSavePath, new FaceFinderResult
                    {
                        ImageUrl = imageUrl,
                        UpdatedAt = serverUpdatedAt,
                        ExternalUrl = externalUrl,
                    });
                    _faceFinderTracker.Track(finalSavePath);
                }
                catch
                {
                    _faceFinderTracker.TrackIfFileExists(finalSavePath);
                    throw;
                }
            }

            return new GenerationResult(
                Generated: finalSavePath != null,
                AlreadyCurrent: false,
                OutputPath: finalSavePath,
                Source: GenerationSource.FaceFinderDownload,
                MissingMeshes: Array.Empty<string>(),
                MissingTextures: Array.Empty<string>(),
                FaceFinderExternalUrl: externalUrl,
                InMemoryImageBytes: finalSavePath == null ? imageData : null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"BatchMugshotGenerator ProcessKnownFace failed for {npcFormKey} ({modName}): {ex.Message}");
            _eventLogger.Log($"BATCH_GEN ProcessKnownFace error for {npcFormKey}: {ex.Message}", "BATCH_GEN_ERROR");
            return GenerationResult.None;
        }
    }

    /// <summary>True (and the path) when an autogen PNG exists at the canonical save path and is fresh.
    /// Metadata read only: no render, no network. Deliberately not gated on <see cref="Settings.UseAutoGeneration"/>,
    /// which means "render new ones", not "hide the ones I already have"; the generation gate is
    /// <see cref="RunSelectedRendererAsync"/>.</summary>
    public bool TryGetExistingFreshAutoGenPath(
        FormKey npcFormKey, ModSettingViewModel modSetting, out string? path, FormKey? targetNpcFormKey = null)
    {
        path = null;
        if (modSetting == null)
        {
            return false;
        }

        string savePath = GetAutoGenSavePath(_settings, modSetting.DisplayName, npcFormKey);
        if (!AppFiles.FileExists(savePath))
        {
            return false;
        }

        if (_stalenessChecker.NeedsRegeneration(savePath, npcFormKey,
                effectiveOutfitIdentityProvider: MakeOutfitIdentityProvider(npcFormKey, targetNpcFormKey, modSetting.DisplayName)))
        {
            return false;
        }

        path = savePath;
        return true;
    }

    /// <summary>Pass-through to <see cref="MugshotStalenessChecker.ResetMissingAssetRerenderClaims"/>.</summary>
    public void ResetMissingAssetRerenderClaims() => _stalenessChecker.ResetMissingAssetRerenderClaims();

    /// <summary>Internal-renderer GenerateAsync calls queued or running.</summary>
    public int InFlightRenders => _internalGenerator.InFlightRenders;

    /// <summary>Opens the BSA index ahead of the first render (idempotent).</summary>
    public void EnsureArchivesOpened() => _bsaAdapter.EnsureAllArchivesOpened();

    /// <summary>Warms the renderer's CPU caches for one NPCs-menu tile that would need a
    /// render: auto-generation on and no fresh autogen or cached FaceFinder image.
    /// Curated mugshots are filtered by the caller. Returns true when a prewarm ran.</summary>
    public async Task<bool> PrewarmTileIfNeededAsync(
        FormKey npcFormKey, ModSettingViewModel modSetting, FormKey? targetNpcFormKey, CancellationToken token)
    {
        if (modSetting == null)
        {
            return false;
        }

        if (!_settings.UseAutoGeneration)
        {
            return false;
        }

        if (TryGetExistingFreshAutoGenPath(npcFormKey, modSetting, out _, targetNpcFormKey))
        {
            return false;
        }

        if (TryGetExistingFreshFaceFinderPath(npcFormKey, modSetting.DisplayName, out _))
        {
            return false;
        }

        ModSetting? sourceMod = _settings.ModSettings.FirstOrDefault(m => m.DisplayName == modSetting.DisplayName);
        return await _internalGenerator.PrewarmTileAsync(npcFormKey, sourceMod, targetNpcFormKey, token)
            .ConfigureAwait(false);
    }

    public void SetMaxParallelRenders(int maxParallel) => _internalGenerator.SetMaxParallelRenders(maxParallel);

    /// <summary>True when a cached autogen PNG's metadata records missing installable assets, so a re-render could improve it.</summary>
    public bool ExistingAutoGenHasMissingAssets(FormKey npcFormKey, ModSettingViewModel modSetting)
    {
        if (modSetting == null)
        {
            return false;
        }

        string savePath = GetAutoGenSavePath(_settings, modSetting.DisplayName, npcFormKey);
        if (!AppFiles.FileExists(savePath))
        {
            return false;
        }

        return InternalMugshotMetadata.RecordsMissingInstallableAssets(
            MugshotPngMetadata.TryRead(savePath));
    }

    /// <summary>True (and the path) when an autogen PNG exists, fresh or stale, so a new tile shows it while any re-render runs.
    /// Not gated on <see cref="Settings.UseAutoGeneration"/>.</summary>
    public bool TryGetExistingAutoGenPath(
        FormKey npcFormKey, ModSettingViewModel modSetting, out string? path)
    {
        path = null;
        if (modSetting == null)
        {
            return false;
        }

        string savePath = GetAutoGenSavePath(_settings, modSetting.DisplayName, npcFormKey);
        if (!AppFiles.FileExists(savePath))
        {
            return false;
        }

        path = savePath;
        return true;
    }

    /// <param name="forceRegenerate">Bypasses the staleness gate and re-indexes the source mod's BSAs
    /// first: the checker compares stamped render settings, so it cannot see a newly added
    /// CorrespondingFolderPath.</param>
    /// <param name="bypassSourceGate">Renders even with <see cref="Settings.UseAutoGeneration"/> off.
    /// Only an explicit per-tile user request sets it.</param>
    public async Task<GenerationResult> RunSelectedRendererAsync(
        FormKey npcFormKey,
        ModSettingViewModel modSetting,
        CancellationToken token,
        bool assetValidatedOnly = false,
        FormKey? targetNpcFormKey = null,
        bool forceRegenerate = false,
        bool bypassSourceGate = false)
    {
        // The synchronous prefix is slow and forceRegenerate blocks on BSA re-indexing, so callers wrap this in Task.Run.
        Debug.Assert(!_uiThread.CheckAccess(),
            "RunSelectedRendererAsync must not be called on the UI thread — wrap the call in Task.Run.");

        if (!_settings.UseAutoGeneration && !bypassSourceGate)
        {
            return GenerationResult.None;
        }

        try
        {
            string savePath = GetAutoGenSavePath(_settings, modSetting.DisplayName, npcFormKey);
            ModSetting? sourceMod = _settings.ModSettings.FirstOrDefault(
                m => m.DisplayName == modSetting.DisplayName);

            // Loose-file scope is rebuilt per render but the BSA side is indexed once at startup.
            if (forceRegenerate)
            {
                _bsaAdapter.RefreshArchivesForMod(sourceMod);
            }

            if (!forceRegenerate && !_stalenessChecker.NeedsRegeneration(savePath, npcFormKey,
                    effectiveOutfitIdentityProvider: MakeOutfitIdentityProvider(npcFormKey, targetNpcFormKey, modSetting.DisplayName)))
            {
                // The autogen folder is not in MugShotFolderPaths, so the tile reads the stamped missing-asset arrays from here.
                string? json = MugshotPngMetadata.TryRead(savePath);
                List<string> existingMeshes = new();
                List<string> existingTextures = new();
                List<string> existingPhysicsNotices = new();
                List<string> existingOutfitAssets = new();
                List<string> existingDataFolderAssets = new();
                string? existingFaceGenMismatch = null;
                if (!string.IsNullOrWhiteSpace(json))
                {
                    InternalMugshotMetadata.TryReadMissingAssets(
                        json, out existingMeshes, out existingTextures);
                    existingFaceGenMismatch = InternalMugshotMetadata.TryReadFaceGenMismatch(json);
                    existingPhysicsNotices = InternalMugshotMetadata.TryReadPhysicsConfigNotices(json);
                    existingOutfitAssets = InternalMugshotMetadata.TryReadMissingOutfitAssets(json);
                    existingDataFolderAssets = InternalMugshotMetadata.TryReadDataFolderAssets(json);
                }
                return new GenerationResult(
                    Generated: false, AlreadyCurrent: true, OutputPath: savePath,
                    Source: GenerationSource.InternalRenderer,
                    MissingMeshes: existingMeshes,
                    MissingTextures: existingTextures,
                    FaceFinderExternalUrl: null,
                    InMemoryImageBytes: null)
                { FaceGenMismatch = existingFaceGenMismatch, PhysicsConfigNotices = existingPhysicsNotices, MissingOutfitAssets = existingOutfitAssets, DataFolderAssets = existingDataFolderAssets };
            }

            if (_rendererUnavailable)
            {
                return GenerationResult.None;
            }

            var missingMeshes = new List<string>();
            var missingTextures = new List<string>();
            var faceGenMismatch = new List<string>();
            var physicsNotices = new List<string>();
            var missingOutfitAssets = new List<string>();
            var dataFolderAssets = new List<string>();
            bool generated = await _internalGenerator.GenerateAsync(
                npcFormKey, sourceMod, savePath, missingMeshes, missingTextures,
                assetValidatedOnly, faceGenMismatch, targetNpcFormKey, physicsNotices,
                missingOutfitAssets, dataFolderAssets, token);
            return new GenerationResult(
                Generated: generated,
                AlreadyCurrent: false,
                OutputPath: generated ? savePath : null,
                Source: generated ? GenerationSource.InternalRenderer : GenerationSource.None,
                MissingMeshes: missingMeshes,
                MissingTextures: missingTextures,
                FaceFinderExternalUrl: null,
                InMemoryImageBytes: null)
            { FaceGenMismatch = faceGenMismatch.Count > 0 ? faceGenMismatch[0] : null, PhysicsConfigNotices = physicsNotices, MissingOutfitAssets = missingOutfitAssets, DataFolderAssets = dataFolderAssets };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (RendererUnavailableException ex)
        {
            _rendererUnavailable = true;
            _eventLogger.Log("BATCH_GEN " + ex.Message, "BATCH_GEN_ERROR");
            return GenerationResult.None;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"BatchMugshotGenerator renderer failed for {npcFormKey} ({modSetting.DisplayName}): {ex.Message}");
            _eventLogger.Log($"BATCH_GEN renderer error for {npcFormKey}: {ex.Message}", "BATCH_GEN_ERROR");
            return GenerationResult.None;
        }
    }
}
