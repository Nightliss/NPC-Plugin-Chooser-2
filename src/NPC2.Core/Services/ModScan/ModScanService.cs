using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Mutagen.Bethesda.Plugins;
using NPC2.Core.Models;

namespace NPC2.Core.Services;

public sealed record ModScanResult(List<ModScanEntry> Entries, List<string> Warnings, int Failures, List<GuestPrune> GuestPrunes);

public sealed partial class ModScanService
{
    public const string OwnOutputFailureReason = "Folder is this app's own output (NPC_Token.json present)";
    private const string TokenFileName = "NPC_Token.json";

    public static readonly Regex MugshotNameRegex =
        MyRegex();

    private readonly Settings _settings;
    private readonly EnvironmentStateProvider _environmentStateProvider;
    private readonly Auxilliary _aux;
    private readonly PluginProvider _pluginProvider;
    private readonly BsaHandler _bsaHandler;
    private readonly RecordHandler _recordHandler;
    private readonly GuestAppearanceReconciler _guests;
    private readonly ConcurrentDictionary<(string pluginSourcePath, ModKey modKey), bool> _overridesCache = new();
    private readonly ConcurrentDictionary<ModKey, bool> _masterAppearanceClassificationCache = new();
    private List<ModSetting> _modlistFilteredOutSettings = new();
    private List<GuestPrune> _guestPrunes = new();

    public ModScanService(Settings settings, EnvironmentStateProvider environmentStateProvider, Auxilliary aux,
        PluginProvider pluginProvider, BsaHandler bsaHandler, RecordHandler recordHandler,
        GuestAppearanceReconciler guests)
    {
        _settings = settings;
        _environmentStateProvider = environmentStateProvider;
        _aux = aux;
        _pluginProvider = pluginProvider;
        _bsaHandler = bsaHandler;
        _recordHandler = recordHandler;
        _guests = guests;
    }

    public static bool TryParseMugshotFormKey(string imagePath, out FormKey formKey)
    {
        formKey = default;
        Match match = MugshotNameRegex.Match(Path.GetFileName(imagePath));
        if (!match.Success)
        {
            return false;
        }

        string hex = match.Groups["hex"].Value;
        string pluginName = AppFiles.GetDirectoryInfo(Path.GetDirectoryName(imagePath)!).Name;
        return FormKey.TryFactory($"{hex[^6..]}:{pluginName}", out formKey);
    }

    public void ResetCaches()
    {
        _overridesCache.Clear();
        _masterAppearanceClassificationCache.Clear();
    }

    public static List<T> SortReservedFirst<T>(IEnumerable<T> inputs, Func<T, string> name)
    {
        var input = inputs.ToList();
        var sorted = input.OrderBy(name, StringComparer.OrdinalIgnoreCase).ToList();
        T? creationClub = input.FirstOrDefault(x => name(x) == ReservedModNames.CreationClub);
        T? baseGame = input.FirstOrDefault(x => name(x) == ReservedModNames.BaseGame);
        if (creationClub != null)
        {
            sorted.Remove(creationClub);
            sorted.Insert(0, creationClub);
        }

        if (baseGame != null)
        {
            sorted.Remove(baseGame);
            sorted.Insert(0, baseGame);
        }

        return sorted;
    }

    public async Task<ModScanResult> PopulateAsync(IModScanReporter? reporter = null, CancellationToken cancellationToken = default)
    {
        reporter ??= new NullModScanReporter();
        _guestPrunes = new List<GuestPrune>();
        _aux.ReinitializeModDependentProperties();

        StartupLogger.LogPhase("Mod Population - Phase 0: FaceGen Caching");
        reporter.UpdateStep("Pre-caching asset file paths...");
        (Dictionary<string, HashSet<string>> allFaceGenLooseFiles, Dictionary<string, HashSet<string>> allFaceGenBsaFiles) faceGenCache =
            await CacheFaceGenPathsOnLoadAsync(null, reporter, cancellationToken);

        cancellationToken.ThrowIfCancellationRequested();
        StartupLogger.LogPhase("Mod Population - Phase 1: Load From Disk");
        var entries = new List<ModScanEntry>();
        var loadedDisplayNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var claimedMugshotPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var warnings = new List<string>();
        ResetCaches();

        if (_environmentStateProvider.Status != EnvironmentStateProvider.EnvironmentStatus.Valid ||
            _environmentStateProvider.LoadOrder == null)
        {
            reporter.ReportWarning(new GenericWarning(
                "Mods Menu: InitializePopulation: Environment is not valid. Cannot accurately link plugins. Point the Data folder and game release at your Skyrim install."));
        }

        reporter.UpdateStep("Processing configured mod settings...");
        LoadModsFromSettings(entries, loadedDisplayNames, claimedMugshotPaths);
        List<ModScanEntry> vmsFromMugshotsOnly = ScanForMugshotOnlyMods(loadedDisplayNames, claimedMugshotPaths, warnings);

        using (DiscoveryMetrics.Time(DiscoveryMetrics.Phase.ModFolderScan))
        {
            await ScanForModsInModFolderAsync(entries, vmsFromMugshotsOnly, loadedDisplayNames,
                faceGenCache.allFaceGenLooseFiles, faceGenCache.allFaceGenBsaFiles, claimedMugshotPaths, reporter, warnings, cancellationToken);
        }

        cancellationToken.ThrowIfCancellationRequested();
        StartupLogger.LogPhase("Mod Population - Phase 2: Consolidate");
        FinalizeModList(entries, vmsFromMugshotsOnly);
        AddBaseAndCreationClubMods(entries);
        List<ModScanEntry> sorted = SortReservedFirst(entries, x => x.DisplayName);
        entries.Clear();
        entries.AddRange(sorted);
        StartupLogger.Log($"Total mods after consolidation: {entries.Count}");

        cancellationToken.ThrowIfCancellationRequested();
        StartupLogger.LogPhase("Mod Population - Phase 3: Analysis");
        int failures = 0;
        try
        {
            DiscoveryMetrics.PhaseScope analysisPhase = DiscoveryMetrics.Time(DiscoveryMetrics.Phase.Analysis);
            HashSet<ModScanEntry> analysisFailed = await AnalyzeModSettingsAsync(entries, reporter, faceGenCache, warnings, cancellationToken);
            analysisPhase.Dispose();
            failures = analysisFailed.Count;
            PruneEmptyNewlyCreatedAppearanceMods(entries, reporter, analysisFailed);
            // NpcFormKeys is empty during the scan, so foundation-mod folders get attached as resources; re-running cleanup after analysis detaches them.
            await CleanupNewlyCreatedCorrespondingFoldersAsync(entries, reporter, analysisFailed);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (AggregateException aggEx)
        {
            ClearSnapshots(entries);
            foreach (Exception ex in aggEx.Flatten().InnerExceptions)
            {
                StartupLogger.Log($"Mod population error: {ExceptionLogger.GetExceptionStack(ex)}", "ERROR");
                warnings.Add($"Async NPC list refresh error: {ExceptionLogger.GetExceptionStack(ex)}");
                failures++;
            }
        }
        catch (Exception ex)
        {
            ClearSnapshots(entries);
            StartupLogger.Log($"Mod population error: {ExceptionLogger.GetExceptionStack(ex)}", "ERROR");
            warnings.Add($"Unexpected error: {ExceptionLogger.GetExceptionStack(ex)}");
            failures++;
        }

        return new ModScanResult(entries, warnings, failures, _guestPrunes);
    }

    private static void ClearSnapshots(IEnumerable<ModScanEntry> entries)
    {
        foreach (ModScanEntry entry in entries)
        {
            entry.LastKnownState = null;
        }
    }

    public void SaveToSettings(IReadOnlyCollection<ModSetting> models)
    {
        int before = _settings.ModSettings.Count;
        // An Invalid environment yields a degraded list that would clobber good persisted settings; a fresh install (nothing persisted) is allowed.
        if (_environmentStateProvider.Status != EnvironmentStateProvider.EnvironmentStatus.Valid && before > 0)
        {
            string msg = $"SaveModSettingsToModel SKIPPED - environment status is {_environmentStateProvider.Status}; preserving {before} existing persisted ModSettings rather than overwriting from {models.Count} in-memory entries.";
            BsaContentsDiag.Log(msg);
            StartupLogger.Log(msg, "WARN");
            return;
        }

        _settings.ModSettings.Clear();
        foreach (ModSetting model in models)
        {
            if (!string.IsNullOrWhiteSpace(model.DisplayName) &&
                (model.CorrespondingModKeys.Count != 0 || model.CorrespondingFolderPaths.Count != 0))
            {
                _settings.ModSettings.Add(model);
            }
        }

        // Hidden entries are absent from models; keeping them lets turning the filter off restore them.
        foreach (ModSetting hidden in _modlistFilteredOutSettings)
        {
            if (!_settings.ModSettings.Any(m => m.DisplayName.Equals(hidden.DisplayName, StringComparison.OrdinalIgnoreCase)))
            {
                _settings.ModSettings.Add(hidden);
            }
        }

        if (_modlistFilteredOutSettings.Count > 0)
        {
            StartupLogger.Log($"modlist filter: kept {_modlistFilteredOutSettings.Count} hidden mod entries in settings");
        }
    }

    public void UpdateCorrespondingModKeys(ModScanEntry entry, IEnumerable<ModKey>? explicitModKeys = null)
    {
        if (entry.IsAutoGenerated && explicitModKeys == null)
        {
            return;
        }

        var keys = new List<ModKey>();
        if (entry.IsAutoGenerated)
        {
            if (explicitModKeys != null)
            {
                keys.AddRange(explicitModKeys);
            }
        }
        else
        {
            foreach (string path in entry.CorrespondingFolderPaths)
            {
                keys.AddRange(_aux.GetModKeysInDirectory(path, new List<string>(), false));
            }
        }

        entry.CorrespondingModKeys.Clear();
        entry.CorrespondingModKeys.AddRange(keys);
        RecomputeResourceOnlyPlugins(entry);
    }

    private static ModScanEntry NewFolderEntry(string modFolderPath, List<ModKey> keys) =>
        new(new ModSetting
        {
            DisplayName = Path.GetFileName(modFolderPath) ?? "Invalid Path",
            CorrespondingFolderPaths = new List<string> { modFolderPath },
            CorrespondingModKeys = keys.ToList(),
        });

    private static ModScanEntry NewMugshotOnlyEntry(string displayName, string mugshotPath) =>
        new(new ModSetting { DisplayName = displayName, MugShotFolderPaths = new List<string> { mugshotPath } })
        {
            IsMugshotOnlyEntry = true,
        };

    internal static ModScanEntry NewEntryFromModel(ModSetting model)
    {
        ModSetting setting = JSONhandler.CloneViaJSON(model) ?? model;
        setting.LockedFolderPaths = (setting.LockedFolderPaths ?? new List<string>())
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        setting.ResourceOnlyModKeys ??= new HashSet<ModKey>();
        setting.PluginMergeInOverrides ??= new Dictionary<ModKey, bool>();
        setting.NpcPluginDisambiguation ??= new Dictionary<FormKey, ModKey>();
        setting.Keywords ??= new HashSet<string>();
        setting.DetectedWigArmors ??= new HashSet<FormKey>();
        setting.DetectedWigArmatures ??= new HashSet<FormKey>();
        setting.DetectedAntlerArmors ??= new HashSet<FormKey>();
        setting.DetectedAntlerArmatures ??= new HashSet<FormKey>();
        setting.DetectedAntlerHeadParts ??= new HashSet<FormKey>();
        setting.NpcWigSources ??= new Dictionary<FormKey, List<NpcWigSource>>();
        return new ModScanEntry(setting);
    }

    private static void ShowMessage(string message)
    {
        StartupLogger.Log(message, "WARN");
    }

    [GeneratedRegex(@"^(?<hex>[0-9A-F]{8})\.(png|jpg|jpeg|bmp)$", RegexOptions.IgnoreCase | RegexOptions.Compiled, "en-US")]
    private static partial Regex MyRegex();
}
