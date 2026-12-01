using System.Globalization;
using Mutagen.Bethesda.Plugins;
using NPC2.Core.Models;
using NPC2.Core.Services;
using NPC2.Core.Services.CharacterViewerHost;
using NPC2.Core.Services.ModIssues;
using NPC2.Core.Services.Mugshots;
using NPC2.Gui.ViewModels;
using SkyRender;
using SkyRender.Character;
using SkyRender.Offscreen;

namespace NPC2.Gui.Services.CharacterViewerHost;

/// <summary>
/// Wraps Core <see cref="MugshotGenerator"/> with the GUI's render throttle, the FaceGen-vs-records
/// dark-face check, PNG metadata stamping, tracking and diagnostics.
/// </summary>
public sealed class InternalMugshotGenerator : IDisposable
{
    private readonly MugshotGenerator _core;
    private readonly NpcMeshResolver _resolver;
    private readonly IOffscreenRenderer _renderer;
    private readonly Settings _settings;
    private readonly EnvironmentStateProvider _env;
    private readonly BsaHandler _bsaHandler;
    private readonly GeneratedMugshotTracker _tracker;
    private readonly RenderLogGate _logGate;
    private readonly Lazy<NpcSelectionBarViewModel> _npcSelectionBar;
    private readonly FaceGenConsistencyAnalyzer _faceGenConsistency;

    // Caps the in-flight backlog: the renderer serializes GL, but the per-tile resolve work runs on the caller.
    private readonly ResizableConcurrencyLimiter _renderSemaphore;

    public InternalMugshotGenerator(
        MugshotGenerator core,
        NpcMeshResolver resolver,
        IOffscreenRenderer renderer,
        Settings settings,
        EnvironmentStateProvider env,
        BsaHandler bsaHandler,
        GeneratedMugshotTracker tracker,
        RenderLogGate logGate,
        Lazy<NpcSelectionBarViewModel> npcSelectionBar,
        FaceGenConsistencyAnalyzer faceGenConsistency,
        CharacterPreviewCache previewCache)
    {
        _core = core;
        _resolver = resolver;
        _renderer = renderer;
        _settings = settings;
        _env = env;
        _bsaHandler = bsaHandler;
        _tracker = tracker;
        _logGate = logGate;
        _npcSelectionBar = npcSelectionBar;
        _faceGenConsistency = faceGenConsistency;

        _renderSemaphore = new ResizableConcurrencyLimiter(_settings.MaxParallelPortraitRenders);

        _env.OnEnvironmentUpdated.Subscribe(_ => _renderer.InvalidateCaches());

        if (RenderTimingsEnabled)
        {
            previewCache.DecodeObserver = WriteDecodeEventCsv;
        }
    }

    /// <summary>
    /// Renders the NPC to a PNG at <paramref name="outputPath"/>, scoped to <paramref name="modSetting"/>.
    /// Returns false when resolution fails, the render is discarded or the renderer throws.
    /// The <c>*Out</c> lists receive the diagnostics even when the render is discarded; missing outfit
    /// assets are kept apart from <paramref name="missingMeshPathsOut"/>/<paramref name="missingTexturePathsOut"/>,
    /// which cover only the base head/body/hair. <paramref name="assetValidatedOnly"/> discards a render
    /// with any missing mesh or texture. <paramref name="targetNpcFormKey"/> is the NPC being patched
    /// when it differs from <paramref name="npcFormKey"/> (guest appearances).
    /// </summary>
    public async Task<bool> GenerateAsync(
        FormKey npcFormKey,
        ModSetting? modSetting,
        string outputPath,
        List<string>? missingMeshPathsOut = null,
        List<string>? missingTexturePathsOut = null,
        bool assetValidatedOnly = false,
        List<string>? faceGenMismatchOut = null,
        FormKey? targetNpcFormKey = null,
        List<string>? physicsConfigNoticesOut = null,
        List<string>? missingOutfitAssetsOut = null,
        List<string>? dataFolderFallbackAssetsOut = null,
        CancellationToken token = default)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        int tid = Environment.CurrentManagedThreadId;
        using IDisposable captureScope = MaybeStartRenderLogCapture(npcFormKey, modSetting);
        CurrentTile.Value = (modSetting?.DisplayName ?? "(none)", npcFormKey.ToString());
        Trace($"ENTER tid={tid} npc={npcFormKey} mod=[{modSetting?.DisplayName ?? "(none)"}]");
        bool acquired = false;
        Interlocked.Increment(ref _inFlightRenders);
        try
        {
            var host = new HostPhases();
            long preAcquire = sw.ElapsedMilliseconds;
            await _renderSemaphore.WaitAsync(token).ConfigureAwait(false);
            acquired = true;
            host.SlotWaitMs = sw.ElapsedMilliseconds - preAcquire;
            Trace($"  acquired-slot tid={Environment.CurrentManagedThreadId} waited={host.SlotWaitMs}ms");

            if (_env.LinkCache == null) { Trace($"EXIT tid={tid} npc={npcFormKey} no-linkcache elapsed={sw.ElapsedMilliseconds}ms"); return false; }

            RenderTimings? renderTimings = RenderTimingsEnabled ? new RenderTimings() : null;
            var dataFolderFallbackRaw = new List<string>();
            var hooks = new MugshotRequestHooks
            {
                DiagnosticLog = BuildRenderDiagnosticLog(),
                Timings = renderTimings,
                DataFolderFallbackPaths = dataFolderFallbackRaw,
            };

            long prePrepare = sw.ElapsedMilliseconds;
            PrepareResult prepareResult = await _core
                .PrepareAsync(npcFormKey, modSetting, outputPath, targetNpcFormKey, hooks, token).ConfigureAwait(false);
            host.PrepareMs = sw.ElapsedMilliseconds - prePrepare;
            if (!prepareResult.TryGet(out PreparedMugshot? prepared, out MugshotResult? failure))
            {
                Trace($"EXIT tid={Environment.CurrentManagedThreadId} npc={npcFormKey} {failure.Outcome} {string.Join(" ", failure.Warnings)} totalElapsed={sw.ElapsedMilliseconds}ms");
                return false;
            }

            RenderedMugshot rendered = await _core.RenderPreparedAsync(prepared).ConfigureAwait(false);
            host.PrewarmWallMs = rendered.PrewarmMs;
            host.RenderMs = rendered.RenderMs;
            int pngBytes = rendered.Png?.Length ?? 0;
            Trace($"  RenderToPngAsync tid={Environment.CurrentManagedThreadId} bytes={pngBytes} prewarm={rendered.PrewarmMs}ms render={rendered.RenderMs}ms");
            long postRenderStart = sw.ElapsedMilliseconds;
            void LogTimings()
            {
                if (renderTimings == null)
                {
                    return;
                }

                host.PostRenderMs = sw.ElapsedMilliseconds - postRenderStart;
                WriteRenderTimingsCsv(npcFormKey, modSetting, renderTimings, host, pngBytes,
                    hostElapsedMs: sw.ElapsedMilliseconds, targetNpcFormKey);
            }

            missingMeshPathsOut?.AddRange(prepared.MissingMeshes);
            missingTexturePathsOut?.AddRange(prepared.MissingTextures);

            if (rendered.Png == null)
            {
                LogTimings();
                Trace($"EXIT tid={Environment.CurrentManagedThreadId} npc={npcFormKey} discarded-disk-full totalElapsed={sw.ElapsedMilliseconds}ms");
                return false;
            }

            if (assetValidatedOnly && (prepared.MissingMeshes.Count > 0 || prepared.MissingTextures.Count > 0))
            {
                LogTimings();
                Trace($"EXIT tid={Environment.CurrentManagedThreadId} npc={npcFormKey} skipped-missing-assets meshes={prepared.MissingMeshes.Count} textures={prepared.MissingTextures.Count} totalElapsed={sw.ElapsedMilliseconds}ms");
                return false;
            }

            // Override warnings are display-only and come after the validated-only gate, so a helmet needing an absent skeleton keeps an otherwise complete face.
            // StalePhysicsConfig is stamped under its own staleness-neutral key: it cannot be fixed by installing anything, so counting it as missing would re-stale the mugshot every session.
            var missingOutfitAssets = prepared.OverrideWarnings
                .Where(w => w.Kind != MeshOverrideWarningKind.StalePhysicsConfig)
                .Select(w => w.Message)
                .Concat(prepared.MissingOutfitTextures.Select(t => "Outfit texture not found: " + t))
                .ToList();
            var physicsConfigNotices = prepared.OverrideWarnings
                .Where(w => w.Kind == MeshOverrideWarningKind.StalePhysicsConfig)
                .Select(w => w.Message).ToList();
            physicsConfigNoticesOut?.AddRange(physicsConfigNotices);
            missingOutfitAssetsOut?.AddRange(missingOutfitAssets);

            if (_prewarmFallbackHits.TryRemove(TileKey(npcFormKey, modSetting, targetNpcFormKey), out string[]? prewarmed))
            {
                foreach (string hit in prewarmed)
                {
                    if (!dataFolderFallbackRaw.Contains(hit, StringComparer.OrdinalIgnoreCase))
                    {
                        dataFolderFallbackRaw.Add(hit);
                    }
                }
            }

            // Vanilla index paths use backslashes; a fallback hit the base game ships is not a keep-activated dependency.
            var dataFolderAssets = new List<string>();
            if (dataFolderFallbackRaw.Count > 0)
            {
                IReadOnlySet<string> vanillaPaths = await _bsaHandler.GetVanillaAssetPathsAsync().ConfigureAwait(false);
                foreach (string gamePath in dataFolderFallbackRaw)
                {
                    string normalized = gamePath.Replace('/', '\\').TrimStart('\\');
                    if (!vanillaPaths.Contains(normalized))
                    {
                        dataFolderAssets.Add(gamePath);
                    }
                }
                if (dataFolderAssets.Count > 0)
                {
                    Trace($"  dataFolderFallbackAssets tid={Environment.CurrentManagedThreadId} count={dataFolderAssets.Count} (raw={dataFolderFallbackRaw.Count})");
                    dataFolderFallbackAssetsOut?.AddRange(dataFolderAssets);
                }
            }

            // Only inspectable when the head NIF resolved to a loose file; the BSA-only case is skipped.
            string? faceGenMismatch = null;
            try
            {
                string? headNif = prepared.Paths.HeadMeshPath;
                if (!string.IsNullOrEmpty(headNif) && Path.IsPathRooted(headNif) && AppFiles.FileExists(headNif))
                {
                    (Mutagen.Bethesda.Skyrim.INpcGetter? npcForCheck, Func<FormKey, Mutagen.Bethesda.Skyrim.IHeadPartGetter?>? resolveHeadPart, Func<FormKey, Mutagen.Bethesda.Skyrim.IRaceGetter?>? resolveRace, bool npcFromModPlugins) =
                        _resolver.ResolveNpcForConsistency(npcFormKey, modSetting);
                    if (npcForCheck != null)
                    {
                        FaceGenConsistencyAnalyzer.Result analysis = _faceGenConsistency.Analyze(npcForCheck, resolveHeadPart, resolveRace, headNif);
                        if (analysis.HasMismatch)
                        {
                            faceGenMismatch = analysis.BuildReason(
                                scope: FaceGenConsistencyAnalyzer.ReasonScope.SelectedMod,
                                subjectSuppliesRecord: npcFromModPlugins);
                            faceGenMismatchOut?.Add(faceGenMismatch);
                            Trace($"  facegen-mismatch tid={Environment.CurrentManagedThreadId} npc={npcFormKey} missing={analysis.MissingBakedShapes.Count} unresolved={analysis.UnresolvedHeadParts.Count} null={analysis.NullHeadPartLinks} orphans={analysis.OrphanBakedShapes.Count}");
                        }
                    }
                }
            }
            catch (Exception fcEx)
            {
                System.Diagnostics.Debug.WriteLine(
                    $"InternalMugshotGenerator: FaceGen consistency check failed for {npcFormKey}: {fcEx.Message}");
            }

            AppFiles.CreateDirectory(Path.GetDirectoryName(outputPath)!);
            await AppFiles.WriteAllBytesAsync(outputPath, rendered.Png, token).ConfigureAwait(false);

            try
            {
                // Icon visibility gates the stamp, not the out-lists, so toggling an icon off settles after one regeneration.
                bool stampNpcAssets = _settings.InternalMugshot.ShowMissingNpcAssetsIcon;
                bool stampOutfitAssets = _settings.InternalMugshot.ShowMissingOutfitAssetsIcon;
                bool stampDataFolderAssets = _settings.InternalMugshot.ShowDataFolderAssetsIcon;
                string parametersJson = InternalMugshotMetadata.Build(
                    npcFormKey, _settings.InternalMugshot,
                    prepared.IncludeDefaultOutfit, prepared.IncludeHeadgear,
                    prepared.OutfitDisplay.IdentityStamp + _resolver.ComputeWigIdentitySuffix(
                        npcFormKey, modSetting, prepared.IncludeDefaultOutfit, targetNpcFormKey),
                    stampNpcAssets ? missingMeshPathsOut : null,
                    stampNpcAssets ? missingTexturePathsOut : null,
                    stampNpcAssets ? faceGenMismatch : null,
                    stampOutfitAssets ? physicsConfigNotices : null,
                    stampOutfitAssets ? missingOutfitAssets : null,
                    stampDataFolderAssets ? dataFolderAssets : null);
                MugshotPngMetadata.InjectParameters(outputPath, parametersJson);
            }
            catch (Exception metaEx)
            {
                System.Diagnostics.Debug.WriteLine(
                    $"InternalMugshotGenerator: metadata injection failed for {outputPath}: {metaEx.Message}");
            }

            _tracker.Track(outputPath);
            LogTimings();
            Trace($"EXIT tid={Environment.CurrentManagedThreadId} npc={npcFormKey} ok totalElapsed={sw.ElapsedMilliseconds}ms");
            return true;
        }
        catch (OperationCanceledException)
        {
            _tracker.TrackIfFileExists(outputPath);
            Trace($"EXIT tid={Environment.CurrentManagedThreadId} npc={npcFormKey} cancelled totalElapsed={sw.ElapsedMilliseconds}ms");
            return false;
        }
        catch (Exception ex) when (DiskSpaceGuard.IsDiskFullError(ex))
        {
            try { AppFiles.DeleteFile(outputPath); } catch { /* best-effort */ }
            DiskSpaceGuard.ReportDiskFull(outputPath);
            Trace($"EXIT tid={Environment.CurrentManagedThreadId} npc={npcFormKey} ERROR disk-full totalElapsed={sw.ElapsedMilliseconds}ms err={ex.Message}");
            return false;
        }
        catch (Exception ex)
        {
            _tracker.TrackIfFileExists(outputPath);
            System.Diagnostics.Debug.WriteLine(
                $"InternalMugshotGenerator failed for {npcFormKey}: {ExceptionLogger.GetExceptionStack(ex)}");
            Trace($"EXIT tid={Environment.CurrentManagedThreadId} npc={npcFormKey} ERROR totalElapsed={sw.ElapsedMilliseconds}ms err={ex.Message}");
            return false;
        }
        finally
        {
            if (acquired)
            {
                _renderSemaphore.Release();
            }

            Interlocked.Decrement(ref _inFlightRenders);
        }
    }

    private int _inFlightRenders;

    /// <summary>GenerateAsync calls queued or running (any tile, any caller).</summary>
    public int InFlightRenders => Volatile.Read(ref _inFlightRenders);

    // The renderer records fallback hits per request, so a render served from the prewarm's caches never re-records them.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(FormKey Npc, string Mod, FormKey? Target), string[]>
        _prewarmFallbackHits = new();

    private static (FormKey, string, FormKey?) TileKey(FormKey npc, ModSetting? mod, FormKey? target)
        => (npc, mod?.DisplayName ?? "", target);

    /// <summary>
    /// Warms the renderer's CPU caches for one tile without rendering it. Takes no render slot:
    /// callers schedule it only while the renderer is idle. Best-effort and non-throwing; returns
    /// false when there was nothing to warm.
    /// </summary>
    public async Task<bool> PrewarmTileAsync(FormKey npcFormKey, ModSetting? modSetting,
        FormKey? targetNpcFormKey, CancellationToken token)
    {
        try
        {
            if (_env.LinkCache == null)
            {
                return false;
            }

            var fallbackHits = new List<string>();
            PrepareResult prepareResult = await _core
                .PrepareAsync(npcFormKey, modSetting, null, targetNpcFormKey,
                    new MugshotRequestHooks { PrewarmFallbackPaths = fallbackHits }, token).ConfigureAwait(false);
            if (!prepareResult.TryGet(out PreparedMugshot? prepared, out _))
            {
                return false;
            }

            token.ThrowIfCancellationRequested();
            await _core.PrewarmAsync(prepared).ConfigureAwait(false);
            if (token.IsCancellationRequested)
            {
                return false;
            }

            // Entries for tiles never rendered would otherwise accumulate; losing one only drops a badge hint.
            if (_prewarmFallbackHits.Count > 512)
            {
                _prewarmFallbackHits.Clear();
            }

            _prewarmFallbackHits[TileKey(npcFormKey, modSetting, targetNpcFormKey)] = fallbackHits.ToArray();
            return true;
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"InternalMugshotGenerator.PrewarmTileAsync failed for {npcFormKey}: {ex.Message}");
            return false;
        }
    }

    /// <summary>Applies a new Max parallel renders value without a restart; see
    /// <see cref="ResizableConcurrencyLimiter.SetLimit"/>.</summary>
    public void SetMaxParallelRenders(int maxParallel) => _renderSemaphore.SetLimit(maxParallel);

    public void Dispose() => _renderSemaphore.Dispose();

    private static void Trace(string message)
    {
        string line = $"[InternalMugshotGenerator] {message}";
        System.Diagnostics.Debug.WriteLine(line);
        System.Diagnostics.Trace.WriteLine(line);
        RenderLogCapture.Write(line);
    }

    // --- Lightweight per-render phase profiling (opt-in, verbose-independent) ---
    // Enabled by dropping a "LogRenderTimings.txt" file in the data folder (checked
    // once at startup, mirroring BsaContentsDiag). Writes one CSV row per
    // completed render to RenderLogs/RenderTimings.csv. Deliberately separate
    // from LogRenderLogic so timings can be collected WITHOUT the verbose
    // per-asset trace, whose I/O would otherwise inflate the very numbers being
    // measured.
    internal static readonly bool RenderTimingsEnabled =
        AppFiles.FileExists(AppData.Combine(Path.Combine("LogRenderTimings.txt")));
    private static readonly object TimingsCsvLock = new();
    private static readonly string TimingsCsvPath =
        AppData.Combine(Path.Combine("RenderLogs", "RenderTimings.csv"));
    // New columns are appended so existing column positions stay stable.
    // prewarmDecodeMs = DDS decode on the prewarm worker (not in rendererTotalMs);
    // prewarmWallMs = host wall time awaiting PrewarmAsync; hostElapsedMs =
    // GenerateAsync start (incl. semaphore wait) to CSV write; completedAt =
    // local wall-clock time of the write, for batch throughput/concurrency.
    // host*Ms split the host flow before/after the renderer (see HostPhases);
    // maxParallel and ddsPolicy name the run's configuration for A/B runs.
    // selectedNpc = the target NPC whose NPCs-menu view requested the tile (the
    // caller's targetNpcFormKey; empty for callers that pass none). npcFormKey is
    // the SOURCE record, and Skyrim.esm has same-named NPCs (two Breyas), so
    // grouping by npcName alone conflates separate selections.
    private const string TimingsCsvHeader =
        "mod,npcFormKey,npcName,setupMs,buildMs,resolveMs,parseMs,loadMs,buildShapesMs,installMs,decodeMs,uploadMs,drawMs,readbackMs,encodeMs,rendererTotalMs,hostRenderMs,pngBytes,prewarmDecodeMs,prewarmWallMs,hostElapsedMs,completedAt," +
        "hostSlotWaitMs,hostPrepareMs,hostPostRenderMs,maxParallel,ddsPolicy,selectedNpc";
    private static bool _timingsCsvHeaderChecked;

    private static readonly AsyncLocal<(string Mod, string Npc)?> CurrentTile = new();
    private static readonly string DecodeCsvPath =
        AppData.Combine(Path.Combine("RenderLogs", "DecodeEvents.csv"));
    private const string DecodeCsvHeader = "at,mod,npcFormKey,reason,cubemap,width,height,decodeMs,gamePath";
    private static bool _decodeCsvHeaderChecked;

    /// <summary>One row per CPU DDS decode (renderer cache miss). Decodes on the GL render
    /// thread, or from the interactive preview, carry an empty tile.</summary>
    private static void WriteDecodeEventCsv(DdsDecodeEvent e)
    {
        try
        {
            CultureInfo ci = System.Globalization.CultureInfo.InvariantCulture;
            string Q(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";
            (string Mod, string Npc)? tile = CurrentTile.Value;
            string row = string.Join(",",
                DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss.fff", ci),
                Q(tile?.Mod ?? ""), Q(tile?.Npc ?? ""), e.Reason, e.Cubemap ? "1" : "0",
                e.Width.ToString(ci), e.Height.ToString(ci), e.Milliseconds.ToString("F1", ci),
                Q(e.RelativeGamePath));
            lock (TimingsCsvLock)
            {
                AppFiles.CreateDirectory(Path.GetDirectoryName(DecodeCsvPath)!);
                if (!_decodeCsvHeaderChecked)
                {
                    _decodeCsvHeaderChecked = true;
                    if (AppFiles.FileExists(DecodeCsvPath) &&
                        AppFiles.ReadLines(DecodeCsvPath).FirstOrDefault() != DecodeCsvHeader)
                    {
                        AppFiles.Move(DecodeCsvPath, Path.Combine(Path.GetDirectoryName(DecodeCsvPath)!,
                            $"DecodeEvents_oldheader_{DateTime.Now:yyyyMMdd-HHmmss}.csv"));
                    }
                }
                if (!AppFiles.FileExists(DecodeCsvPath))
                {
                    AppFiles.AppendAllText(DecodeCsvPath, DecodeCsvHeader + "\n");
                }

                AppFiles.AppendAllText(DecodeCsvPath, row + "\n");
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"WriteDecodeEventCsv failed: {ex.Message}");
        }
    }

    /// <summary>Host wall-clock ms per phase of one GenerateAsync, for RenderTimings.csv.
    /// Covers the work outside the renderer that its own <see cref="RenderTimings"/> can't see.</summary>
    private sealed class HostPhases
    {
        public long SlotWaitMs, PrepareMs;
        public long PrewarmWallMs, RenderMs, PostRenderMs;
    }

    private void WriteRenderTimingsCsv(
        FormKey npcFormKey, ModSetting? modSetting, RenderTimings t, HostPhases host, int bytes,
        long hostElapsedMs, FormKey? targetNpcFormKey)
    {
        try
        {
            CultureInfo ci = System.Globalization.CultureInfo.InvariantCulture;
            string mod = modSetting?.DisplayName ?? "(none)";
            string npcName = _npcSelectionBar.Value?.AllNpcs
                .FirstOrDefault(n => n.NpcFormKey.Equals(npcFormKey))?.DisplayName ?? string.Empty;
            // Escape the two free-text fields for CSV (quote + double inner quotes).
            string Q(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";

            // installMs includes decodeMs; uploadMs below is the derived
            // GL-upload remainder (install minus decode).
            double uploadMs = t.InstallMs - t.DecodeMs;
            string row = string.Join(",",
                Q(mod), Q(npcFormKey.ToString()), Q(npcName),
                t.SetupMs.ToString("F1", ci), t.BuildMs.ToString("F1", ci),
                t.ResolveMs.ToString("F1", ci), t.ParseMs.ToString("F1", ci),
                t.LoadMs.ToString("F1", ci), t.BuildShapesMs.ToString("F1", ci),
                t.InstallMs.ToString("F1", ci), t.DecodeMs.ToString("F1", ci),
                uploadMs.ToString("F1", ci), t.DrawMs.ToString("F1", ci),
                t.ReadbackMs.ToString("F1", ci), t.EncodeMs.ToString("F1", ci),
                t.TotalMs.ToString("F1", ci), host.RenderMs.ToString(ci), bytes.ToString(ci),
                t.PrewarmDecodeMs.ToString("F1", ci), host.PrewarmWallMs.ToString(ci),
                hostElapsedMs.ToString(ci), DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss.fff", ci),
                host.SlotWaitMs.ToString(ci), host.PrepareMs.ToString(ci),
                host.PostRenderMs.ToString(ci), _renderSemaphore.Limit.ToString(ci),
                TextureUploadPolicy.StampValue,
                Q(targetNpcFormKey is { IsNull: false } target ? target.ToString() : string.Empty));

            lock (TimingsCsvLock)
            {
                AppFiles.CreateDirectory(Path.GetDirectoryName(TimingsCsvPath)!);
                // Once per session: a file written under an older header would
                // misalign the appended columns, so archive it and start fresh.
                if (!_timingsCsvHeaderChecked)
                {
                    _timingsCsvHeaderChecked = true;
                    if (AppFiles.FileExists(TimingsCsvPath) &&
                        AppFiles.ReadLines(TimingsCsvPath).FirstOrDefault() != TimingsCsvHeader)
                    {
                        string archive = Path.Combine(Path.GetDirectoryName(TimingsCsvPath)!,
                            $"RenderTimings_oldheader_{DateTime.Now:yyyyMMdd-HHmmss}.csv");
                        AppFiles.Move(TimingsCsvPath, archive);
                    }
                }
                if (!AppFiles.FileExists(TimingsCsvPath))
                {
                    AppFiles.AppendAllText(TimingsCsvPath, TimingsCsvHeader + "\n");
                }
                AppFiles.AppendAllText(TimingsCsvPath, row + "\n");
            }
        }
        catch (Exception ex)
        {
            // Profiling must never disrupt a render.
            System.Diagnostics.Debug.WriteLine($"WriteRenderTimingsCsv failed: {ex.Message}");
        }
    }

    /// <summary>Captures the active <see cref="RenderLogCapture"/> writer
    /// into a thread-agnostic closure, prefixing each line with
    /// <c>[CharacterViewer]</c> so the framing diagnostics interleave
    /// cleanly with the rest of the lib's verbose trace in the log file.
    /// Returns null when no capture session is active so the renderer
    /// short-circuits the diagnostic build-up entirely.</summary>
    private static Action<string>? BuildRenderDiagnosticLog()
    {
        Action<string>? snapshot = RenderLogCapture.SnapshotWriter();
        if (snapshot == null)
        {
            return null;
        }

        return msg => snapshot("[CharacterViewer] " + msg);
    }

    /// <summary>If <see cref="InternalMugshotSettings.LogRenderLogic"/> is on,
    /// opens a per-render flow-scoped capture writing to
    /// <c>&lt;ExeDir&gt;\RenderLogs\&lt;ModName&gt;_&lt;NpcLabel&gt;_Mugshot.txt</c> and
    /// forces <see cref="RenderLogGate.Verbose"/> on for the
    /// session's duration so the renderer's verbose lines are emitted.
    /// Disposing the scope flushes the file and restores the prior verbose
    /// state. AsyncLocal scoping isolates parallel tile renders into
    /// separate files (host-side messages on each render's async flow land
    /// in that flow's file). Returns a no-op disposable when the toggle is
    /// off so callers can <c>using var</c> unconditionally.</summary>
    private IDisposable MaybeStartRenderLogCapture(FormKey formKey, ModSetting? modSetting)
    {
        if (!_settings.InternalMugshot.LogRenderLogic)
        {
            return EmptyDisposable.Instance;
        }

        // Sanitize all fields — FormKey.ToString() is "xxxxxxxx:Plugin.esp",
        // the colon is illegal in Windows filenames; mod and NPC display
        // names can legitimately contain slashes / colons too.
        string modName = modSetting?.DisplayName ?? "Unscoped";
        string npcLabel = _npcSelectionBar.Value?.AllNpcs.FirstOrDefault(n => n.NpcFormKey.Equals(formKey))?.DisplayName
                          ?? formKey.ToString();
        string safeModName = SanitizeForFileName(modName);
        string safeNpcLabel = SanitizeForFileName(npcLabel);
        string folder = AppData.Combine("RenderLogs");
        string filePath = Path.Combine(folder, $"{safeModName}_{safeNpcLabel}_Mugshot.txt");

        bool prevVerbose = _logGate.Verbose;
        _logGate.Verbose = true;
        IDisposable capture = RenderLogCapture.BeginScopedCapture(filePath,
            $"NPC2 Mugshot Render Log — Mod=[{modName}] NPC=[{formKey}]");

        return new ActionDisposable(() =>
        {
            try { capture.Dispose(); }
            finally { _logGate.Verbose = prevVerbose; }
        });
    }

    private static string SanitizeForFileName(string s)
    {
        if (string.IsNullOrWhiteSpace(s))
        {
            return "_";
        }

        char[] invalid = Path.GetInvalidFileNameChars();
        char[] chars = s.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
        {
            if (Array.IndexOf(invalid, chars[i]) >= 0)
            {
                chars[i] = '_';
            }
        }
        return new string(chars);
    }

    private sealed class ActionDisposable : IDisposable
    {
        private Action? _action;
        public ActionDisposable(Action action) { _action = action; }
        public void Dispose() { Action? a = _action; _action = null; a?.Invoke(); }
    }

    private sealed class EmptyDisposable : IDisposable
    {
        public static readonly EmptyDisposable Instance = new();
        public void Dispose() { }
    }
}
