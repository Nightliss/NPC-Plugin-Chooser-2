using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Reactive;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Text;
using Avalonia.Media;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Plugins.Cache;
using Mutagen.Bethesda.Skyrim;
using Mutagen.Bethesda.Strings;
using Newtonsoft.Json;
using Noggog; // For IsNullOrWhitespace
using NPC2.Core.Models;
using NPC2.Core.Services;
using NPC2.Core.Services.SetupValidation;
using NPC2.Core.Services.Ui;
using NPC2.Gui.Services;
using NPC2.Gui.Services.CharacterViewerHost;
using NPC2.Gui.ViewModels.SetupWizard;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using SkyRender;
using SkyRender.Avalonia;
using Splat;

namespace NPC2.Gui.ViewModels;

/// <summary>
/// Row VM for the "Non-Appearance Mods" list in the Settings view. Wraps the
/// path/reason pair from <see cref="Settings.CachedNonAppearanceMods"/> with
/// the optional missing-master annotation from
/// <see cref="Settings.CachedMissingMasterMods"/> so the row can render red and
/// surface a tooltip telling the user which masters to install.
/// </summary>
public class CachedNonAppearanceModEntry
{
    public string Path { get; }
    public string Reason { get; }
    public bool IsMissingMasters { get; }
    public IReadOnlyList<string> MissingMasterNames { get; }
    public string TooltipText { get; }

    public CachedNonAppearanceModEntry(string path, string reason, IReadOnlyList<string>? missingMasters)
    {
        Path = path;
        Reason = reason;
        MissingMasterNames = missingMasters ?? System.Array.Empty<string>();
        IsMissingMasters = MissingMasterNames.Count > 0;

        if (IsMissingMasters)
        {
            TooltipText =
                "Missing masters at scan time:\n  • " + string.Join("\n  • ", MissingMasterNames)
                + "\n\nInstall these masters as separate mod folders, then click the refresh button to re-scan this entry.";
        }
        else
        {
            TooltipText = reason;
        }
    }
}

public class SettingsViewModel : ReactiveObject, IReorderTarget, IDisposable, IActivatableViewModel, ISettingsSaveRequester
{
    private readonly EnvironmentStateProvider _environmentStateProvider;
    private readonly Auxilliary _aux;
    private readonly Settings _model; // Renamed from settings to _model for clarity
    private readonly Lazy<NpcSelectionBarViewModel> _lazyNpcSelectionBar;
    private readonly Lazy<ModsViewModel> _lazyModListVM;
    private readonly NpcConsistencyProvider _consistencyProvider;
    private readonly Lazy<MainWindowViewModel> _lazyMainWindowVm;
    private readonly EasyNpcTranslator _easyNpcTranslator;
    private readonly BatchMugshotGenerator _batchMugshotGenerator;
    private readonly FaceFinderClient _faceFinderClient;
    private readonly EventLogger _eventLogger;
    private readonly IDialogService _dialogs;
    private readonly IFilePickerService _filePicker;
    private readonly IColorPickerService _colorPicker;
    private readonly IWindowService _windows;
    private readonly IUiThread _uiThread;
    private readonly IThemeService _themeService;
    private readonly IAppLifetime _appLifetime;

    public ViewModelActivator Activator { get; } = new ViewModelActivator();

    public int NumPluginsInEnvironment => _environmentStateProvider.NumPlugins;
    public int NumActivePluginsInEnvironment => _environmentStateProvider.NumActivePlugins;

    // Environment Status diagnostics. Surfaced under the existing status line in
    // SettingsView so users on non-standard installs (renamed folders, moved
    // drives) can see whether Mutagen's plugins.txt / Skyrim.ccc lookup succeeded
    // and how many CC plugins were detected vs how many actually reached the
    // resolved load order. All raised together from the OnEnvironmentUpdated
    // subscription that already fires for NumPluginsInEnvironment.
    public string EnvironmentDataFolderPath => _environmentStateProvider.DataFolderPath;
    public string EnvironmentLoadOrderFilePath => _environmentStateProvider.LoadOrderFilePath;
    public bool EnvironmentLoadOrderFileExists => _environmentStateProvider.LoadOrderFileExists;
    public string EnvironmentCreationClubListingsFilePath => _environmentStateProvider.CreationClubListingsFilePath;
    public string EnvironmentCreationClubListingsSource => _environmentStateProvider.CreationClubListingsSource.ToString();
    public int EnvironmentCreationClubPluginsCount => _environmentStateProvider.CreationClubPluginsCount;
    public int EnvironmentCreationClubPluginsInLoadOrderCount => _environmentStateProvider.CreationClubPluginsInLoadOrderCount;
    public bool EnvironmentLoadOrderIsVanillaOnly => _environmentStateProvider.LoadOrderIsVanillaOnly;
    public string EnvironmentArchiveListWarning => _environmentStateProvider.ArchiveListWarning;

    // --- Existing & Modified Properties ---
    [Reactive] public string ModsFolder { get; set; }
    [Reactive] public string MugshotsFolder { get; set; }
    [Reactive] public string FaceFinderMugshotsFolder { get; set; }
    [Reactive] public string AutogenMugshotsFolder { get; set; }
    [Reactive] public bool FilterByActiveMods { get; set; }
    [Reactive] public string ModlistPath { get; set; }
    [Reactive] public string AmethystPluginsPath { get; set; }
    [Reactive] public string SkyrimIniPath { get; set; }
    [Reactive] public SkyrimRelease SkyrimRelease { get; set; }
    public IReadOnlyList<SkyrimRelease> SkyrimReleases { get; } = SkyrimReleaseChoices.All;

    [Reactive] public bool UseFaceFinderFallback { get; set; }
    [Reactive] public bool CacheFaceFinderImages { get; set; }
    [Reactive] public bool LogFaceFinderRequests { get; set; }
    [Reactive] public bool UseAutoGeneration { get; set; }
    [Reactive] public bool EnableLiveTilesOnSelection { get; set; }
    [Reactive] public int MaxParallelPortraitRenders { get; set; }

    /// <summary>Ordered, user-rearrangeable list of mugshot sources tried at
    /// resolution time. Backed by <see cref="Settings.MugshotSourcePriority"/>;
    /// reordering this collection (via drag-drop on the settings
    /// ListBox) immediately writes the new order back to the model. Each item
    /// carries an <see cref="MugshotSourcePriorityItemViewModel.IsEnabled"/> flag
    /// driven by the matching feature toggle / folder check, so disabled
    /// sources render greyed-out but stay draggable.</summary>
    public ObservableCollection<MugshotSourcePriorityItemViewModel> MugshotSourcePriority { get; } = new();

    // --- Internal Mugshot (CharacterViewer) settings ---
    [Reactive] public InternalMugshotCameraMode InternalCameraMode { get; set; }
    public IEnumerable<InternalMugshotCameraMode> InternalCameraModeChoices { get; } = Enum.GetValues<InternalMugshotCameraMode>();

    // Decode-cache budget for the renderer's in-RAM texture/geometry caches.
    [Reactive] public RenderCacheMode MugshotCacheMode { get; set; }
    public IEnumerable<RenderCacheMode> MugshotCacheModeChoices { get; } = Enum.GetValues<RenderCacheMode>();
    [Reactive] public double MugshotCacheFixedGB { get; set; }
    [Reactive] public double MugshotCacheFreeRamPercent { get; set; }
    // DDS upload route; read once at startup (TextureUploadPolicy), so changes need a restart.
    [Reactive] public bool MugshotUseCompressedTextures { get; set; }
    // BSA serving mode; read once at startup (BsaAssetMode), so changes need a restart.
    [Reactive] public bool MugshotServeArchiveAssetsFromMemory { get; set; }
    [Reactive] public int MugshotArchiveMemoryBudgetMB { get; set; }
    // Background warm-ups (NpcMugshotPrewarmer); read when each warm-up starts, so live.
    [Reactive] public bool MugshotPrewarmNextNpc { get; set; }
    [Reactive] public bool MugshotWarmUpAtStartup { get; set; }

    [Reactive] public float InternalHeadTopFraction { get; set; }
    [Reactive] public float InternalHeadBottomFraction { get; set; }
    [Reactive] public float InternalYaw { get; set; }
    [Reactive] public float InternalPitch { get; set; }
    [Reactive] public float InternalHairAbovePadding { get; set; }
    [Reactive] public bool InternalIncludeAccessories { get; set; }

    /// <summary>Persisted attire defaults: applied to both the mugshot renderer
    /// and the 3D preview. The full-screen 3D popup exposes the same two toggles
    /// as non-persistent per-view overrides seeded from these.</summary>
    [Reactive] public bool InternalIncludeDefaultOutfit { get; set; }
    [Reactive] public bool InternalIncludeHeadgear { get; set; }
    /// <summary>Warning-icon visibility (mugshot tiles). Each also gates the
    /// stamping of its warning class into PNG metadata; unchecking re-stales
    /// exactly the mugshots that were displaying that icon (see
    /// MugshotStalenessChecker's icon-visibility drift check).</summary>
    [Reactive] public bool InternalShowMissingNpcAssetsIcon { get; set; }
    [Reactive] public bool InternalShowMissingOutfitAssetsIcon { get; set; }
    [Reactive] public bool InternalShowDataFolderAssetsIcon { get; set; }
    /// <summary>SolidColorBrush wrapping InternalMugshot.BackgroundR/G/B.
    /// Surfaced as a single property so the SettingsView color-picker swatch
    /// + "Change..." button can use one control instead of three byte
    /// textboxes. The WhenAnyValue subscription
    /// in the constructor decomposes it back into the model's R/G/B fields.</summary>
    [Reactive] public SolidColorBrush InternalBackgroundColor { get; set; } = new SolidColorBrush(Colors.DimGray);
    [Reactive] public int InternalOutputWidth { get; set; }
    [Reactive] public int InternalOutputHeight { get; set; }
    [Reactive] public bool InternalVanillaLooseOverridesBsa { get; set; }
    [Reactive] public bool InternalVanillaLooseOverridesModLoose { get; set; }

    /// <summary>Per-render diagnostic capture toggle. When on, the next
    /// live-preview load writes the full [AssetResolution] + renderer trace
    /// to <c>&lt;ExeDir&gt;\RenderLogs\&lt;ModName&gt;_&lt;FormKey&gt;.txt</c>.
    /// See <see cref="InternalMugshotSettings.LogRenderLogic"/>.</summary>
    [Reactive] public bool InternalLogRenderLogic { get; set; }

    /// <summary>Session-only toggle for the live-preview UC's visibility in
    /// the Settings panel. Starts false on each app open so the panel loads
    /// in its compact form (preview is heavyweight - GL control + scene
    /// upload - and most users edit non-preview settings far more often).
    /// The Show Preview button flips it on when the user wants to render.</summary>
    [Reactive] public bool InternalShowPreview { get; set; } = false;

    /// <summary>Toggles <see cref="InternalShowPreview"/>. Bound to the
    /// Show/Hide Preview button in the Internal renderer panel.</summary>
    public ReactiveCommand<Unit, Unit> ToggleInternalShowPreviewCommand { get; }

    /// <summary>Live preview view-model, created lazily: it needs a real GL surface, so building it before the Settings panel is shown is wasted work.</summary>
    [Reactive] public InternalMugshotPreviewViewModel? InternalMugshotPreviewVM { get; private set; }
    [Reactive] public SolidColorBrush MugshotBackgroundColor { get; set; }
    [Reactive] public string DefaultLightingJsonString { get; set; }
    [ObservableAsProperty] public bool IsLightingJsonValid { get; }
    [ObservableAsProperty] public string? AmethystPluginsError { get; }
    [ObservableAsProperty] public string? SkyrimIniError { get; }

    [Reactive] public bool AutoUpdateOldMugshots { get; set; }
    [Reactive] public bool AutoUpdateStaleMugshots { get; set; }
    [Reactive] public bool AutoUpdateMugshotsWithMissingAssets { get; set; }
    [Reactive] public bool AutoUpdateMugshotsWithMissingOutfitAssets { get; set; }
    [Reactive] public bool AssetValidatedMugshotsOnly { get; set; }
    [Reactive] public bool EnableNormalMapHack { get; set; }
    [Reactive] public bool UseModdedFallbackTextures { get; set; }
    [Reactive] public string SkyrimGamePath { get; set; }
    [Reactive] public MugshotSearchMode SelectedMugshotSearchModePC { get; set; }
    [Reactive] public MugshotSearchMode SelectedMugshotSearchModeFF { get; set; }
    public IEnumerable<MugshotSearchMode> MugshotSearchModes { get; } = Enum.GetValues<MugshotSearchMode>();

    // --- "Batch Generate Mugshots" scope selector ---
    // Dropdown to the left of the button: "All" plus the display name of each
    // data-containing (non-mugshot-only) mod that has NPCs to render. Selecting a
    // specific mod limits the batch to that mod; "All" processes every mod.
    public const string AllMugshotModsOption = "All";
    public ObservableCollection<string> MugshotGenerationModOptions { get; } = new() { AllMugshotModsOption };
    [Reactive] public string SelectedMugshotGenerationMod { get; set; } = AllMugshotModsOption;

    /// <summary>
    /// Rebuilds <see cref="MugshotGenerationModOptions"/> from the current mod list
    /// ("All" + each data-containing, non-mugshot-only mod that has NPCs). Called
    /// when the dropdown opens so it always reflects the live Mods tab. Preserves
    /// the current selection if it still exists, otherwise falls back to "All".
    /// </summary>
    public void RefreshMugshotGenerationModOptions()
    {
        string previousSelection = SelectedMugshotGenerationMod;

        List<string> dataModNames = _lazyModListVM.IsValueCreated
            ? _lazyModListVM.Value.AllModSettings
                .Where(m => !m.IsMugshotOnlyEntry
                            && m.NpcFormKeysToDisplayName != null
                            && m.NpcFormKeysToDisplayName.Count > 0
                            && !string.IsNullOrWhiteSpace(m.DisplayName))
                .Select(m => m.DisplayName)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToList()
            : new List<string>();

        MugshotGenerationModOptions.Clear();
        MugshotGenerationModOptions.Add(AllMugshotModsOption);
        foreach (string name in dataModNames)
        {
            MugshotGenerationModOptions.Add(name);
        }

        SelectedMugshotGenerationMod = MugshotGenerationModOptions.Contains(previousSelection)
            ? previousSelection
            : AllMugshotModsOption;
    }


    // --- FaceGen Analysis (per-mugshot polycount / size overlay) ---
    [Reactive] public bool EnableFaceGenAnalysis { get; set; }
    [Reactive] public bool ReportFaceGenSize { get; set; }
    [Reactive] public bool ReportFaceGenPolys { get; set; }
    [Reactive] public bool ReportFaceGenVerts { get; set; }
    [Reactive] public FaceGenAnalysisDisplayMode FaceGenDisplayMode { get; set; }
    public IEnumerable<FaceGenAnalysisDisplayMode> FaceGenDisplayModes { get; } =
        Enum.GetValues<FaceGenAnalysisDisplayMode>();
    [Reactive] public double FaceGenTextHeightPercent { get; set; }
    [Reactive] public FaceGenTooltipPosition FaceGenTooltipPosition { get; set; }
    public IEnumerable<FaceGenTooltipPosition> FaceGenTooltipPositions { get; } =
        Enum.GetValues<FaceGenTooltipPosition>();
    [Reactive] public FaceGenHighlightCriterion FaceGenHighlightCriterion { get; set; }
    public IEnumerable<FaceGenHighlightCriterion> FaceGenHighlightCriteria { get; } =
        Enum.GetValues<FaceGenHighlightCriterion>();
    [Reactive] public double FaceGenHighlightThreshold { get; set; }
    /// <summary>SolidColorBrush wrappers around the model's Color fields.
    /// Mirrors the InternalBackgroundColor pattern — the WhenAnyValue
    /// subscription in the constructor decomposes the brush back to a Color
    /// so persistence stays the same shape as MugshotBackgroundColor.</summary>
    [Reactive] public SolidColorBrush FaceGenHighlightColor { get; set; } = new SolidColorBrush(Colors.Red);
    [Reactive] public SolidColorBrush FaceGenNoHighlightColor { get; set; } = new SolidColorBrush(Colors.White);
    [Reactive] public SolidColorBrush FaceGenSpectrumLowColor { get; set; } = new SolidColorBrush(Colors.Blue);
    [Reactive] public SolidColorBrush FaceGenSpectrumMidColor { get; set; } = new SolidColorBrush(Colors.White);
    [Reactive] public SolidColorBrush FaceGenSpectrumHighColor { get; set; } = new SolidColorBrush(Colors.Red);
    [Reactive] public bool IsSpectrumMode { get; private set; }
    public ReactiveCommand<Unit, Unit> SelectFaceGenHighlightColorCommand { get; }
    public ReactiveCommand<Unit, Unit> SelectFaceGenNoHighlightColorCommand { get; }
    public ReactiveCommand<Unit, Unit> SelectFaceGenSpectrumLowColorCommand { get; }
    public ReactiveCommand<Unit, Unit> SelectFaceGenSpectrumMidColorCommand { get; }
    public ReactiveCommand<Unit, Unit> SelectFaceGenSpectrumHighColorCommand { get; }
    public ReactiveCommand<Unit, Unit> ClearFaceGenAnalysisCacheCommand { get; }

    // TargetPluginName now maps to the conceptual name in the model
    [Reactive] public string TargetPluginName { get; set; }

    // --- New Output Settings Properties ---
    [Reactive] public string OutputDirectory { get; set; }
    [Reactive] public bool AppendTimestampToOutputDirectory { get; set; }
    // Output backend (Settings.OutputBackend) and, under Recast, how the fields Recast cannot carry
    // are delivered (Settings.RecastMode). Dropdowns bind SelectedValue/Key like the other mode
    // dropdowns so the persisted enums stay the source of truth.
    [Reactive] public OutputBackend SelectedOutputBackend { get; set; }
    public IEnumerable<KeyValuePair<OutputBackend, string>> OutputBackends { get; } =
        HandlingModeDisplay.OutputBackendsInDisplayOrder
            .Select(b => new KeyValuePair<OutputBackend, string>(b, HandlingModeDisplay.ToDisplayString(b)))
            .ToList();
    [Reactive] public RecastMode SelectedRecastMode { get; set; }
    public IEnumerable<KeyValuePair<RecastMode, string>> RecastModes { get; } =
        HandlingModeDisplay.RecastModesInDisplayOrder
            .Select(m => new KeyValuePair<RecastMode, string>(m, HandlingModeDisplay.ToDisplayString(m)))
            .ToList();
    [Reactive] public int RecastPatchPriority { get; set; }
    [ObservableAsProperty] public bool IsRecastOptionsVisible { get; }
    [Reactive] public bool AutoEslIfy { get; set; } = true;
    [Reactive] public bool AutoSplitOutput { get; set; } = true;
    [Reactive] public bool SplitOutput { get; set; }
    [Reactive] public bool SplitOutputByGender { get; set; }
    [Reactive] public bool SplitOutputByRace { get; set; }
    [Reactive] public int? SplitOutputMaxNpcs { get; set; }

    [Reactive] public PatchingMode SelectedPatchingMode { get; set; }
    public IEnumerable<PatchingMode> PatchingModes { get; } = Enum.GetValues<PatchingMode>();
    [Reactive] public RecordOverrideHandlingMode SelectedRecordOverrideHandlingMode { get; set; }
    [Reactive] public int DefaultMaxNestedIntervalDepth { get; set; }
    [Reactive] public bool DefaultIncludeAllOverrides { get; set; }
    [Reactive] public bool IsDefaultOverrideHandlingControlsVisible { get; set; }
    [Reactive] public bool IsDefaultMaxNestedIntervalDepthVisible { get; set; }

    /// <summary>
    /// The global Override Roots default, which every mod entry follows unless it sets its own
    /// (per-mod ?? this ?? catalog appearance set). Null means the catalog default and is the
    /// value for anyone who has not deliberately changed it — including settings files written
    /// before the option existed, which is how existing installs adopt the narrowed roots.
    /// </summary>
    [Reactive] public HashSet<NpcRootField>? DefaultOverrideTraversalRoots { get; set; }

    [ObservableAsProperty] public string? DefaultOverrideTraversalRootsSummary { get; }
    public ReactiveCommand<Unit, Unit> SetDefaultOverrideTraversalRootsCommand { get; }

    public IEnumerable<RecordOverrideHandlingMode> RecordOverrideHandlingModes { get; } =
        Enum.GetValues<RecordOverrideHandlingMode>();

    // Global Templated-NPC handling (Settings.TemplateHandlingMode): whether a
    // Traits-templated NPC keeps showing its template's face (selections on it
    // stay inert — the historical behaviour) or gets the template's appearance
    // copied onto its own record so its selection applies individually. Applies
    // to record and SkyPatcher output alike. The dropdown binds SelectedValue/Key
    // like the wig/antler mode dropdowns, so the persisted enum stays the source
    // of truth while the UI shows friendly names.
    [Reactive] public TemplateHandlingMode SelectedTemplateHandlingMode { get; set; }

    public IEnumerable<KeyValuePair<TemplateHandlingMode, string>> TemplateHandlingModes { get; } =
        HandlingModeDisplay.TemplateModesInDisplayOrder
            .Select(m => new KeyValuePair<TemplateHandlingMode, string>(m, HandlingModeDisplay.ToDisplayString(m)))
            .ToList();

    // Global default Wig / Antler Handling Modes (per-mod entries with "Default"
    // resolve to these; see Models.WigHandlingMode / Models.AntlerHandlingMode /
    // Settings.GetEffectiveWigMode / GetEffectiveAntlerMode). The dropdown lists
    // carry friendly display names in display order (None last — see
    // HandlingModeDisplay); the XAML binds SelectedValue/Key like the antler
    // block scope dropdown, so the persisted enum stays the source of truth.
    [Reactive] public WigHandlingMode SelectedDefaultWigHandlingMode { get; set; }
    [Reactive] public AntlerHandlingMode SelectedDefaultAntlerHandlingMode { get; set; }

    public IEnumerable<KeyValuePair<WigHandlingMode, string>> WigHandlingModes { get; } =
        HandlingModeDisplay.WigModesInDisplayOrder
            .Select(m => new KeyValuePair<WigHandlingMode, string>(m, HandlingModeDisplay.ToDisplayString(m)))
            .ToList();

    public IEnumerable<KeyValuePair<AntlerHandlingMode, string>> AntlerHandlingModes { get; } =
        HandlingModeDisplay.AntlerModesInDisplayOrder
            .Select(m => new KeyValuePair<AntlerHandlingMode, string>(m, HandlingModeDisplay.ToDisplayString(m)))
            .ToList();

    // Global default for whether a Convert To Headparts wig is re-tinted with the
    // NPC's hair color (Settings.DefaultWigHairTintMode; per-mod entries with
    // "Default" resolve to this via Settings.GetEffectiveWigHairTintMode).
    [Reactive] public WigHairTintMode SelectedDefaultWigHairTintMode { get; set; }

    // Settings.EmulateRaceMenuHairSlotTint: render-only RaceMenu hair-slot tint
    // emulation for worn wigs (mugshots + 3D preview; never the patch output).
    [Reactive] public bool EmulateRaceMenuHairSlotTint { get; set; }

    public IEnumerable<KeyValuePair<WigHairTintMode, string>> WigHairTintModes { get; } =
        HandlingModeDisplay.WigHairTintModesInDisplayOrder
            .Select(m => new KeyValuePair<WigHairTintMode, string>(m, HandlingModeDisplay.ToDisplayString(m)))
            .ToList();

    // Scope of manually-designated antler head-part blocking (Settings.ManualAntlerBlockScope):
    // how broadly a designated EditorID is treated as an antler across the load order.
    [Reactive] public AntlerBlockScope SelectedAntlerBlockScope { get; set; }

    public IEnumerable<KeyValuePair<AntlerBlockScope, string>> AntlerBlockScopes { get; } = new[]
    {
        new KeyValuePair<AntlerBlockScope, string>(AntlerBlockScope.AllNpcs, "All NPCs (any mod)"),
        new KeyValuePair<AntlerBlockScope, string>(AntlerBlockScope.SameMod, "Same mod only"),
        new KeyValuePair<AntlerBlockScope, string>(AntlerBlockScope.SpecificNpc, "Specific NPC(s) only"),
    };

    // Scope of manual is/is-not-a-wig ArmorAddon designations
    // (Settings.ManualWigBlockScope) — same semantics as the antler scope,
    // applied to the "Set Wig Meshes" selector's entries.
    [Reactive] public AntlerBlockScope SelectedWigBlockScope { get; set; }

    public IEnumerable<KeyValuePair<AntlerBlockScope, string>> WigBlockScopes => AntlerBlockScopes;

    // Settings.PublishForwardedOutfitsToDistributors: whether a wig/antler outfit
    // forwarded onto an NPC whose outfit is assigned by SkyPatcher/SPID gets
    // republished through that distributor (otherwise it is overwritten in game).
    [Reactive] public bool PublishForwardedOutfitsToDistributors { get; set; }

    public ReactiveCommand<Unit, Unit> ShowOverrideHandlingModeHelpCommand { get; }

    // --- New EasyNPC Transfer Properties ---
    // Assuming ModKeyMultiPicker binds directly to an ObservableCollection-like source
    // We will wrap the HashSet from the model. Consider a more robust solution if direct binding causes issues.
    [Reactive] public ModSelectorViewModel ExclusionSelectorViewModel { get; private set; }
    [ObservableAsProperty] public IEnumerable<ModKey>? AvailablePluginsForExclusion { get; }

    // --- Bat File Properties
    [Reactive] public string BatFilePreCommands { get; set; }
    [Reactive] public string BatFilePostCommands { get; set; }

    // --- Read-only properties reflecting environment state ---
    [ObservableAsProperty] public EnvironmentStateProvider.EnvironmentStatus EnvironmentStatus { get; }
    [ObservableAsProperty] public string? EnvironmentErrorText { get; }

    // --- Properties for modifying EasyNPC Import/Export ---
    [Reactive] public bool AddMissingNpcsOnUpdate { get; set; } = true; // Default to true

    // --- Properties for Auto-Selection of NPC Appearances
    [Reactive] public ModSelectorViewModel ImportFromLoadOrderExclusionSelectorViewModel { get; private set; }

    // --- NEW: Properties for Non-Appearance Mod Filtering ---
    [Reactive] public string NonAppearanceModFilterText { get; set; } = string.Empty;
    public ObservableCollection<CachedNonAppearanceModEntry> FilteredNonAppearanceMods { get; } = new();

    // MODIFIED: Type changed to handle dictionary from model
    public ObservableCollection<CachedNonAppearanceModEntry> CachedNonAppearanceMods { get; private set; }

    // True when at least one entry in CachedNonAppearanceMods has missing masters.
    // Drives the red banner above the list in the Settings view. Updated explicitly
    // by the few code paths that mutate the collection (constructor, refresh, rescan,
    // remove); a reactive composition over the non-reactive collection property is
    // brittle and was failing to fire on initial population.
    [Reactive] public bool HasMissingMasterMods { get; private set; }

    // --- Properties for Ignored Mods ---
    [Reactive] public string IgnoredModFilterText { get; set; } = string.Empty;
    public ObservableCollection<string> IgnoredMods { get; } = new();
    public ObservableCollection<string> FilteredIgnoredMods { get; } = new();

    // --- New: Properties for display settings
    [Reactive] public bool NormalizeImageDimensions { get; set; }
    [Reactive] public int MaxMugshotsToFit { get; set; }
    [Reactive] public string SelectedThemeName { get; set; } = ThemeService.DefaultTheme;
    public ObservableCollection<string> AvailableThemes { get; } = new();
    [Reactive] public string SelectedTabStyle { get; set; } = "Box";
    public List<string> AvailableTabStyles { get; } = new() { "Box", "Underline" };
    [Reactive] public string SelectedNpcSelectionIndicator { get; set; } = "Bar";
    public List<string> AvailableNpcSelectionIndicators { get; } = new() { "None", "Bar", "Text Color" };

    [Reactive] public bool SuppressPopupWarnings { get; set; }
    [Reactive] public bool AutoAdvanceAfterSelection { get; set; }

    // --- NEW: Localization Settings ---
    [Reactive] public bool IsLocalizationEnabled { get; set; }
    [Reactive] public Language? SelectedLocalizationLanguage { get; set; }

    public IEnumerable<Language> AvailableLanguages { get; } = Enum.GetValues<Language>();
    [Reactive] public bool FixGarbledText { get; set; } = true;

    // --- NPC Display ---
    [Reactive] public bool ShowNpcNameInList { get; set; } = true;
    [Reactive] public bool ShowNpcEditorIdInList { get; set; }
    [Reactive] public bool ShowNpcFormKeyInList { get; set; }
    [Reactive] public bool ShowNpcFormIdInList { get; set; }
    [Reactive] public string NpcListSeparator { get; set; } = " | ";
    [Reactive] public bool ShowTemplateStatusInList { get; set; } = true;
    [Reactive] public TemplateIconPosition TemplateIconPosition { get; set; } = TemplateIconPosition.Left;
    [Reactive] public bool GroupTemplatedNpcsInList { get; set; }
    [Reactive] public bool GroupSameNameNpcsInList { get; set; }
    [Reactive] public bool HideInheritingTemplatedNpcs { get; set; }
    public IEnumerable<TemplateIconPosition> TemplateIconPositions { get; } = Enum.GetValues<TemplateIconPosition>();

    [Reactive] public bool LogActivity { get; set; }
    [Reactive] public bool LogStartup { get; set; }
    [Reactive] public bool LogRecordProvenance { get; set; }
    [Reactive] public bool LogAssetProvenance { get; set; }

    // --- Per-NPC logging (Settings > Logging) ---
    // Editable list of NPCs the Validator/Patcher write a full trace for. The
    // search box filters the user's *selected* NPCs by name/EditorID/FormKey;
    // clicking a match adds it to the list. Backed by Settings.NpcsToLog.
    [Reactive] public string NpcLogSearchText { get; set; } = string.Empty;
    [Reactive] public bool HasNpcLogSearchResults { get; set; }
    public ObservableCollection<LoggedNpcViewModel> LoggedNpcs { get; } = new();
    public ObservableCollection<LoggedNpcViewModel> NpcLogSearchResults { get; } = new();

    // --- Collapsible sections ---
    // One per Expander in SettingsView. The caption passed to MakeSection doubles as the
    // persistence key, so it must match the Expander's Header; changing one resets that
    // section to the default below on the next launch. Only the three sections a user
    // needs on a first run start open — the rest of the page is a wall of advanced
    // options that is easier to navigate collapsed.
    public SettingsSectionViewModel SectionGameEnvironment { get; }
    public SettingsSectionViewModel SectionModEnvironment { get; }
    public SettingsSectionViewModel SectionOutputSettings { get; }
    public SettingsSectionViewModel SectionHeadEditing { get; }
    public SettingsSectionViewModel SectionMugshotSettings { get; }
    public SettingsSectionViewModel SectionFaceGenAnalysis { get; }
    public SettingsSectionViewModel SectionDisplaySettings { get; }
    public SettingsSectionViewModel SectionEasyNpcTransfer { get; }
    public SettingsSectionViewModel SectionLoadOrderImport { get; }
    public SettingsSectionViewModel SectionModImport { get; }
    public SettingsSectionViewModel SectionRejectedNpcs { get; }
    public SettingsSectionViewModel SectionSpawnBatFile { get; }
    public SettingsSectionViewModel SectionLogging { get; }
    public SettingsSectionViewModel SectionSettingsBackup { get; }

    // --- Rejected NPCs viewer (nested at the end of Mod Import Settings) ---
    public RejectedNpcsViewModel RejectedNpcs { get; } = new();

    private SettingsSectionViewModel MakeSection(string caption, bool defaultExpanded) =>
        new(caption, defaultExpanded, _model.SettingsViewExpandedSections);

    // For throttled saving
    private readonly Subject<Unit> _saveRequestSubject = new Subject<Unit>();
    private readonly CompositeDisposable _disposables = new CompositeDisposable(); // To manage subscriptions
    private readonly TimeSpan _saveThrottleTime = TimeSpan.FromMilliseconds(1500);

    // --- Commands ---
    public ReactiveCommand<Unit, Unit> SelectGameFolderCommand { get; }
    public ReactiveCommand<Unit, Unit> BackUpSettingsCommand { get; }
    public ReactiveCommand<Unit, Unit> RestoreSettingsCommand { get; }
    public ReactiveCommand<Unit, Unit> SelectModsFolderCommand { get; }
    public ReactiveCommand<Unit, Unit> LaunchSetupWizardCommand { get; }
    public ReactiveCommand<Unit, Unit> SelectMugshotsFolderCommand { get; }
    public ReactiveCommand<Unit, Unit> SelectFaceFinderMugshotsFolderCommand { get; }
    public ReactiveCommand<Unit, Unit> SelectAutogenMugshotsFolderCommand { get; }
    public ReactiveCommand<Unit, Unit> ResetFaceFinderMugshotsFolderCommand { get; }
    public ReactiveCommand<Unit, Unit> ResetAutogenMugshotsFolderCommand { get; }
    public ReactiveCommand<Unit, Unit> SelectOutputDirectoryCommand { get; } // New
    public ReactiveCommand<Unit, Unit> ShowPatchingModeHelpCommand { get; } // New
    public ReactiveCommand<Unit, Unit> ImportEasyNpcCommand { get; } // New
    public ReactiveCommand<Unit, Unit> ImportEasyNpcAutosaveCommand { get; }
    public ReactiveCommand<Unit, Unit> ExportEasyNpcCommand { get; } // New
    public ReactiveCommand<bool, Unit> UpdateEasyNpcProfileCommand { get; } // Takes bool parameter
    public ReactiveCommand<string, Unit> RemoveCachedModCommand { get; }
    public ReactiveCommand<string, Unit> RescanCachedModCommand { get; }
    public ReactiveCommand<Unit, Unit> OpenModLinkerCommand { get; }
    public ReactiveCommand<Unit, Unit> DeleteCachedFaceFinderImagesCommand { get; }
    public ReactiveCommand<Unit, Unit> SelectModlistCommand { get; }
    public ReactiveCommand<Unit, Unit> SelectAmethystPluginsCommand { get; }
    public ReactiveCommand<Unit, Unit> SelectSkyrimIniCommand { get; }
    public ReactiveCommand<Unit, Unit> SelectBackgroundColorCommand { get; }
    public ReactiveCommand<Unit, Unit> SelectInternalBackgroundColorCommand { get; }
    public ReactiveCommand<Unit, Unit> DeleteAutoGeneratedMugshotsCommand { get; }
    public ReactiveCommand<Unit, Unit> GenerateAllMugshotsCommand { get; }
    public ReactiveCommand<Unit, Unit> BatchDownloadFaceFinderMugshotsCommand { get; }
    public ReactiveCommand<Unit, Unit> ShowFullEnvironmentErrorCommand { get; }
    public ReactiveCommand<Unit, Unit> AddIgnoredModCommand { get; }
    public ReactiveCommand<string, Unit> RemoveIgnoredModCommand { get; }
    public ReactiveCommand<LoggedNpcViewModel, Unit> AddNpcToLogCommand { get; }
    public ReactiveCommand<LoggedNpcViewModel, Unit> RemoveNpcFromLogCommand { get; }

    private readonly FaceGenAnalysisCache _faceGenAnalysisCache;

    public SettingsViewModel(
        EnvironmentStateProvider environmentStateProvider,
        Auxilliary aux,
        Settings settingsModel,
        Lazy<NpcSelectionBarViewModel> lazyNpcSelectionBar,
        Lazy<ModsViewModel> lazyModListVm,
        NpcConsistencyProvider consistencyProvider,
        Lazy<MainWindowViewModel> lazyMainWindowVm,
        EasyNpcTranslator easyNpcTranslator,
        BatchMugshotGenerator batchMugshotGenerator,
        FaceFinderClient faceFinderClient,
        EventLogger eventLogger,
        FaceGenAnalysisCache faceGenAnalysisCache,
        IDialogService dialogs,
        IFilePickerService filePicker,
        IColorPickerService colorPicker,
        IWindowService windows,
        IUiThread uiThread,
        IThemeService themeService,
        IAppLifetime appLifetime)
    {
        _dialogs = dialogs;
        _filePicker = filePicker;
        _colorPicker = colorPicker;
        _windows = windows;
        _uiThread = uiThread;
        _themeService = themeService;
        _appLifetime = appLifetime;
        _model = settingsModel;
        _faceGenAnalysisCache = faceGenAnalysisCache;

        // Rebuilt rather than just null-coalesced: Newtonsoft deserializes the dictionary
        // with the default (ordinal) comparer, dropping the case-insensitivity the model's
        // initializer declares. The sections write straight into this instance, so it has
        // to be the one SaveSettings serializes — assign it back to the model.
        _model.SettingsViewExpandedSections = new Dictionary<string, bool>(
            _model.SettingsViewExpandedSections ?? new Dictionary<string, bool>(),
            StringComparer.OrdinalIgnoreCase);

        SectionGameEnvironment = MakeSection("Game Environment", defaultExpanded: true);
        SectionModEnvironment = MakeSection("Mod Environment", defaultExpanded: true);
        SectionOutputSettings = MakeSection("Output Settings", defaultExpanded: true);
        SectionHeadEditing = MakeSection("Head Editing", defaultExpanded: false);
        SectionMugshotSettings = MakeSection("Mugshot Settings", defaultExpanded: false);
        SectionFaceGenAnalysis = MakeSection("FaceGen Analysis", defaultExpanded: false);
        SectionDisplaySettings = MakeSection("Display Settings", defaultExpanded: false);
        SectionEasyNpcTransfer = MakeSection("EasyNPC Transfer", defaultExpanded: false);
        SectionLoadOrderImport = MakeSection("Load Order Import Settings", defaultExpanded: false);
        SectionModImport = MakeSection("Mod Import Settings", defaultExpanded: false);
        SectionRejectedNpcs = MakeSection("Rejected NPCs", defaultExpanded: false);
        SectionSpawnBatFile = MakeSection("Spawn Bat File Options", defaultExpanded: false);
        SectionLogging = MakeSection("Logging", defaultExpanded: false);
        SectionSettingsBackup = MakeSection("Settings Backup", defaultExpanded: false);

        // The rejection logs are read only once the user opens the panel — the folder holds one
        // file per mod and can run to tens of thousands of lines, which is not worth paying for
        // at startup when nobody has asked to see it.
        SectionRejectedNpcs.WhenAnyValue(x => x.IsExpanded)
            .Where(isExpanded => isExpanded)
            .Take(1)
            .SelectMany(_ => Observable.FromAsync(() => RejectedNpcs.EnsureLoadedAsync()))
            .Subscribe(
                _ => { },
                ex => Debug.WriteLine($"Rejected NPCs load failed: {ExceptionLogger.GetExceptionStack(ex)}"))
            .DisposeWith(_disposables);


        _environmentStateProvider = environmentStateProvider;
        _environmentStateProvider.OnEnvironmentUpdated
            .ObserveOn(RxApp.MainThreadScheduler) // Ensure UI updates happen on the UI thread
            .Subscribe(_ =>
            {
                this.RaisePropertyChanged(nameof(NumPluginsInEnvironment));
                this.RaisePropertyChanged(nameof(NumActivePluginsInEnvironment));
                this.RaisePropertyChanged(nameof(EnvironmentDataFolderPath));
                this.RaisePropertyChanged(nameof(EnvironmentLoadOrderFilePath));
                this.RaisePropertyChanged(nameof(EnvironmentLoadOrderFileExists));
                this.RaisePropertyChanged(nameof(EnvironmentCreationClubListingsFilePath));
                this.RaisePropertyChanged(nameof(EnvironmentCreationClubListingsSource));
                this.RaisePropertyChanged(nameof(EnvironmentCreationClubPluginsCount));
                this.RaisePropertyChanged(nameof(EnvironmentCreationClubPluginsInLoadOrderCount));
                this.RaisePropertyChanged(nameof(EnvironmentLoadOrderIsVanillaOnly));
                this.RaisePropertyChanged(nameof(EnvironmentArchiveListWarning));
            })
            .DisposeWith(_disposables);

        SkyrimRelease = _model.SkyrimRelease;
        SkyrimGamePath = _model.SkyrimGamePath;
        AmethystPluginsPath = _model.AmethystPluginsPath ?? string.Empty;
        SkyrimIniPath = _model.SkyrimIniPath ?? string.Empty;
        TargetPluginName = _model.OutputPluginName;
        if (TargetPluginName.IsNullOrEmpty())
        {
            TargetPluginName = EnvironmentStateProvider.DefaultPluginName;
        }

        // Now that the environment parameters have been set, initialize the environment
        StartupLogger.Log($"Setting environment target: {SkyrimRelease}, path: {SkyrimGamePath}");
        _environmentStateProvider.LoadOrderFileOverride = LoadOrderFileOverrideOrNull();
        _environmentStateProvider.SkyrimIniOverride = SkyrimIniOverrideOrNull();
        _environmentStateProvider.SetEnvironmentTarget(SkyrimRelease, SkyrimGamePath, TargetPluginName, ResolveOutputModFolderForEnv());
        _appliedEnvironmentTarget = (SkyrimRelease, SkyrimGamePath, TargetPluginName, LoadOrderFileOverrideOrNull(), SkyrimIniOverrideOrNull());
        StartupLogger.Log("Updating environment (load order, link cache)");
        _environmentStateProvider.UpdateEnvironment();
        StartupLogger.Log($"Environment initialized, status: {_environmentStateProvider.Status}");
        // Finished environment initialization

        _aux = aux;
        _lazyNpcSelectionBar = lazyNpcSelectionBar;
        _lazyModListVM = lazyModListVm;
        _consistencyProvider = consistencyProvider;
        _lazyMainWindowVm = lazyMainWindowVm;
        _easyNpcTranslator = easyNpcTranslator;
        _batchMugshotGenerator = batchMugshotGenerator;
        _faceFinderClient = faceFinderClient;
        _eventLogger = eventLogger;

        // Initialize other VM properties from the model
        ModsFolder = _model.ModsFolder;
        MugshotsFolder = _model.MugshotsFolder;
        // Show the effective path so the user sees the actual folder being used.
        // The user-set value lives on the model; the VM displays the resolved
        // path (model value if non-empty, default fallback otherwise).
        FaceFinderMugshotsFolder = Settings.GetEffectiveFaceFinderMugshotsFolder(_model);
        AutogenMugshotsFolder = Settings.GetEffectiveAutogenMugshotsFolder(_model);
        FilterByActiveMods = _model.FilterByActiveModsMO2;
        ModlistPath = _model.MO2ModlistPath;

        // --- NEW: Mugshot Fallback Initialization ---

        UseFaceFinderFallback = _model.UseFaceFinderFallback;
        CacheFaceFinderImages = _model.CacheFaceFinderImages;
        LogFaceFinderRequests = _model.LogFaceFinderRequests;
        SelectedMugshotSearchModeFF = MugshotSearchMode.Fast;
        UseAutoGeneration = _model.UseAutoGeneration;
        EnableLiveTilesOnSelection = _model.EnableLiveTilesOnSelection;
        MaxParallelPortraitRenders = _model.MaxParallelPortraitRenders;

        // Seed the priority-list VMs from the persisted order. LoadSettings
        // back-fills missing entries, so the model list is guaranteed to
        // contain all three sources at this point.
        foreach (MugshotSourceType src in _model.MugshotSourcePriority)
        {
            MugshotSourcePriority.Add(new MugshotSourcePriorityItemViewModel(src));
        }
        RefreshMugshotSourceEnabledStates();

        // --- Internal Renderer Initialization ---
        InternalCameraMode = _model.InternalMugshot.CameraMode;
        MugshotCacheMode = _model.InternalMugshot.CacheMode;
        MugshotCacheFixedGB = _model.InternalMugshot.CacheFixedBudgetGB;
        MugshotCacheFreeRamPercent = _model.InternalMugshot.CacheFreeRamPercent;
        MugshotUseCompressedTextures = _model.InternalMugshot.UseCompressedTextures;
        MugshotServeArchiveAssetsFromMemory = _model.InternalMugshot.ServeArchiveAssetsFromMemory;
        MugshotArchiveMemoryBudgetMB = _model.InternalMugshot.ArchiveMemoryBudgetMB;
        MugshotPrewarmNextNpc = _model.InternalMugshot.PrewarmNextNpcMugshots;
        MugshotWarmUpAtStartup = _model.InternalMugshot.WarmUpRendererAtStartup;
        InternalHeadTopFraction = _model.InternalMugshot.HeadTopFraction;
        InternalHeadBottomFraction = _model.InternalMugshot.HeadBottomFraction;
        InternalYaw = _model.InternalMugshot.Yaw;
        InternalPitch = _model.InternalMugshot.Pitch;
        InternalHairAbovePadding = _model.InternalMugshot.HairAbovePadding;
        InternalIncludeAccessories = _model.InternalMugshot.IncludeAccessories;
        InternalIncludeDefaultOutfit = _model.InternalMugshot.IncludeDefaultOutfit;
        InternalIncludeHeadgear = _model.InternalMugshot.IncludeHeadgear;
        InternalShowMissingNpcAssetsIcon = _model.InternalMugshot.ShowMissingNpcAssetsIcon;
        InternalShowMissingOutfitAssetsIcon = _model.InternalMugshot.ShowMissingOutfitAssetsIcon;
        InternalShowDataFolderAssetsIcon = _model.InternalMugshot.ShowDataFolderAssetsIcon;
        InternalBackgroundColor = new SolidColorBrush(Color.FromRgb(
            _model.InternalMugshot.BackgroundR,
            _model.InternalMugshot.BackgroundG,
            _model.InternalMugshot.BackgroundB));
        InternalOutputWidth = _model.InternalMugshot.OutputWidth;
        InternalOutputHeight = _model.InternalMugshot.OutputHeight;
        InternalVanillaLooseOverridesBsa = _model.InternalMugshot.VanillaLooseOverridesBsa;
        InternalVanillaLooseOverridesModLoose = _model.InternalMugshot.VanillaLooseOverridesModLoose;
        InternalLogRenderLogic = _model.InternalMugshot.LogRenderLogic;
        // Render-pipeline params are owned by InternalMugshotPreviewViewModel now -
        // it pushes saved values into VM_CharacterViewer at construction and
        // mirrors edits back to _model.InternalMugshot.* with throttled save.

        // Lazily instantiate the preview VM the first time the Internal panel
        // becomes visible, so we don't pay the GL setup cost during startup.
        this.WhenAnyValue(x => x.UseAutoGeneration)
            .DistinctUntilChanged()
            .Where(visible => visible && InternalMugshotPreviewVM == null)
            .Subscribe(_ =>
            {
                try
                {
                    InternalMugshotPreviewVM = Locator.Current.GetService<InternalMugshotPreviewViewModel>();
                    if (InternalMugshotPreviewVM != null)
                    {
                        InternalMugshotPreviewVM.ResetRequested += RefreshInternalFromModel;
                        // Drag-to-rotate in Auto mode: live-update the Yaw/Pitch
                        // textboxes. Writing the bound VM properties triggers
                        // INPC for the textbox and the existing WhenAnyValue
                        // subscriptions write back to InternalMugshot.Yaw/Pitch.
                        InternalMugshotPreviewVM.AutoFramingYawPitchDragged += OnAutoFramingYawPitchDragged;
                    }
                }
                catch (Exception ex)
                {
                    Debug.WriteLine("Failed to resolve InternalMugshotPreviewViewModel: " + ex.Message);
                }
            }).DisposeWith(_disposables);

        // --- NEW: Portrait Creator Initialization ---
        AutoUpdateOldMugshots = _model.AutoUpdateOldMugshots;
        AutoUpdateStaleMugshots = _model.AutoUpdateStaleMugshots;
        AutoUpdateMugshotsWithMissingAssets = _model.AutoUpdateMugshotsWithMissingAssets;
        AutoUpdateMugshotsWithMissingOutfitAssets = _model.AutoUpdateMugshotsWithMissingOutfitAssets;
        AssetValidatedMugshotsOnly = _model.AssetValidatedMugshotsOnly;
        MugshotBackgroundColor = new SolidColorBrush(_model.MugshotBackgroundColor.ToAvalonia());

        DefaultLightingJsonString = _model.DefaultLightingJsonString;
        EnableNormalMapHack = _model.EnableNormalMapHack;
        UseModdedFallbackTextures = _model.UseModdedFallbackTextures;
        SelectedMugshotSearchModePC = MugshotSearchMode.Fast;

        OutputDirectory = _model.OutputDirectory;
        SelectedOutputBackend = _model.OutputBackend;
        SelectedRecastMode = _model.RecastMode;
        RecastPatchPriority = _model.RecastPatchPriority;
        AutoEslIfy = _model.AutoEslIfy;
        AutoSplitOutput = _model.AutoSplitOutput;
        SplitOutput = _model.SplitOutput;
        SplitOutputByGender = _model.SplitOutputByGender;
        SplitOutputByRace = _model.SplitOutputByRace;
        SplitOutputMaxNpcs = _model.SplitOutputMaxNpcs;
        AppendTimestampToOutputDirectory = _model.AppendTimestampToOutputDirectory;
        SelectedPatchingMode = _model.PatchingMode;
        SelectedTemplateHandlingMode = _model.TemplateHandlingMode;
        SelectedRecordOverrideHandlingMode = _model.DefaultRecordOverrideHandlingMode;
        SelectedDefaultWigHandlingMode = _model.DefaultWigHandlingMode;
        SelectedDefaultAntlerHandlingMode = _model.DefaultAntlerHandlingMode;
        SelectedDefaultWigHairTintMode = _model.DefaultWigHairTintMode;
        EmulateRaceMenuHairSlotTint = _model.InternalMugshot.EmulateRaceMenuHairSlotTint;
        SelectedAntlerBlockScope = _model.ManualAntlerBlockScope;
        SelectedWigBlockScope = _model.ManualWigBlockScope;
        PublishForwardedOutfitsToDistributors = _model.PublishForwardedOutfitsToDistributors;
        DefaultMaxNestedIntervalDepth = _model.DefaultMaxNestedIntervalDepth;
        DefaultOverrideTraversalRoots = _model.DefaultOverrideTraversalRoots == null
            ? null
            : new HashSet<NpcRootField>(_model.DefaultOverrideTraversalRoots);
        DefaultIncludeAllOverrides = _model.DefaultIncludeAllOverrides;
        UpdateDefaultOverrideControls();
        AddMissingNpcsOnUpdate = _model.AddMissingNpcsOnUpdate;
        BatFilePreCommands = _model.BatFilePreCommands;
        BatFilePostCommands = _model.BatFilePostCommands;
        NormalizeImageDimensions = _model.NormalizeImageDimensions;
        MaxMugshotsToFit = _model.MaxMugshotsToFit;
        SuppressPopupWarnings = _model.SuppressPopupWarnings;
        IsLocalizationEnabled = _model.LocalizationLanguage.HasValue;
        SelectedLocalizationLanguage = _model.LocalizationLanguage;
        FixGarbledText = _model.FixGarbledText;

        // --- FaceGen Analysis ---
        EnableFaceGenAnalysis = _model.EnableFaceGenAnalysis;
        ReportFaceGenSize = _model.ReportFaceGenSize;
        ReportFaceGenPolys = _model.ReportFaceGenPolys;
        ReportFaceGenVerts = _model.ReportFaceGenVerts;
        FaceGenDisplayMode = _model.FaceGenDisplayMode;
        FaceGenTextHeightPercent = _model.FaceGenTextHeightPercent;
        FaceGenTooltipPosition = _model.FaceGenTooltipPosition;
        FaceGenHighlightCriterion = _model.FaceGenHighlightCriterion;
        FaceGenHighlightThreshold = _model.FaceGenHighlightThreshold;
        FaceGenHighlightColor = new SolidColorBrush(_model.FaceGenHighlightColor.ToAvalonia());

        FaceGenNoHighlightColor = new SolidColorBrush(_model.FaceGenNoHighlightColor.ToAvalonia());

        FaceGenSpectrumLowColor = new SolidColorBrush(_model.FaceGenSpectrumLowColor.ToAvalonia());

        FaceGenSpectrumMidColor = new SolidColorBrush(_model.FaceGenSpectrumMidColor.ToAvalonia());

        FaceGenSpectrumHighColor = new SolidColorBrush(_model.FaceGenSpectrumHighColor.ToAvalonia());

        IsSpectrumMode = _model.FaceGenHighlightCriterion == FaceGenHighlightCriterion.Spectrum;

        // Populate available themes from the Themes folder
        foreach (string theme in _themeService.GetAvailableThemes())
        {
            AvailableThemes.Add(theme);
        }

        SelectedThemeName = _themeService.CurrentTheme;

        SelectedTabStyle = _model.TabStyle;
        SelectedNpcSelectionIndicator = _model.NpcSelectionIndicator;
        AutoAdvanceAfterSelection = _model.AutoAdvanceAfterSelection;
        ShowNpcNameInList = _model.ShowNpcNameInList;
        ShowNpcEditorIdInList = _model.ShowNpcEditorIdInList;
        ShowNpcFormKeyInList = _model.ShowNpcFormKeyInList;
        ShowNpcFormIdInList = _model.ShowNpcFormIdInList;
        NpcListSeparator = _model.NpcListSeparator;
        ShowTemplateStatusInList = _model.ShowTemplateStatusInList;
        TemplateIconPosition = _model.TemplateIconPosition;
        GroupTemplatedNpcsInList = _model.GroupTemplatedNpcsInList;
        GroupSameNameNpcsInList = _model.GroupSameNameNpcsInList;
        HideInheritingTemplatedNpcs = _model.HideInheritingTemplatedNpcs;

        LogActivity = _model.LogActivity;
        LogStartup = _model.LogStartup;
        LogRecordProvenance = _model.LogRecordProvenance;
        LogAssetProvenance = _model.LogAssetProvenance;

        ExclusionSelectorViewModel = new ModSelectorViewModel(); // Initialize early
        ImportFromLoadOrderExclusionSelectorViewModel = new ModSelectorViewModel();

        // Initialize the collection from the model, ordered by folder name for consistent display.
        CachedNonAppearanceMods = new ObservableCollection<CachedNonAppearanceModEntry>(
            _model.CachedNonAppearanceMods
                .OrderBy(kvp => Path.GetFileName(kvp.Key) ?? kvp.Key, StringComparer.OrdinalIgnoreCase)
                .Select(kvp => new CachedNonAppearanceModEntry(
                    kvp.Key,
                    kvp.Value,
                    _model.CachedMissingMasterMods.TryGetValue(kvp.Key, out List<string>? missing) ? missing : null)));

        // Initialize the ignored mods collection from the model.
        foreach (string? path in _model.IgnoredMods.OrderBy(p => Path.GetFileName(p) ?? p, StringComparer.OrdinalIgnoreCase))
        {
            IgnoredMods.Add(path);
        }

        // Commands (as before)
        SelectGameFolderCommand = ReactiveCommand.CreateFromTask(SelectGameFolderAsync).DisposeWith(_disposables);
        BackUpSettingsCommand = ReactiveCommand.CreateFromTask(BackUpSettingsAsync).DisposeWith(_disposables);
        RestoreSettingsCommand = ReactiveCommand.CreateFromTask(RestoreSettingsAsync).DisposeWith(_disposables);
        SelectModsFolderCommand = ReactiveCommand.CreateFromTask(SelectModsFolderAsync).DisposeWith(_disposables);
        LaunchSetupWizardCommand = ReactiveCommand.CreateFromTask(ShowSetupWizardAsync).DisposeWith(_disposables);
        SelectMugshotsFolderCommand =
            ReactiveCommand.CreateFromTask(SelectMugshotsFolderAsync).DisposeWith(_disposables);
        SelectFaceFinderMugshotsFolderCommand =
            ReactiveCommand.CreateFromTask(SelectFaceFinderMugshotsFolderAsync).DisposeWith(_disposables);
        SelectAutogenMugshotsFolderCommand =
            ReactiveCommand.CreateFromTask(SelectAutogenMugshotsFolderAsync).DisposeWith(_disposables);
        ResetFaceFinderMugshotsFolderCommand = ReactiveCommand.Create(() =>
        {
            FaceFinderMugshotsFolder = Settings.GetDefaultFaceFinderMugshotsFolder();
        }).DisposeWith(_disposables);
        ResetAutogenMugshotsFolderCommand = ReactiveCommand.Create(() =>
        {
            AutogenMugshotsFolder = Settings.GetDefaultAutogenMugshotsFolder();
        }).DisposeWith(_disposables);
        SelectModlistCommand = ReactiveCommand.CreateFromTask(SelectModlistAsync).DisposeWith(_disposables);
        SelectAmethystPluginsCommand = ReactiveCommand.CreateFromTask(SelectAmethystPluginsAsync).DisposeWith(_disposables);
        SelectSkyrimIniCommand = ReactiveCommand.CreateFromTask(SelectSkyrimIniAsync).DisposeWith(_disposables);
        SetDefaultOverrideTraversalRootsCommand =
            ReactiveCommand.CreateFromTask(SetDefaultOverrideTraversalRootsAsync).DisposeWith(_disposables);
        ToggleInternalShowPreviewCommand = ReactiveCommand.Create(
            () => { InternalShowPreview = !InternalShowPreview; }).DisposeWith(_disposables);
        SelectInternalBackgroundColorCommand = ReactiveCommand.CreateFromTask(SelectInternalBackgroundColorAsync).DisposeWith(_disposables);
        SelectFaceGenHighlightColorCommand = ReactiveCommand.CreateFromTask(
            () => PickFaceGenColorAsync(c => FaceGenHighlightColor = c, () => FaceGenHighlightColor.Color))
            .DisposeWith(_disposables);
        SelectFaceGenNoHighlightColorCommand = ReactiveCommand.CreateFromTask(
            () => PickFaceGenColorAsync(c => FaceGenNoHighlightColor = c, () => FaceGenNoHighlightColor.Color))
            .DisposeWith(_disposables);
        SelectFaceGenSpectrumLowColorCommand = ReactiveCommand.CreateFromTask(
            () => PickFaceGenColorAsync(c => FaceGenSpectrumLowColor = c, () => FaceGenSpectrumLowColor.Color))
            .DisposeWith(_disposables);
        SelectFaceGenSpectrumMidColorCommand = ReactiveCommand.CreateFromTask(
            () => PickFaceGenColorAsync(c => FaceGenSpectrumMidColor = c, () => FaceGenSpectrumMidColor.Color))
            .DisposeWith(_disposables);
        SelectFaceGenSpectrumHighColorCommand = ReactiveCommand.CreateFromTask(
            () => PickFaceGenColorAsync(c => FaceGenSpectrumHighColor = c, () => FaceGenSpectrumHighColor.Color))
            .DisposeWith(_disposables);
        ClearFaceGenAnalysisCacheCommand = ReactiveCommand.Create(
            () => _faceGenAnalysisCache.Clear()).DisposeWith(_disposables);
        SelectOutputDirectoryCommand =
            ReactiveCommand.CreateFromTask(SelectOutputDirectoryAsync).DisposeWith(_disposables);
        ShowPatchingModeHelpCommand = ReactiveCommand.CreateFromTask(ShowPatchingModeHelpAsync).DisposeWith(_disposables);
        ShowOverrideHandlingModeHelpCommand =
            ReactiveCommand.CreateFromTask(ShowOverrideHandlingModeHelpAsync).DisposeWith(_disposables);
        ImportEasyNpcCommand = ReactiveCommand.CreateFromTask(_easyNpcTranslator.ImportEasyNpc).DisposeWith(_disposables);
        ImportEasyNpcAutosaveCommand = ReactiveCommand.CreateFromTask(_easyNpcTranslator.ImportEasyNpcAutosave).DisposeWith(_disposables);
        ExportEasyNpcCommand = ReactiveCommand.CreateFromTask(
            () => _easyNpcTranslator.ExportEasyNpc(() => ExclusionSelectorViewModel.SaveToModel())).DisposeWith(_disposables);
        UpdateEasyNpcProfileCommand = ReactiveCommand.CreateFromTask<bool>(
            addMissing => _easyNpcTranslator.UpdateEasyNpcProfile(addMissing, () => ExclusionSelectorViewModel.SaveToModel()))
            .DisposeWith(_disposables);
        RemoveCachedModCommand = ReactiveCommand.Create<string>(path =>
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return;
            }

            // Remove from both underlying dictionaries
            _model.CachedNonAppearanceMods.Remove(path);
            _model.CachedMissingMasterMods.Remove(path);

            CachedNonAppearanceModEntry? itemToRemove = CachedNonAppearanceMods.FirstOrDefault(e => e.Path == path);
            if (itemToRemove != null)
            {
                CachedNonAppearanceMods.Remove(itemToRemove);
                FilteredNonAppearanceMods.Remove(itemToRemove);
            }

            UpdateHasMissingMasterMods();
        }).DisposeWith(_disposables);
        RescanCachedModCommand =
            ReactiveCommand.CreateFromTask<string>(RescanCachedModAsync).DisposeWith(_disposables);
        RescanCachedModCommand.ThrownExceptions
            .SubscribeSerialAsync(async ex => await _dialogs.ShowExceptionAsync("Failed to re-scan mod: ", ex))
            .DisposeWith(_disposables);
        AddIgnoredModCommand = ReactiveCommand.CreateFromTask(AddIgnoredModAsync).DisposeWith(_disposables);
        RemoveIgnoredModCommand = ReactiveCommand.Create<string>(path =>
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return;
            }

            _model.IgnoredMods.Remove(path);
            IgnoredMods.Remove(path);
            FilteredIgnoredMods.Remove(path);
        }).DisposeWith(_disposables);
        AddNpcToLogCommand = ReactiveCommand.Create<LoggedNpcViewModel>(AddNpcToLog).DisposeWith(_disposables);
        RemoveNpcFromLogCommand = ReactiveCommand.Create<LoggedNpcViewModel>(RemoveNpcFromLog).DisposeWith(_disposables);
        // Re-filter the selected NPCs as the user types (debounced).
        this.WhenAnyValue(x => x.NpcLogSearchText)
            .Throttle(TimeSpan.FromMilliseconds(200), RxApp.TaskpoolScheduler)
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(_ => UpdateNpcLogSearchResults())
            .DisposeWith(_disposables);
        OpenModLinkerCommand = ReactiveCommand.CreateFromTask(OpenModLinkerWindowAsync).DisposeWith(_disposables);
        DeleteCachedFaceFinderImagesCommand = ReactiveCommand.CreateFromTask(DeleteCachedFaceFinderImagesAsync).DisposeWith(_disposables);
        DeleteCachedFaceFinderImagesCommand.ThrownExceptions
            .SubscribeSerialAsync(async ex => await _dialogs.ShowExceptionAsync("Error deleting cached FaceFinder images: ", ex))
            .DisposeWith(_disposables);
        SelectBackgroundColorCommand = ReactiveCommand.CreateFromTask(SelectBackgroundColorAsync).DisposeWith(_disposables);
        DeleteAutoGeneratedMugshotsCommand = ReactiveCommand.CreateFromTask(DeleteAutoGeneratedMugshotsAsync).DisposeWith(_disposables);
        DeleteAutoGeneratedMugshotsCommand.ThrownExceptions
            .SubscribeSerialAsync(async ex => await _dialogs.ShowExceptionAsync("Error deleting auto-generated mugshots: ", ex))
            .DisposeWith(_disposables);
        GenerateAllMugshotsCommand = ReactiveCommand.CreateFromTask(GenerateAllMugshotsAsync).DisposeWith(_disposables);
        GenerateAllMugshotsCommand.ThrownExceptions
            .SubscribeSerialAsync(async ex => await _dialogs.ShowExceptionAsync("Error generating mugshots: ", ex))
            .DisposeWith(_disposables);
        BatchDownloadFaceFinderMugshotsCommand = ReactiveCommand.CreateFromTask(BatchDownloadFaceFinderMugshotsAsync).DisposeWith(_disposables);
        BatchDownloadFaceFinderMugshotsCommand.ThrownExceptions
            .SubscribeSerialAsync(async ex => await _dialogs.ShowExceptionAsync("Error downloading FaceFinder mugshots: ", ex))
            .DisposeWith(_disposables);

        ShowFullEnvironmentErrorCommand = ReactiveCommand.CreateFromTask(() =>
            _dialogs.ShowErrorAsync(EnvironmentErrorText ?? string.Empty, "Environment Error")).DisposeWith(_disposables);

        // Property subscriptions (as before, ensure .Skip(1) where appropriate if values are set above)
        // These update the model or _environmentStateProvider's direct properties
        this.WhenAnyValue(x => x.ModsFolder).Skip(1).Subscribe(s => _model.ModsFolder = s)
            .DisposeWith(_disposables);
        this.WhenAnyValue(x => x.MugshotsFolder).Skip(1).Subscribe(s => _model.MugshotsFolder = s)
            .DisposeWith(_disposables);
        // FaceFinder/Autogen folder write-through: persist to the model only
        // when the displayed value differs from the computed default. This way
        // the user's "use default" intent stays empty in Settings.json instead
        // of being stamped with an absolute path that would go stale if the
        // install relocates.
        this.WhenAnyValue(x => x.FaceFinderMugshotsFolder).Skip(1).Subscribe(s =>
        {
            _model.FaceFinderMugshotsFolder =
                string.Equals(s ?? string.Empty,
                    Settings.GetDefaultFaceFinderMugshotsFolder(),
                    StringComparison.OrdinalIgnoreCase)
                    ? string.Empty
                    : (s ?? string.Empty);
        }).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.AutogenMugshotsFolder).Skip(1).Subscribe(s =>
        {
            _model.AutogenMugshotsFolder =
                string.Equals(s ?? string.Empty,
                    Settings.GetDefaultAutogenMugshotsFolder(),
                    StringComparison.OrdinalIgnoreCase)
                    ? string.Empty
                    : (s ?? string.Empty);
        }).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.FilterByActiveMods).Skip(1)
            .Subscribe(b => _model.FilterByActiveModsMO2 = b).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.ModlistPath).Skip(1)
            .Subscribe(s => _model.MO2ModlistPath = s).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.AmethystPluginsPath).Skip(1)
            .Subscribe(s => _model.AmethystPluginsPath = s?.Trim() ?? string.Empty).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.AmethystPluginsPath)
            .Select(p => SetupValidators.PluginsFile(p).FirstOrDefault(f => f.Severity == SetupSeverity.Error)?.Message)
            .ToPropertyEx(this, x => x.AmethystPluginsError)
            .DisposeWith(_disposables);
        this.WhenAnyValue(x => x.SkyrimIniPath).Skip(1)
            .Subscribe(s => _model.SkyrimIniPath = s?.Trim() ?? string.Empty).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.SkyrimIniPath, x => x.SkyrimRelease)
            .Select(t => SetupValidators.SkyrimIni(t.Item1, t.Item2).FirstOrDefault(f => f.Severity == SetupSeverity.Error)?.Message)
            .ToPropertyEx(this, x => x.SkyrimIniError)
            .DisposeWith(_disposables);
        // Changing the filter used to affect only future scans; offer to apply it to the current
        // mod list right away. Throttled so picking a file and ticking the box prompts once.
        this.WhenAnyValue(x => x.FilterByActiveMods, x => x.ModlistPath).Skip(1)
            .Throttle(TimeSpan.FromMilliseconds(400), RxApp.TaskpoolScheduler)
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(_ => OfferToReapplyActiveModsFilter()).DisposeWith(_disposables);
        // --- NEW: Subscriptions for Mugshot Settings ---
        this.WhenAnyValue(x => x.UseFaceFinderFallback).Skip(1)
            .Subscribe(b => _model.UseFaceFinderFallback = b).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.CacheFaceFinderImages).Skip(1)
            .Subscribe(b => _model.CacheFaceFinderImages = b).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.LogFaceFinderRequests).Skip(1)
            .Subscribe(b => _model.LogFaceFinderRequests = b).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.SelectedMugshotSearchModeFF)
            .Skip(1)
            .Subscribe(mode => _model.SelectedMugshotSearchModeFF = mode)
            .DisposeWith(_disposables);
        this.WhenAnyValue(x => x.UseAutoGeneration).Skip(1)
            .Subscribe(b => _model.UseAutoGeneration = b).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.EnableLiveTilesOnSelection).Skip(1)
            .Subscribe(b =>
            {
                _model.EnableLiveTilesOnSelection = b;
                // A LiveTile entry in the source priority may now resolve
                // differently for the currently displayed NPC — rebuild its tiles.
                if (_lazyNpcSelectionBar.IsValueCreated)
                {
                    _lazyNpcSelectionBar.Value.RefreshCurrentNpcAppearanceSources();
                }
            }).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.MaxParallelPortraitRenders).Skip(1)
            .Subscribe(value =>
            {
                _model.MaxParallelPortraitRenders = value;
                // Live: in-flight renders finish normally.
                _batchMugshotGenerator.SetMaxParallelRenders(value);
            }).DisposeWith(_disposables);

        // Re-evaluate each priority item's IsEnabled whenever an upstream
        // toggle/folder changes. Keeping this logic in a single helper means
        // the UI's greyed-out state and the runtime "is this source eligible?"
        // check derive from the same predicate.
        this.WhenAnyValue(
                x => x.MugshotsFolder,
                x => x.UseFaceFinderFallback,
                x => x.UseAutoGeneration,
                x => x.EnableLiveTilesOnSelection)
            .Subscribe(_ => RefreshMugshotSourceEnabledStates())
            .DisposeWith(_disposables);

        MugshotSourcePriority.CollectionChanged += (_, _) =>
        {
            _model.MugshotSourcePriority =
                MugshotSourcePriority.Select(i => i.Source).ToList();
            RequestThrottledSave();
        };

        // Internal-renderer settings: write through to the model AND schedule
        // a throttled save so each edit persists within ~1.5s, independent of
        // the app-exit save path. Without RequestThrottledSave the value lives
        // in the in-memory model only, and any path that bypasses
        // OnApplicationExit (crash, OS shutdown, env going invalid mid-session)
        // would lose the edit even though the live preview reflected it.
        this.WhenAnyValue(x => x.MugshotCacheMode).Skip(1)
            .Subscribe(m => { _model.InternalMugshot.CacheMode = m; RequestThrottledSave(); }).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.MugshotCacheFixedGB).Skip(1)
            .Subscribe(g => { _model.InternalMugshot.CacheFixedBudgetGB = g; RequestThrottledSave(); }).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.MugshotCacheFreeRamPercent).Skip(1)
            .Subscribe(p => { _model.InternalMugshot.CacheFreeRamPercent = p; RequestThrottledSave(); }).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.MugshotUseCompressedTextures).Skip(1)
            .Subscribe(b => { _model.InternalMugshot.UseCompressedTextures = b; RequestThrottledSave(); }).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.MugshotServeArchiveAssetsFromMemory).Skip(1)
            .Subscribe(b => { _model.InternalMugshot.ServeArchiveAssetsFromMemory = b; RequestThrottledSave(); }).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.MugshotArchiveMemoryBudgetMB).Skip(1)
            .Subscribe(mb => { _model.InternalMugshot.ArchiveMemoryBudgetMB = mb; RequestThrottledSave(); }).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.MugshotPrewarmNextNpc).Skip(1)
            .Subscribe(b => { _model.InternalMugshot.PrewarmNextNpcMugshots = b; RequestThrottledSave(); }).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.MugshotWarmUpAtStartup).Skip(1)
            .Subscribe(b => { _model.InternalMugshot.WarmUpRendererAtStartup = b; RequestThrottledSave(); }).DisposeWith(_disposables);

        this.WhenAnyValue(x => x.InternalCameraMode).Skip(1)
            .Subscribe(m => { _model.InternalMugshot.CameraMode = m; RequestThrottledSave(); }).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.InternalHeadTopFraction).Skip(1)
            .Subscribe(f => { _model.InternalMugshot.HeadTopFraction = f; RequestThrottledSave(); }).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.InternalHeadBottomFraction).Skip(1)
            .Subscribe(f => { _model.InternalMugshot.HeadBottomFraction = f; RequestThrottledSave(); }).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.InternalYaw).Skip(1)
            .Subscribe(f => { _model.InternalMugshot.Yaw = f; RequestThrottledSave(); }).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.InternalPitch).Skip(1)
            .Subscribe(f => { _model.InternalMugshot.Pitch = f; RequestThrottledSave(); }).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.InternalHairAbovePadding).Skip(1)
            .Subscribe(f => { _model.InternalMugshot.HairAbovePadding = f; RequestThrottledSave(); }).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.InternalIncludeAccessories).Skip(1)
            .Subscribe(b => { _model.InternalMugshot.IncludeAccessories = b; RequestThrottledSave(); }).DisposeWith(_disposables);

        // Attire defaults: write through, save, and re-apply to the embedded
        // live preview (its floating overlay toggles are hidden — these panel
        // checkboxes are the control there). The popup uses its own
        // non-persistent overrides and isn't affected.
        this.WhenAnyValue(x => x.InternalIncludeDefaultOutfit).Skip(1)
            .Subscribe(b =>
            {
                _model.InternalMugshot.IncludeDefaultOutfit = b;
                RequestThrottledSave();
                InternalMugshotPreviewVM?.ReapplyAttireFromSettings();
            }).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.InternalIncludeHeadgear).Skip(1)
            .Subscribe(b =>
            {
                _model.InternalMugshot.IncludeHeadgear = b;
                RequestThrottledSave();
                InternalMugshotPreviewVM?.ReapplyAttireFromSettings();
            }).DisposeWith(_disposables);

        // Warning-icon visibility: write-through + save. Tiles pick the new
        // value up on their next apply/reload; unchecking additionally
        // re-stales stamped mugshots via MugshotStalenessChecker.
        this.WhenAnyValue(x => x.InternalShowMissingNpcAssetsIcon).Skip(1)
            .Subscribe(b => { _model.InternalMugshot.ShowMissingNpcAssetsIcon = b; RequestThrottledSave(); }).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.InternalShowMissingOutfitAssetsIcon).Skip(1)
            .Subscribe(b => { _model.InternalMugshot.ShowMissingOutfitAssetsIcon = b; RequestThrottledSave(); }).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.InternalShowDataFolderAssetsIcon).Skip(1)
            .Subscribe(b => { _model.InternalMugshot.ShowDataFolderAssetsIcon = b; RequestThrottledSave(); }).DisposeWith(_disposables);

        // --- FaceGen Analysis persistence ---
        this.WhenAnyValue(x => x.EnableFaceGenAnalysis).Skip(1)
            .Subscribe(b => { _model.EnableFaceGenAnalysis = b; RequestThrottledSave(); }).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.ReportFaceGenSize).Skip(1)
            .Subscribe(b => { _model.ReportFaceGenSize = b; RequestThrottledSave(); }).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.ReportFaceGenPolys).Skip(1)
            .Subscribe(b => { _model.ReportFaceGenPolys = b; RequestThrottledSave(); }).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.ReportFaceGenVerts).Skip(1)
            .Subscribe(b => { _model.ReportFaceGenVerts = b; RequestThrottledSave(); }).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.FaceGenDisplayMode).Skip(1)
            .Subscribe(m => { _model.FaceGenDisplayMode = m; RequestThrottledSave(); }).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.FaceGenTextHeightPercent).Skip(1)
            .Subscribe(v => { _model.FaceGenTextHeightPercent = v; RequestThrottledSave(); }).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.FaceGenTooltipPosition).Skip(1)
            .Subscribe(p => { _model.FaceGenTooltipPosition = p; RequestThrottledSave(); }).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.FaceGenHighlightCriterion).Skip(1)
            .Subscribe(c => { _model.FaceGenHighlightCriterion = c; RequestThrottledSave(); }).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.FaceGenHighlightThreshold).Skip(1)
            .Subscribe(v => { _model.FaceGenHighlightThreshold = v; RequestThrottledSave(); }).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.FaceGenHighlightColor).Skip(1)
            .Subscribe(b => { if (b != null) { _model.FaceGenHighlightColor = b.Color.ToRgba(); RequestThrottledSave(); } }).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.FaceGenNoHighlightColor).Skip(1)
            .Subscribe(b => { if (b != null) { _model.FaceGenNoHighlightColor = b.Color.ToRgba(); RequestThrottledSave(); } }).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.FaceGenSpectrumLowColor).Skip(1)
            .Subscribe(b => { if (b != null) { _model.FaceGenSpectrumLowColor = b.Color.ToRgba(); RequestThrottledSave(); } }).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.FaceGenSpectrumMidColor).Skip(1)
            .Subscribe(b => { if (b != null) { _model.FaceGenSpectrumMidColor = b.Color.ToRgba(); RequestThrottledSave(); } }).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.FaceGenSpectrumHighColor).Skip(1)
            .Subscribe(b => { if (b != null) { _model.FaceGenSpectrumHighColor = b.Color.ToRgba(); RequestThrottledSave(); } }).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.FaceGenHighlightCriterion)
            .Subscribe(c => IsSpectrumMode = (c == FaceGenHighlightCriterion.Spectrum)).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.InternalBackgroundColor).Skip(1)
            .Subscribe(brush =>
            {
                if (brush == null)
                {
                    return;
                }

                _model.InternalMugshot.BackgroundR = brush.Color.R;
                _model.InternalMugshot.BackgroundG = brush.Color.G;
                _model.InternalMugshot.BackgroundB = brush.Color.B;
                // Forward to the live viewer so the preview reflects the new
                // color on the next frame; lib WhenAnyValue on Viewer's
                // BackgroundColor pushes it through to Renderer.ClearColor.
                if (InternalMugshotPreviewVM != null)
                {
                    InternalMugshotPreviewVM.Viewer.BackgroundColor = brush.Color.ToRgbColor();
                }
                RequestThrottledSave();
            }).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.InternalOutputWidth).Skip(1)
            .Subscribe(i => { _model.InternalMugshot.OutputWidth = i; RequestThrottledSave(); }).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.InternalOutputHeight).Skip(1)
            .Subscribe(i => { _model.InternalMugshot.OutputHeight = i; RequestThrottledSave(); }).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.InternalVanillaLooseOverridesBsa).Skip(1)
            .Subscribe(b => { _model.InternalMugshot.VanillaLooseOverridesBsa = b; RequestThrottledSave(); }).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.InternalVanillaLooseOverridesModLoose).Skip(1)
            .Subscribe(b => { _model.InternalMugshot.VanillaLooseOverridesModLoose = b; RequestThrottledSave(); }).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.InternalLogRenderLogic).Skip(1)
            .Subscribe(b => { _model.InternalMugshot.LogRenderLogic = b; RequestThrottledSave(); }).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.AutoUpdateOldMugshots).Skip(1)
            .Subscribe(b => _model.AutoUpdateOldMugshots = b).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.AutoUpdateStaleMugshots).Skip(1)
            .Subscribe(b => _model.AutoUpdateStaleMugshots = b).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.AutoUpdateMugshotsWithMissingAssets).Skip(1)
            .Subscribe(b => _model.AutoUpdateMugshotsWithMissingAssets = b).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.AutoUpdateMugshotsWithMissingOutfitAssets).Skip(1)
            .Subscribe(b => _model.AutoUpdateMugshotsWithMissingOutfitAssets = b).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.AssetValidatedMugshotsOnly).Skip(1)
            .Subscribe(b => _model.AssetValidatedMugshotsOnly = b).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.EnableNormalMapHack).Skip(1)
            .Subscribe(b => _model.EnableNormalMapHack = b).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.UseModdedFallbackTextures).Skip(1)
            .Subscribe(b => _model.UseModdedFallbackTextures = b).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.OutputDirectory).Skip(1).Subscribe(s => _model.OutputDirectory = s)
            .DisposeWith(_disposables);
        this.WhenAnyValue(x => x.SelectedMugshotSearchModePC)
            .Skip(1)
            .Subscribe(mode => _model.SelectedMugshotSearchModePC = mode)
            .DisposeWith(_disposables);
        this.WhenAnyValue(x => x.AppendTimestampToOutputDirectory).Skip(1)
            .Subscribe(b => _model.AppendTimestampToOutputDirectory = b).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.SelectedPatchingMode).Skip(1).Subscribe(pm => _model.PatchingMode = pm)
            .DisposeWith(_disposables);
        this.WhenAnyValue(x => x.SelectedTemplateHandlingMode).Skip(1)
            .Subscribe(m =>
            {
                _model.TemplateHandlingMode = m;
                // The NPC list's red template-conflict marks depend on the mode.
                if (_lazyNpcSelectionBar.IsValueCreated)
                {
                    _lazyNpcSelectionBar.Value.RecalculateAllAppModTemplateIndicators();
                }
            })
            .DisposeWith(_disposables);
        this.WhenAnyValue(x => x.SelectedDefaultWigHandlingMode).Skip(1)
            .Subscribe(m => _model.DefaultWigHandlingMode = m).DisposeWith(_disposables);
        // Two GLOBAL-default wig-mode selections need confirming, and they share one
        // Buffer(2,1) + revert path so landing on a warned mode can never stack two
        // dialogs (declining Convert To Headparts can revert straight into Forward To
        // Outfit). Buffer(2,1) yields (previous, current) pairs starting with the first
        // user change (the model-loaded value is the first buffered emission, never a
        // trigger), and a decline reverts to the previous selection rather than a
        // hardcoded default.
        //   - Convert To Headparts is experimental (mirrors the override-handling-mode
        //     confirmation).
        //   - Forward To Outfit under SkyPatcher mode is the naked-NPC combination; see
        //     HandlingModeDisplay.SkyPatcherForwardToOutfitWarning. Checked against the
        //     global default only — per-mod overrides are caught at patch time by the
        //     pre-run check in RunViewModel.
        this.WhenAnyValue(x => x.SelectedDefaultWigHandlingMode)
            .Buffer(2, 1)
            .SubscribeSerialAsync(async pair =>
            {
                WigHandlingMode previous = pair[0];
                WigHandlingMode current = pair[1];
                if (current == previous || SuppressPopupWarnings)
                {
                    return;
                }

                string warning;
                string title;
                if (current == WigHandlingMode.ConvertToHeadParts)
                {
                    warning = HandlingModeDisplay.ConvertToHeadPartsWarning;
                    title = HandlingModeDisplay.ConvertToHeadPartsWarningTitle;
                }
                else if (current == WigHandlingMode.ForwardToOutfit && _model.SkyPatcherDirectivesAvailable)
                {
                    warning = HandlingModeDisplay.SkyPatcherForwardToOutfitWarning +
                              "\n\nUse Forward To Outfit anyway?";
                    title = HandlingModeDisplay.SkyPatcherForwardToOutfitWarningTitle;
                }
                else
                {
                    return;
                }

                if (!await _dialogs.ConfirmAsync(warning, title, DialogIcon.Warning))
                {
                    // Revert on the UI thread after a short delay so the ComboBox
                    // finishes processing the selection first (same pattern as the
                    // override-handling-mode revert).
                    Observable.Timer(TimeSpan.FromMilliseconds(1), RxApp.MainThreadScheduler)
                        .Subscribe(_ => { SelectedDefaultWigHandlingMode = previous; });
                }
            })
            .DisposeWith(_disposables);
        this.WhenAnyValue(x => x.SelectedDefaultAntlerHandlingMode).Skip(1)
            .Subscribe(m => _model.DefaultAntlerHandlingMode = m).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.SelectedDefaultWigHairTintMode).Skip(1)
            .Subscribe(m => _model.DefaultWigHairTintMode = m).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.EmulateRaceMenuHairSlotTint).Skip(1)
            .Subscribe(b => _model.InternalMugshot.EmulateRaceMenuHairSlotTint = b).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.SelectedAntlerBlockScope).Skip(1)
            .Subscribe(s => _model.ManualAntlerBlockScope = s).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.SelectedWigBlockScope).Skip(1)
            .Subscribe(s => _model.ManualWigBlockScope = s).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.PublishForwardedOutfitsToDistributors).Skip(1)
            .Subscribe(b => _model.PublishForwardedOutfitsToDistributors = b).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.AddMissingNpcsOnUpdate).Skip(1).Subscribe(b => _model.AddMissingNpcsOnUpdate = b)
            .DisposeWith(_disposables);
        this.WhenAnyValue(x => x.BatFilePreCommands).Skip(1).Subscribe(s => _model.BatFilePreCommands = s)
            .DisposeWith(_disposables);
        this.WhenAnyValue(x => x.BatFilePostCommands).Skip(1).Subscribe(s => _model.BatFilePostCommands = s)
            .DisposeWith(_disposables);
        // Subscribe to property changes to update the model
        this.WhenAnyValue(x => x.ShowNpcNameInList).Skip(1).Subscribe(b => _model.ShowNpcNameInList = b)
            .DisposeWith(_disposables);
        this.WhenAnyValue(x => x.ShowNpcEditorIdInList).Skip(1).Subscribe(b => _model.ShowNpcEditorIdInList = b)
            .DisposeWith(_disposables);
        this.WhenAnyValue(x => x.ShowNpcFormKeyInList).Skip(1).Subscribe(b => _model.ShowNpcFormKeyInList = b)
            .DisposeWith(_disposables);
        this.WhenAnyValue(x => x.ShowNpcFormIdInList).Skip(1).Subscribe(b => _model.ShowNpcFormIdInList = b)
            .DisposeWith(_disposables);
        this.WhenAnyValue(x => x.NpcListSeparator).Skip(1).Subscribe(s => _model.NpcListSeparator = s)
            .DisposeWith(_disposables);
        this.WhenAnyValue(x => x.ShowTemplateStatusInList).Skip(1).Subscribe(b =>
            {
                _model.ShowTemplateStatusInList = b;
                if (_lazyNpcSelectionBar.IsValueCreated)
                {
                    _lazyNpcSelectionBar.Value.ShowTemplateStatusInList = b;
                }
            })
            .DisposeWith(_disposables);
        this.WhenAnyValue(x => x.TemplateIconPosition).Skip(1).Subscribe(p =>
            {
                _model.TemplateIconPosition = p;
                if (_lazyNpcSelectionBar.IsValueCreated)
                {
                    _lazyNpcSelectionBar.Value.TemplateIconPosition = p;
                }
            })
            .DisposeWith(_disposables);
        this.WhenAnyValue(x => x.GroupTemplatedNpcsInList).Skip(1).Subscribe(b =>
            {
                _model.GroupTemplatedNpcsInList = b;
                if (_lazyNpcSelectionBar.IsValueCreated)
                {
                    _lazyNpcSelectionBar.Value.GroupTemplatedNpcsInList = b;
                }
            })
            .DisposeWith(_disposables);
        this.WhenAnyValue(x => x.GroupSameNameNpcsInList).Skip(1).Subscribe(b =>
            {
                _model.GroupSameNameNpcsInList = b;
                if (_lazyNpcSelectionBar.IsValueCreated)
                {
                    _lazyNpcSelectionBar.Value.GroupSameNameNpcsInList = b;
                }
            })
            .DisposeWith(_disposables);
        this.WhenAnyValue(x => x.HideInheritingTemplatedNpcs).Skip(1).Subscribe(b =>
            {
                _model.HideInheritingTemplatedNpcs = b;
                if (_lazyNpcSelectionBar.IsValueCreated)
                {
                    _lazyNpcSelectionBar.Value.HideInheritingTemplatedNpcs = b;
                }
            })
            .DisposeWith(_disposables);

        // Combine all display setting changes into a single observable to trigger updates
        IObservable<Unit> npcDisplaySettingsChanged = Observable.Merge(
            this.WhenAnyValue(x => x.ShowNpcNameInList).Select(_ => Unit.Default),
            this.WhenAnyValue(x => x.ShowNpcEditorIdInList).Select(_ => Unit.Default),
            this.WhenAnyValue(x => x.ShowNpcFormKeyInList).Select(_ => Unit.Default),
            this.WhenAnyValue(x => x.ShowNpcFormIdInList).Select(_ => Unit.Default),
            this.WhenAnyValue(x => x.NpcListSeparator).Select(_ => Unit.Default)
        );

        npcDisplaySettingsChanged
            .Skip(5) // Skip the initial values set during construction
            .Throttle(TimeSpan.FromMilliseconds(200), RxApp.MainThreadScheduler)
            .Subscribe(_ =>
            {
                // If the NPC view has been created, tell it to refresh its display names
                if (_lazyNpcSelectionBar.IsValueCreated)
                {
                    _lazyNpcSelectionBar.Value.RefreshAllNpcDisplayNames();
                }
            })
            .DisposeWith(_disposables);

        // Also, update the language change subscription to use the new refresh mechanism
        this.WhenAnyValue(x => x.SelectedLocalizationLanguage)
            .Skip(1) // Skip initial value
            .Subscribe(lang =>
            {
                _model.LocalizationLanguage = lang;
                if (_lazyNpcSelectionBar.IsValueCreated)
                {
                    // This now calls the central refresh method
                    _lazyNpcSelectionBar.Value.RefreshAllNpcDisplayNames();
                }
            })
            .DisposeWith(_disposables);

        this.WhenAnyValue(x => x.FixGarbledText)
            .Skip(1)
            .Subscribe(x =>
            {
                _model.FixGarbledText = x;
                if (_lazyNpcSelectionBar.IsValueCreated)
                {
                    _lazyNpcSelectionBar.Value.RefreshAllNpcDisplayNames();
                }
            })
            .DisposeWith(_disposables);

        this.WhenAnyValue(x => x.SuppressPopupWarnings)
            .Skip(1)
            .Subscribe(b => _model.SuppressPopupWarnings = b)
            .DisposeWith(_disposables);

        this.WhenAnyValue(x => x.LogActivity)
            .Skip(1)
            .Subscribe(b => _model.LogActivity = b)
            .DisposeWith(_disposables);

        this.WhenAnyValue(x => x.LogStartup)
            .Skip(1)
            .Subscribe(b =>
            {
                _model.LogStartup = b;
                if (b && string.IsNullOrEmpty(ModsFolder))
                {
                    StartupLogger.InitializeFromSettings(true);
                }
            })
            .DisposeWith(_disposables);

        this.WhenAnyValue(x => x.LogRecordProvenance)
            .Skip(1)
            .Subscribe(b =>
            {
                _model.LogRecordProvenance = b;
                // Applied live — RecordProvenanceDiag reads IsEnabled at patch time, so the next
                // run picks this up with no restart (the dev file trigger still force-enables it).
                RecordProvenanceDiag.SetEnabled(b);
            })
            .DisposeWith(_disposables);

        this.WhenAnyValue(x => x.LogAssetProvenance)
            .Skip(1)
            .Subscribe(b =>
            {
                _model.LogAssetProvenance = b;
                // Applied live — AssetProvenanceDiag reads IsEnabled at patch time, so the next
                // run picks this up with no restart (the dev file trigger still force-enables it).
                AssetProvenanceDiag.SetEnabled(b);
            })
            .DisposeWith(_disposables);

        this.WhenAnyValue(x => x.IsLocalizationEnabled)
            .Skip(1) // Skip initial value set from model
            .Subscribe(enabled =>
            {
                if (!enabled)
                {
                    // If localization is disabled, clear the selected language
                    SelectedLocalizationLanguage = null;
                }
                else if (SelectedLocalizationLanguage == null)
                {
                    // If it's enabled and no language is selected, default to English
                    SelectedLocalizationLanguage = Language.English;
                }
            })
            .DisposeWith(_disposables);

        this.WhenAnyValue(x => x.SelectedThemeName)
            .Skip(1) // Skip initial value set from model
            .Where(name => !string.IsNullOrEmpty(name))
            .Subscribe(themeName =>
            {
                _themeService.ApplyTheme(themeName);
            })
            .DisposeWith(_disposables);

        this.WhenAnyValue(x => x.SelectedTabStyle)
            .Skip(1)
            .Subscribe(style => _model.TabStyle = style)
            .DisposeWith(_disposables);

        this.WhenAnyValue(x => x.SelectedNpcSelectionIndicator)
            .Skip(1)
            .Subscribe(indicator =>
            {
                _model.NpcSelectionIndicator = indicator;
                if (_lazyNpcSelectionBar.IsValueCreated)
                {
                    _lazyNpcSelectionBar.Value.NpcSelectionIndicator = indicator;
                }
            })
            .DisposeWith(_disposables);

        this.WhenAnyValue(x => x.AutoAdvanceAfterSelection)
            .Skip(1)
            .Subscribe(b => _model.AutoAdvanceAfterSelection = b)
            .DisposeWith(_disposables);

        this.WhenAnyValue(x => x.SelectedRecordOverrideHandlingMode)
            .Skip(1) // Skip the initial value loaded from the model
            .SubscribeSerialAsync(async mode =>
            {
                // Only show the warning if the user selects a mode other than the default 'Ignore'
                if (mode != RecordOverrideHandlingMode.Ignore && !SuppressPopupWarnings)
                {
                    string message =
                        "WARNING: Setting the override handling mode to anything other than 'Ignore' is generally not recommended.\n\n" +
                        "It can significantly increase patching time and is only necessary in very specific, rare scenarios.\n\n" +
                        "You're almost certainly better off changing this setting only for specific mods in the Mods Menu.\n\n" +
                        "Are you sure you want to change this setting?";

                    if (!await _dialogs.ConfirmAsync(message, "Confirm Override Handling Mode", DialogIcon.Warning))
                    {
                        // If the user clicks "No", use Observable.Timer to schedule the reversion.
                        // This runs on the UI thread after a 1ms delay, breaking the call-stack and ensuring the ComboBox updates.
                        Observable.Timer(TimeSpan.FromMilliseconds(1), RxApp.MainThreadScheduler)
                            .Subscribe(_ =>
                            {
                                SelectedRecordOverrideHandlingMode = RecordOverrideHandlingMode.Ignore;
                            });
                    }
                }

                // Persist the final value to the model. This will be the original value if the
                // user confirmed, or it will be re-triggered with 'Ignore' if they cancelled.
                _model.DefaultRecordOverrideHandlingMode = mode;
                UpdateDefaultOverrideControls();
            })
            .DisposeWith(_disposables);

        this.WhenAnyValue(x => x.DefaultMaxNestedIntervalDepth)
            .Skip(1)
            .Subscribe(value => _model.DefaultMaxNestedIntervalDepth = value)
            .DisposeWith(_disposables);

        this.WhenAnyValue(x => x.DefaultOverrideTraversalRoots)
            .Skip(1)
            .Subscribe(value => _model.DefaultOverrideTraversalRoots =
                value == null ? null : new HashSet<NpcRootField>(value))
            .DisposeWith(_disposables);

        this.WhenAnyValue(x => x.DefaultOverrideTraversalRoots)
            .Select(v => $"Override Roots ({(v ?? NpcRootFieldCatalog.Defaults).Count}" +
                         $"/{NpcRootFieldCatalog.All.Count})")
            .ToPropertyEx(this, x => x.DefaultOverrideTraversalRootsSummary)
            .DisposeWith(_disposables);

        this.WhenAnyValue(x => x.DefaultIncludeAllOverrides)
            .Skip(1)
            .SubscribeSerialAsync(async value =>
            {
                if (value && !SuppressPopupWarnings)
                {
                    string message =
                        "WARNING: The 'Include All' option will grab ALL override records from the selected plugins, " +
                        "not just those linked to the NPCs being processed.\n\n" +
                        "This method might include overrides that aren't relevant to the NPCs being selected.\n\n" +
                        "This option should only be used if:\n" +
                        "• You are selecting ALL NPCs in this mod, OR\n" +
                        "• As a fallback if you can't set the right Max Nested Search Layers without your computer running out of memory and crashing.\n\n" +
                        "Are you sure you want to enable this option?";

                    if (!await _dialogs.ConfirmAsync(message, "Confirm Include All Overrides"))
                    {
                        Observable.Timer(TimeSpan.FromMilliseconds(1), RxApp.MainThreadScheduler)
                            .Subscribe(_ => { DefaultIncludeAllOverrides = false; });
                    }
                }
                _model.DefaultIncludeAllOverrides = DefaultIncludeAllOverrides;
                UpdateDefaultOverrideControls();
            })
            .DisposeWith(_disposables);

        // Buffer(2, 1) yields (previous, current) for every change after the load-time assignment,
        // so a declined confirmation can restore whatever was selected before.
        this.WhenAnyValue(x => x.SelectedOutputBackend)
            .Buffer(2, 1)
            .SubscribeSerialAsync(async pair =>
            {
                OutputBackend previous = pair[0];
                OutputBackend current = pair[1];
                if (current == previous)
                {
                    return;
                }

                if (current == OutputBackend.SkyPatcher)
                {
                    var message = new StringBuilder(
                        "SkyPatcher is a powerful tool for overwriting conflicts. Be aware that it might conflict with other runtime editing tools such as RSV and SynthEBD.");

                    // Turning SkyPatcher ON while wigs already forward to outfits lands on
                    // the naked-NPC combination from the other direction, so fold the same
                    // warning into this one dialog rather than firing a second.
                    if (SelectedDefaultWigHandlingMode == WigHandlingMode.ForwardToOutfit)
                    {
                        message.Append("\n\n").Append(HandlingModeDisplay.SkyPatcherForwardToOutfitWarning);
                    }

                    message.Append("\n\nAre you sure you want to use SkyPatcher Mode?");

                    if (!SuppressPopupWarnings &&
                        !await _dialogs.ConfirmAsync(message.ToString(), "Confirm SkyPatcher Mode"))
                    {
                        // Declined: restore the previous backend. The assignment re-enters this
                        // subscription with (SkyPatcher, previous), which persists it below.
                        SelectedOutputBackend = previous;
                        return;
                    }
                }

                _model.OutputBackend = current;
            })
            .DisposeWith(_disposables);

        this.WhenAnyValue(x => x.SelectedRecastMode)
            .Skip(1)
            .Subscribe(m => _model.RecastMode = m)
            .DisposeWith(_disposables);

        this.WhenAnyValue(x => x.RecastPatchPriority)
            .Skip(1)
            .Subscribe(p => _model.RecastPatchPriority = p)
            .DisposeWith(_disposables);

        this.WhenAnyValue(x => x.SelectedOutputBackend)
            .Select(b => b == OutputBackend.Recast)
            .ToPropertyEx(this, x => x.IsRecastOptionsVisible)
            .DisposeWith(_disposables);

        this.WhenAnyValue(x => x.AutoEslIfy)
            .Skip(1)
            .Subscribe(b => _model.AutoEslIfy = b)
            .DisposeWith(_disposables);

        this.WhenAnyValue(x => x.AutoSplitOutput)
            .Skip(1)
            .Subscribe(b => _model.AutoSplitOutput = b)
            .DisposeWith(_disposables);

        this.WhenAnyValue(x => x.SplitOutput).Skip(1).Subscribe(b => _model.SplitOutput = b)
            .DisposeWith(_disposables);
        this.WhenAnyValue(x => x.SplitOutputByGender).Skip(1).Subscribe(b => _model.SplitOutputByGender = b)
            .DisposeWith(_disposables);
        this.WhenAnyValue(x => x.SplitOutputByRace).Skip(1).Subscribe(b => _model.SplitOutputByRace = b)
            .DisposeWith(_disposables);
        this.WhenAnyValue(x => x.SplitOutputMaxNpcs).Skip(1).Subscribe(i => _model.SplitOutputMaxNpcs = i)
            .DisposeWith(_disposables);


        // Consolidate all environment update logic into a single, throttled subscription.
        IObservable<Unit> gameEnvironmentChanged = Observable.Merge(
            this.WhenAnyValue(x => x.SkyrimRelease).Select(_ => Unit.Default),
            this.WhenAnyValue(x => x.SkyrimGamePath).Select(_ => Unit.Default),
            this.WhenAnyValue(x => x.AmethystPluginsPath).Select(_ => Unit.Default),
            this.WhenAnyValue(x => x.SkyrimIniPath).Select(_ => Unit.Default),
            this.WhenAnyValue(x => x.TargetPluginName).Select(_ => Unit.Default));

        gameEnvironmentChanged
            .Skip(5) // Skip the 5 initial values set in the constructor
            .Throttle(TimeSpan.FromMilliseconds(250),
                RxApp.MainThreadScheduler) // Throttle to prevent rapid-fire updates
            .Subscribe(_ => ApplyEnvironmentTargetNow())
            .DisposeWith(_disposables);

        // OAPHs for environment state
        _environmentStateProvider.WhenAnyValue(x => x.Status)
            .ToPropertyEx(this, x => x.EnvironmentStatus)
            .DisposeWith(_disposables);

        _environmentStateProvider.WhenAnyValue(x => x.EnvironmentBuilderError)
            .Select(err => string.IsNullOrWhiteSpace(err) ? string.Empty : $"Environment Error: {err}")
            .ToPropertyEx(this, x => x.EnvironmentErrorText)
            .DisposeWith(_disposables);

        // Populate AvailablePluginsForExclusion
        this.WhenAnyValue(x => x.EnvironmentStatus)
            .Select(_ =>
                _environmentStateProvider.Status == EnvironmentStateProvider.EnvironmentStatus.Valid &&
                _environmentStateProvider.LoadOrder != null
                    ? _environmentStateProvider.LoadOrder.Keys
                        .OrderBy(k => k.ToString(), StringComparer.OrdinalIgnoreCase).ToList()
                    : Enumerable.Empty<ModKey>())
            .ObserveOn(RxApp.MainThreadScheduler)
            .ToPropertyEx(this, x => x.AvailablePluginsForExclusion)
            .DisposeWith(_disposables);


        Observable.Merge(
                this.WhenAnyValue(x => x.NonAppearanceModFilterText).Select(_ => Unit.Default),
                this.WhenAnyValue(x => x.CachedNonAppearanceMods.Count)
                    .Select(_ => Unit.Default) // Use Count property
            )
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(_ => { ApplyNonAppearanceFilter(); })
            .DisposeWith(_disposables);

        // Initial value for the banner-visibility flag.
        UpdateHasMissingMasterMods();

        this.WhenAnyValue(x => x.IgnoredModFilterText)
            .Select(_ => Unit.Default)
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(_ => { ApplyIgnoredModFilter(); })
            .DisposeWith(_disposables);

        this.WhenAnyValue(x => x.AvailablePluginsForExclusion)
            .SelectMany(list => list is null ? Observable.Empty<IEnumerable<ModKey>>() : Observable.Return(list))
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(availablePlugins =>
            {
                List<ModKey> currentUISelctions = ExclusionSelectorViewModel.SaveToModel(); // Save current UI state
                ExclusionSelectorViewModel.LoadFromModel(availablePlugins, currentUISelctions,
                    _environmentStateProvider?.LoadOrder?.ListedOrder?.Select(x => x.ModKey).ToList() ??
                    new List<ModKey>()); // Reload with new available, preserving selections

                // ADDED: Do the same for the new selector
                List<ModKey> currentLoadOrderExclusionSelections =
                    ImportFromLoadOrderExclusionSelectorViewModel.SaveToModel();
                ImportFromLoadOrderExclusionSelectorViewModel.LoadFromModel(availablePlugins,
                    currentLoadOrderExclusionSelections,
                    _environmentStateProvider?.LoadOrder?.ListedOrder?.Select(x => x.ModKey).ToList() ??
                    new List<ModKey>());
            }).DisposeWith(_disposables);

        this.WhenAnyValue(x => x.NormalizeImageDimensions)
            .Skip(1) // Skip the initial value set from the model
            .Subscribe(b => _model.NormalizeImageDimensions = b)
            .DisposeWith(_disposables);

        this.WhenAnyValue(x => x.MaxMugshotsToFit)
            .Skip(1)
            .Subscribe(val => _model.MaxMugshotsToFit = val)
            .DisposeWith(_disposables);

        _saveRequestSubject
            .Throttle(_saveThrottleTime, RxApp.TaskpoolScheduler)
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(_ => SaveSettings())
            .DisposeWith(_disposables);

        this.WhenActivated(d =>
        {
            // Rebuild the "NPCs to log" rows from the model now that the NPC menu
            // (source of display strings) is populated.
            LoadLoggedNpcsFromModel();

            // Initial load of exclusions (if EnvironmentStatus might already be true from construction)
            if (EnvironmentStatus == EnvironmentStateProvider.EnvironmentStatus.Valid &&
                AvailablePluginsForExclusion != null && AvailablePluginsForExclusion.Any())
            {
                ExclusionSelectorViewModel.LoadFromModel(AvailablePluginsForExclusion,
                    _model.EasyNpcDefaultPluginExclusions,
                    _environmentStateProvider.LoadOrder?.ListedOrder?.Select(x => x.ModKey).ToList() ??
                    new List<ModKey>());
                ImportFromLoadOrderExclusionSelectorViewModel.LoadFromModel(AvailablePluginsForExclusion,
                    _model.ImportFromLoadOrderExclusions,
                    _environmentStateProvider.LoadOrder?.ListedOrder?.Select(x => x.ModKey).ToList() ??
                    new List<ModKey>());
            }

            // Subscribe to NPC Selection changes for saving LastSelectedNpc
            _lazyNpcSelectionBar.Value
                .WhenAnyValue(x => x.SelectedNpc)
                .Skip(1) // Skip initial
                .Subscribe(npc =>
                {
                    _model.LastSelectedNpcFormKey = npc?.NpcFormKey ?? FormKey.Null;
                    RequestThrottledSave();
                })
                .DisposeWith(d);

            _disposables.Add(d);
        });

        this.WhenAnyValue(x => x.MugshotBackgroundColor).Skip(1)
            .Subscribe(brush => _model.MugshotBackgroundColor = brush.Color.ToRgba())
            .DisposeWith(_disposables);
        this.WhenAnyValue(x => x.DefaultLightingJsonString).Skip(1)
            .Subscribe(json => _model.DefaultLightingJsonString = json).DisposeWith(_disposables);

        // --- NEW: JSON validation logic ---
        this.WhenAnyValue(x => x.DefaultLightingJsonString)
            .Select(IsValidJson)
            .ToPropertyEx(this, x => x.IsLightingJsonValid)
            .DisposeWith(_disposables);
    }

    // New method for heavy initialization, called from App.xaml.cs
    public async Task InitializeAsync(SplashScreenViewModel? splashReporter)
    {
        int totalSteps = 3; // Define the total number of steps

        if (_environmentStateProvider.Status != EnvironmentStateProvider.EnvironmentStatus.Valid)
        {
            Thread.Sleep(1000);
        }

        if (_environmentStateProvider.Status != EnvironmentStateProvider.EnvironmentStatus.Valid)
        {
            return;
        }

        try
        {
            // --- STEP 1 ---
            StartupLogger.LogPhase("Settings Init - Step 1: Populate Mod List");
            splashReporter?.UpdateStep($"Step 1 of {totalSteps}: Populating mod list...");

            using (ContextualPerformanceTracer.Trace("SettingsViewModel.PopulateModSettings"))
            {
                // **NEW ORDER: Populate mods first**
                splashReporter?.UpdateProgress(70, "Populating mod list...");
                await _lazyModListVM.Value
                    .PopulateModSettingsAsync(splashReporter); // Base 70%, span 10% (e.g. 70-80)
            }
            StartupLogger.Log("Mod population complete");

            // Sync the freshly-populated VM mod list into Settings.ModSettings NOW,
            // before Step 2 restores the last-viewed NPC and builds its mugshot
            // tiles. Each tile probes the autogen cache on construction
            // (NpcsMenuMugshotViewModel.LoadInitialImageAsync →
            // BatchMugshotGenerator.TryGetExistingFreshAutoGenPath), and that
            // probe's freshness check derives an outfit/wig identity by resolving
            // the source mod from the PERSISTED _settings.ModSettings
            // (MakeOutfitIdentityProvider). Until this sync runs, that list is
            // empty on launch, so the provider resolves no mod and computes the
            // winning-override outfit identity instead of the donor's — a spurious
            // mismatch against the PNG's stamped identity that fails the freshness
            // probe. The tile still displays the cached PNG (stale-display
            // fallback), but every cached tile would kick a needless background
            // re-render on every launch. The post-InitializeAsync sync in
            // App.xaml.cs stays as the authoritative pre-BSA-warm sync (this is
            // idempotent).
            try
            {
                _lazyModListVM.Value.SaveModSettingsToModel();
                StartupLogger.Log("ModsViewModel → Settings.ModSettings pre-sync (before NPC bar) complete");
            }
            catch (Exception ex)
            {
                StartupLogger.Log("ModsViewModel → Settings.ModSettings pre-sync failed: " + ex.Message, "WARN");
            }

            // --- STEP 2 ---
            StartupLogger.LogPhase("Settings Init - Step 2: NPC Selection Bar");
            splashReporter?.UpdateStep($"Step 2 of {totalSteps}: Initializing NPC selection bar...");

            using (ContextualPerformanceTracer.Trace("SettingsViewModel.InitializeNpcSelectionBar"))
            {
                splashReporter?.UpdateProgress(80, "Initializing NPC selection bar...");
                await _lazyNpcSelectionBar.Value.InitializeAsync(splashReporter);
            }
            StartupLogger.Log("NPC selection bar initialized");

            // --- STEP 3 ---
            splashReporter?.UpdateStep($"Step 3 of {totalSteps}: Applying default settings...");

            if (!_model.HasBeenLaunched && _environmentStateProvider.LoadOrder != null)
            {
                var defaultExclusions = new HashSet<ModKey>();
                var loadOrderSet = new HashSet<ModKey>(_environmentStateProvider.LoadOrder.Keys);

                // 1. Add official master files (DLC, etc.) from the current game release if they are in the load order
                defaultExclusions.UnionWith(_environmentStateProvider.BaseGamePlugins);

                // 2. Add Creation Club plugins by name
                defaultExclusions.UnionWith(_environmentStateProvider.CreationClubPlugins);

                // 3. Add the Unofficial Patch if it exists in the load order
                var ussepKey = ModKey.FromFileName("unofficial skyrim special edition patch.esp");
                if (loadOrderSet.Contains(ussepKey))
                {
                    defaultExclusions.Add(ussepKey);
                }

                _model.ImportFromLoadOrderExclusions = defaultExclusions;
                _model.HasBeenLaunched = true; // Mark defaults as set
            }
            // END: Added Logic

            this.RaisePropertyChanged(nameof(EnvironmentStatus));
            this.RaisePropertyChanged(nameof(EnvironmentErrorText));
            this.RaisePropertyChanged(nameof(AvailablePluginsForExclusion));

            if (EnvironmentStatus == EnvironmentStateProvider.EnvironmentStatus.Valid &&
                AvailablePluginsForExclusion != null)
            {
                List<ModKey> listedOrder = _environmentStateProvider.LoadOrder?.ListedOrder.Select(x => x.ModKey).ToList() ??
                                           new List<ModKey>();
                ExclusionSelectorViewModel.LoadFromModel(AvailablePluginsForExclusion,
                    _model.EasyNpcDefaultPluginExclusions, listedOrder);
                ImportFromLoadOrderExclusionSelectorViewModel.LoadFromModel(AvailablePluginsForExclusion,
                    _model.ImportFromLoadOrderExclusions, listedOrder);
            }

            RefreshNonAppearanceMods();

            // Add the report generation at the very end
            ContextualPerformanceTracer.GenerateDetailedReport("Initial Validation and Load");
        }
        catch (Exception e)
        {
            string message = "An error occured during initialization: " + Environment.NewLine + Environment.NewLine +
                             ExceptionLogger.GetExceptionStack(e);
            if (splashReporter != null)
            {
                splashReporter.ReportWarning(new GenericWarning(message));
            }
            else
            {
                await _dialogs.ShowErrorAsync(message, "Initialization Error");
            }
        }
    }

    // The (release, game path, plugin name) the environment was last resolved for. The throttled
    // subscription and the setup wizard both resolve through ApplyEnvironmentTargetNow; when the
    // wizard has already resolved a target, the throttled echo of the same property changes
    // 250 ms later finds it unchanged and does not rebuild a second time mid-scan.
    private (SkyrimRelease, string, string, string?, string?)? _appliedEnvironmentTarget;

    private void ApplyEnvironmentTargetNow()
    {
        (SkyrimRelease SkyrimRelease, string SkyrimGamePath, string TargetPluginName, string? LoadOrderFile, string? SkyrimIni) target =
            (SkyrimRelease, SkyrimGamePath, TargetPluginName, LoadOrderFileOverrideOrNull(), SkyrimIniOverrideOrNull());
        if (_appliedEnvironmentTarget == target)
        {
            return;
        }

        _appliedEnvironmentTarget = target;

        // 1. Update the model to persist the new settings
        _model.SkyrimRelease = SkyrimRelease;
        _model.SkyrimGamePath = SkyrimGamePath;
        _model.OutputPluginName = TargetPluginName;

        // 2. Set the target and update the environment
        _environmentStateProvider.LoadOrderFileOverride = LoadOrderFileOverrideOrNull();
        _environmentStateProvider.SkyrimIniOverride = SkyrimIniOverrideOrNull();
        _environmentStateProvider.SetEnvironmentTarget(SkyrimRelease, SkyrimGamePath, TargetPluginName, ResolveOutputModFolderForEnv());
        _environmentStateProvider.UpdateEnvironment();
    }

    private string? LoadOrderFileOverrideOrNull() =>
        EnvironmentStateProvider.ResolveLoadOrderFile(AmethystPluginsPath, null);

    private string? SkyrimIniOverrideOrNull() =>
        EnvironmentStateProvider.ResolveSkyrimIni(SkyrimIniPath, null);

    // Resolves the absolute folder the patcher writes output plugins into, from the persisted model.
    // Passed to the environment provider so it can exclude this app's own output plugins from the
    // resolved load order before Mutagen maps them (preventing a self-inflicted file lock on re-runs).
    private string? ResolveOutputModFolderForEnv()
    {
        string? outDir = _model.OutputDirectory;
        if (string.IsNullOrWhiteSpace(outDir))
        {
            return null;
        }

        return Path.IsPathRooted(outDir)
            ? outDir
            : Path.Combine(_model.ModsFolder, outDir);
    }

    internal static string? PreserveUnreadableSettingsFile(string settingsPath)
        => SettingsLoader.PreserveUnreadableSettingsFile(settingsPath);

    /// <summary>
    /// True when this launch found no Settings.json. Gates the welcome dialog that offers the setup
    /// wizard: keyed to the file's absence rather than a persisted flag, so settings files from
    /// before the wizard existed never trigger it and need no migration. Not persisted.
    /// </summary>
    public static bool IsFreshInstall { get; private set; }

    public static Settings LoadSettings()
    {
        Settings settings = SettingsLoader.Load(AppData.Combine("Settings.json"), out bool isFreshInstall);
        IsFreshInstall = isFreshInstall;
        return settings;
    }

    public void RequestThrottledSave()
    {
        _saveRequestSubject.OnNext(Unit.Default);
    }

    void IReorderTarget.DragOver(DropRequest request)
    {
        bool sameList = request.Data is MugshotSourcePriorityItemViewModel && ReferenceEquals(request.TargetCollection, MugshotSourcePriority);
        request.Effect = sameList ? DropEffect.Move : DropEffect.None;
        request.Adorner = sameList ? DropAdorner.Insert : DropAdorner.None;
    }

    Task IReorderTarget.Drop(DropRequest request)
    {
        request.MoveWithinTargetCollection();
        return Task.CompletedTask;
    }

    /// <summary>Bridges the live drag from the preview UC into the bound
    /// Yaw/Pitch textboxes. Setting the [Reactive] properties fires INPC
    /// (so the TextBoxes refresh in real time) and the WhenAnyValue
    /// subscriptions write through to <see cref="Settings.InternalMugshot"/>,
    /// so we don't have to update the model separately.</summary>
    private void OnAutoFramingYawPitchDragged(float yaw, float pitch)
    {
        InternalYaw = yaw;
        InternalPitch = pitch;
    }

    /// <summary>Re-pulls the Internal-renderer flat properties from the model.
    /// Called after the preview UC's Reset button replaces InternalMugshot
    /// with a fresh defaults instance — without this, the bound TextBoxes
    /// would still display the old values until the next app restart.</summary>
    private void RefreshInternalFromModel()
    {
        InternalMugshotSettings c = _model.InternalMugshot;
        InternalCameraMode = c.CameraMode;
        InternalHeadTopFraction = c.HeadTopFraction;
        InternalHeadBottomFraction = c.HeadBottomFraction;
        InternalYaw = c.Yaw;
        InternalPitch = c.Pitch;
        InternalHairAbovePadding = c.HairAbovePadding;
        InternalIncludeAccessories = c.IncludeAccessories;
        InternalIncludeDefaultOutfit = c.IncludeDefaultOutfit;
        InternalIncludeHeadgear = c.IncludeHeadgear;
        InternalBackgroundColor = new SolidColorBrush(Color.FromRgb(c.BackgroundR, c.BackgroundG, c.BackgroundB));
        InternalOutputWidth = c.OutputWidth;
        InternalOutputHeight = c.OutputHeight;
        InternalVanillaLooseOverridesBsa = c.VanillaLooseOverridesBsa;
        InternalVanillaLooseOverridesModLoose = c.VanillaLooseOverridesModLoose;
        InternalLogRenderLogic = c.LogRenderLogic;
        // Render-pipeline params re-pushed into VM_CharacterViewer by
        // InternalMugshotPreviewViewModel.SyncSettingsToViewer (called on Reset).
        InternalMugshotPreviewVM?.SyncSettingsToViewer();
    }

    /// <summary>Re-derive each priority item's IsEnabled + DisabledReason from
    /// the current toggle/folder state. Drives the greyed-out styling in the
    /// settings ListBox only — the runtime resolution loop performs its own
    /// per-source eligibility check (file-exists / feature-flag) inside each
    /// TryXxxAsync branch.</summary>
    private void RefreshMugshotSourceEnabledStates()
    {
        foreach (MugshotSourcePriorityItemViewModel item in MugshotSourcePriority)
        {
            switch (item.Source)
            {
                case MugshotSourceType.DownloadedMugshots:
                    if (string.IsNullOrWhiteSpace(MugshotsFolder))
                    {
                        item.IsEnabled = false;
                        item.DisabledReason = "Set a Mugshots Folder above.";
                    }
                    else if (!AppFiles.DirectoryExists(MugshotsFolder))
                    {
                        item.IsEnabled = false;
                        item.DisabledReason = "Mugshots Folder does not exist on disk.";
                    }
                    else
                    {
                        item.IsEnabled = true;
                        item.DisabledReason = null;
                    }
                    break;
                case MugshotSourceType.FaceFinder:
                    item.IsEnabled = UseFaceFinderFallback;
                    item.DisabledReason = UseFaceFinderFallback
                        ? null
                        : "Enable 'Use FaceFinder API for missing mugshots' below.";
                    break;
                case MugshotSourceType.AutoGeneration:
                    item.IsEnabled = UseAutoGeneration;
                    item.DisabledReason = UseAutoGeneration
                        ? null
                        : "Enable 'Auto-Generate missing mugshots' below.";
                    break;
                case MugshotSourceType.LiveTile:
                    item.IsEnabled = EnableLiveTilesOnSelection;
                    item.DisabledReason = EnableLiveTilesOnSelection
                        ? null
                        : "Enable 'Enable Live Tiles on Selection' below.";
                    break;
            }
        }
    }

    /// <summary>
    /// Set once a settings restore has written Settings.json and the app is closing: any later save
    /// (the exit save, a pending throttled autosave) would overwrite the restored file with the
    /// in-memory settings the user just chose to replace.
    /// </summary>
    internal static bool SuppressSettingsSaves { get; private set; }

    private static string SettingsFilePath => AppData.Combine("Settings.json");

    private static readonly IReadOnlyList<FileTypeFilter> JsonFilters =
        new[] { new FileTypeFilter("JSON files", new[] { "*.json" }), FileTypeFilter.AllFiles };

    private async Task BackUpSettingsAsync()
    {
        string? target = await _filePicker.SaveFileAsync("Back Up NPC2 Settings", JsonFilters,
            suggestedFileName: $"NPC2 Settings Backup {DateTime.Now:yyyy-MM-dd HHmm}.json", defaultExtension: "json");
        if (target == null)
        {
            return;
        }

        // Save first so the backup holds the current state (groups, selections, mod settings),
        // not whatever the last throttled autosave wrote.
        SaveSettings();
        try
        {
            AppFiles.Copy(SettingsFilePath, target, overwrite: true);
            await _dialogs.ShowMessageAsync($"Settings backed up to:\n{target}", "Settings Backed Up");
        }
        catch (Exception ex)
        {
            await _dialogs.ShowErrorAsync($"Could not back up settings:\n{ex.Message}", "Backup Failed");
        }
    }

    private async Task RestoreSettingsAsync()
    {
        string? source = await _filePicker.OpenFileAsync("Restore NPC2 Settings", JsonFilters);
        if (source == null)
        {
            return;
        }

        Settings? restored = JSONhandler.LoadJSONFile<Settings>(source, out bool ok, out string error);
        if (!ok || restored == null)
        {
            await _dialogs.ShowErrorAsync(
                $"{source} is not a readable NPC2 settings file:\n{error}", "Restore Failed");
            return;
        }

        if (!await _dialogs.ConfirmAsync(
                "Restoring replaces ALL current settings, NPC selections and groups with the ones in\n" +
                $"{source}\n\nNPC2 will close afterwards; start it again to load them. " +
                "Your current settings are kept as Settings.json.bak. Continue?",
                "Restore Settings"))
        {
            return;
        }

        try
        {
            SaveSettings(); // current state → becomes the .bak below
            JSONhandler.WriteAllTextAtomic(SettingsFilePath, AppFiles.ReadAllText(source),
                SettingsFilePath + ".bak");
        }
        catch (Exception ex)
        {
            await _dialogs.ShowErrorAsync($"Could not restore settings:\n{ex.Message}", "Restore Failed");
            return;
        }

        SuppressSettingsSaves = true;
        _appLifetime.Shutdown();
    }

    public void SaveSettings()
    {
        if (SuppressSettingsSaves)
        {
            return;
        }

        BsaContentsDiag.Log($"SaveSettings ENTER — env.Status={_environmentStateProvider.Status} _model.ModSettings.Count={_model.ModSettings.Count}");
        if (_environmentStateProvider.Status != EnvironmentStateProvider.EnvironmentStatus.Valid)
        {
            BsaContentsDiag.Log($"SaveSettings EARLY RETURN — env not Valid");
            return;
        }

        _model.EasyNpcDefaultPluginExclusions = new HashSet<ModKey>(ExclusionSelectorViewModel.SaveToModel());
        _model.ImportFromLoadOrderExclusions =
            new HashSet<ModKey>(ImportFromLoadOrderExclusionSelectorViewModel.SaveToModel());
        _lazyModListVM.Value.SaveModSettingsToModel();

        string settingsPath = SettingsFilePath;
        _model.ProgramVersion = AppInfo.ProgramVersion;
        JSONhandler.SaveJSONFile<Settings>(_model, settingsPath, out bool success, out string exception, keepBackup: true);
        if (!success)
        {
            UserNotification.Current.ShowError($"Could not save settings to {settingsPath}:\n{exception}", "Save Settings Failed");
        }
    }

    // --- Folder Selection Methods ---
    private async Task SelectGameFolderAsync()
    {
        string? folder = await _filePicker.PickFolderAsync("Select Skyrim Game Folder",
            GetSafeInitialDirectory(SkyrimGamePath));
        if (folder != null)
        {
            SkyrimGamePath = folder;
        }
    }

    private async Task SelectModsFolderAsync()
    {
        string? folder = await _filePicker.PickFolderAsync("Select Mods Folder (an Amethyst profile's mods folder)",
            GetSafeInitialDirectory(ModsFolder));
        if (folder == null)
        {
            return;
        }

        await ApplyModsFolderAsync(folder);
    }

    /// <summary>
    /// Opens the setup wizard on the current settings and, on Finish, applies what it collected.
    /// Used by the Settings page button and the fresh-install welcome dialog.
    /// </summary>
    public async Task ShowSetupWizardAsync()
    {
        string modsFolder = ModsFolder ?? string.Empty;
        var initial = new SetupWizardDraft
        {
            SkyrimRelease = SkyrimRelease,
            SkyrimGamePath = SkyrimGamePath ?? string.Empty,
            AmethystPluginsPath = AmethystPluginsPath ?? string.Empty,
            SkyrimIniPath = SkyrimIniPath ?? string.Empty,
            ModsFolder = modsFolder,
            FilterByActiveMods = FilterByActiveMods,
            ModlistPath = ModlistPath ?? string.Empty,
            UseCuratedMugshots = IsFreshInstall || !string.IsNullOrWhiteSpace(MugshotsFolder),
            UseFaceFinder = UseFaceFinderFallback,
            UseAutoGeneration = UseAutoGeneration,
            UseLiveTiles = EnableLiveTilesOnSelection,
            MugshotsFolder = MugshotsFolder ?? string.Empty,
            // The model keeps these blank while they are the defaults; the wizard shows blank = default too.
            FaceFinderMugshotsFolder = _model.FaceFinderMugshotsFolder,
            AutogenMugshotsFolder = _model.AutogenMugshotsFolder,
            OutputDirectory = OutputDirectory ?? string.Empty,
            OutputPluginName = TargetPluginName ?? EnvironmentStateProvider.DefaultPluginName,
            PatchingMode = SelectedPatchingMode,
            OutputBackend = SelectedOutputBackend,
            RecastMode = SelectedRecastMode,
        };

        using var wizard = new SetupWizardViewModel(initial,
            string.IsNullOrWhiteSpace(ModsFolder) ? null : ModsFolder,
            _model.ModSettings.Count,
            async () => (await _faceFinderClient.GetAllModNamesAsync()).Count,
            _filePicker);
        await _windows.ShowDialogAsync(wizard);
        if (!wizard.Confirmed)
        {
            return;
        }

        await ApplySetupWizardAsync(wizard.ToDraft());
    }

    /// <summary>
    /// Applies a finished wizard in dependency order: plain settings, then the game environment
    /// (resolved once, here), then whichever single reload the changes need — a mods-folder scan
    /// covers a filter or mugshot change too, so at most one scan runs.
    /// </summary>
    private async Task ApplySetupWizardAsync(SetupWizardDraft d)
    {
        bool modsFolderChanged = string.IsNullOrWhiteSpace(ModsFolder) ||
                                 !SetupValidators.PathsEqual(ModsFolder, d.ModsFolder);
        bool filterChanged = FilterByActiveMods != d.FilterByActiveMods ||
                             !string.Equals(ModlistPath ?? string.Empty, d.ModlistPath, StringComparison.OrdinalIgnoreCase);
        bool mugshotsChanged = d.UseCuratedMugshots &&
                               !string.Equals(MugshotsFolder ?? string.Empty, d.MugshotsFolder, StringComparison.OrdinalIgnoreCase);
        StartupLogger.Log($"Applying setup wizard: modsFolderChanged={modsFolderChanged}, filterChanged={filterChanged}, mugshotsChanged={mugshotsChanged}");

        // The wizard already explained (and had the user acknowledge) what these popups would say.
        bool suppressPopups = SuppressPopupWarnings;
        SuppressPopupWarnings = true;
        try
        {
            OutputDirectory = d.OutputDirectory;
            SelectedPatchingMode = d.PatchingMode;
            SelectedOutputBackend = d.OutputBackend;
            SelectedRecastMode = d.RecastMode;

            UseFaceFinderFallback = d.UseFaceFinder;
            UseAutoGeneration = d.UseAutoGeneration;
            EnableLiveTilesOnSelection = d.UseLiveTiles;
            FaceFinderMugshotsFolder = string.IsNullOrWhiteSpace(d.FaceFinderMugshotsFolder)
                ? Settings.GetDefaultFaceFinderMugshotsFolder()
                : d.FaceFinderMugshotsFolder;
            AutogenMugshotsFolder = string.IsNullOrWhiteSpace(d.AutogenMugshotsFolder)
                ? Settings.GetDefaultAutogenMugshotsFolder()
                : d.AutogenMugshotsFolder;
            if (d.UseCuratedMugshots)
            {
                MugshotsFolder = d.MugshotsFolder;
            }

            MoveUnchosenMugshotSourcesLast(d);

            if (filterChanged)
            {
                _suppressNextActiveModsFilterOffer = true;
            }

            FilterByActiveMods = d.FilterByActiveMods;
            ModlistPath = d.ModlistPath;

            ModsFolder = d.ModsFolder;
            SkyrimRelease = d.SkyrimRelease;
            SkyrimGamePath = d.SkyrimGamePath;
            AmethystPluginsPath = d.AmethystPluginsPath;
            SkyrimIniPath = d.SkyrimIniPath;
            TargetPluginName = string.IsNullOrWhiteSpace(d.OutputPluginName)
                ? EnvironmentStateProvider.DefaultPluginName
                : d.OutputPluginName;
            ApplyEnvironmentTargetNow();
        }
        finally
        {
            SuppressPopupWarnings = suppressPopups;
        }

        if (modsFolderChanged)
        {
            await ApplyModsFolderAsync(d.ModsFolder);
        }
        else if (filterChanged)
        {
            await ReapplyActiveModsFilterAsync();
        }
        else if (mugshotsChanged)
        {
            await RelinkMugshotsAsync();
        }

        RequestThrottledSave();
    }

    /// <summary>
    /// Keeps the user's relative order of the sources they chose and moves the ones they did not
    /// choose to the end. Downloaded mugshots stay linked even when unchosen; last place just
    /// stops them winning over the sources the user picked.
    /// </summary>
    private void MoveUnchosenMugshotSourcesLast(SetupWizardDraft d)
    {
        bool IsChosen(MugshotSourceType s) => s switch
        {
            MugshotSourceType.DownloadedMugshots => d.UseCuratedMugshots,
            MugshotSourceType.FaceFinder => d.UseFaceFinder,
            MugshotSourceType.AutoGeneration => d.UseAutoGeneration,
            MugshotSourceType.LiveTile => d.UseLiveTiles,
            _ => false,
        };

        var current = MugshotSourcePriority.Select(i => i.Source).ToList();
        var desired = current.Where(IsChosen).Concat(current.Where(s => !IsChosen(s))).ToList();
        for (int target = 0; target < desired.Count; target++)
        {
            int index = MugshotSourcePriority.ToList().FindIndex(i => i.Source == desired[target]);
            if (index != target)
            {
                MugshotSourcePriority.Move(index, target);
            }
        }
    }

    private SplashScreenViewModel ShowSplash(bool modal, string? stepText = null)
    {
        var splash = new SplashScreenViewModel(AppInfo.ProgramVersion, _uiThread, _dialogs);
        if (stepText != null)
        {
            splash.UpdateStep(stepText);
        }
        _windows.Show(splash, modal: modal);
        return splash;
    }

    /// <summary>
    /// Switches to <paramref name="folder"/>: clears the per-mod settings of the old folder and runs
    /// the full scan. Shared by the folder picker and the setup wizard.
    /// </summary>
    private async Task ApplyModsFolderAsync(string folder)
    {
        StartupLogger.LogPhase("Deferred Mods Folder Selection");
        StartupLogger.Log($"User selected mods folder: {folder}");

        ModsFolder = folder;

        SplashScreenViewModel? splashScreen = null;
        try
        {
            // clear existing ModSettings to avoid cross-contamination
            _model.ModSettings.Clear();
            _model.CachedNonAppearanceMods.Clear();
            _model.CachedMissingMasterMods.Clear(); // Keyed on the above; orphans have nothing left to describe.

            // Same reason, for the on-disk half of the analysis output: the per-mod logs are named
            // after mods from the OLD folder, and nothing in the repopulation below will revisit
            // them to clean up. Left behind, they surface as mods the user does not have in the
            // Settings > Rejected NPCs tree.
            AnalysisLogCleaner.ClearAll();
            //

            _lazyMainWindowVm.Value.IsLoadingFolders = true;
            splashScreen = ShowSplash(modal: true, "First time analyzing mods folder. Subsequent runs will be faster.");

            // *** FIX: Removed the incorrect Task.Run wrapper. ***
            // The called methods are already async and handle their own threading internally.
            if (_lazyModListVM.IsValueCreated)
            {
                await _lazyModListVM.Value.PopulateModSettingsAsync(splashScreen);

                // Sync ModsViewModel.AllModSettings → Settings.ModSettings. PopulateModSettingsAsync
                // writes only to _allModSettingsInternal; without this call the model
                // (which we just cleared at line 1708) stays empty until the next
                // throttled SaveSettings fires. Same root cause as the fresh-install
                // BSA pre-warm bug fixed in App.xaml.cs after the initial InitializeAsync.
                _lazyModListVM.Value.SaveModSettingsToModel();
            }
            StartupLogger.Log("Mod population complete");

            if (_lazyNpcSelectionBar.IsValueCreated)
            {
                await _lazyNpcSelectionBar.Value.InitializeAsync(splashScreen);
            }
            StartupLogger.Log("NPC selection bar initialized");

            if (_lazyModListVM.IsValueCreated)
            {
                _lazyModListVM.Value.ApplyFilters();
            }

            RefreshNonAppearanceMods();
            RejectedNpcs.Invalidate(); // Logs were wiped above and rewritten by the repopulation.
        }
        finally
        {
            StartupLogger.Complete();
            _lazyMainWindowVm.Value.IsLoadingFolders = false;
            // Ensure the splash screen is closed and the main window is re-enabled
            if (splashScreen != null)
            {
                await splashScreen.CloseSplashScreenAsync();
            }
        }
    }

    /// <summary>
    /// Opens the Override Roots dialog for the GLOBAL default — the set every mod entry follows
    /// unless it has its own. Stored as null while it matches the catalog defaults, so an install
    /// that merely looked at the dialog keeps tracking the shipped default rather than freezing
    /// today's copy of it.
    /// </summary>
    private async Task SetDefaultOverrideTraversalRootsAsync()
    {
        var selectorVm = new OverrideRootSelectorViewModel(
            DefaultOverrideTraversalRoots ?? NpcRootFieldCatalog.Defaults,
            "all mods (default)");

        await _windows.ShowDialogAsync(selectorVm);

        if (selectorVm.HasChanged)
        {
            DefaultOverrideTraversalRoots = selectorVm.IsAtDefaults ? null : selectorVm.GetSelection();
        }
    }

    private bool _reapplyingActiveModsFilter;

    // Set by the setup wizard around its own filter change: it reloads (or scans) without asking,
    // so the throttled offer that its property changes trigger must not ask either.
    private bool _suppressNextActiveModsFilterOffer;

    private async void OfferToReapplyActiveModsFilter()
    {
        if (_suppressNextActiveModsFilterOffer)
        {
            _suppressNextActiveModsFilterOffer = false;
            return;
        }
        if (_reapplyingActiveModsFilter || !_lazyModListVM.IsValueCreated)
        {
            return;
        }

        if (_environmentStateProvider.Status != EnvironmentStateProvider.EnvironmentStatus.Valid)
        {
            return;
        }
        // Filter on but no usable file: nothing to apply yet (the user may be about to pick one).
        if (FilterByActiveMods && (string.IsNullOrWhiteSpace(ModlistPath) || !AppFiles.FileExists(ModlistPath)))
        {
            return;
        }

        string what = FilterByActiveMods
            ? "hide mods that are disabled in your modlist.txt"
            : "show the mods the modlist.txt filter was hiding";
        if (!await _dialogs.ConfirmAsync(
                $"Reload the mod list now to {what}?\n\n" +
                "Your NPC selections and per-mod settings are kept, including those of hidden mods. " +
                "If you choose No, the change takes effect the next time N.P.C.2 starts.",
                "Apply Active Mods Filter"))
        {
            return;
        }

        await ReapplyActiveModsFilterAsync();
    }

    private async Task ReapplyActiveModsFilterAsync()
    {
        if (_reapplyingActiveModsFilter || !_lazyModListVM.IsValueCreated)
        {
            return;
        }

        _reapplyingActiveModsFilter = true;
        SplashScreenViewModel? splashScreen = null;
        try
        {
            _lazyMainWindowVm.Value.IsLoadingFolders = true;
            splashScreen = ShowSplash(modal: true, "Applying active mods filter...");

            // Unlike a mods-folder change, the persisted ModSettings are NOT cleared: population
            // reloads them through the filter, which hides (and preserves) the disabled ones.
            _lazyModListVM.Value.SaveModSettingsToModel();
            await _lazyModListVM.Value.PopulateModSettingsAsync(splashScreen);
            _lazyModListVM.Value.SaveModSettingsToModel();

            if (_lazyNpcSelectionBar.IsValueCreated)
            {
                await _lazyNpcSelectionBar.Value.InitializeAsync(splashScreen);
            }
            _lazyModListVM.Value.ApplyFilters();
            RequestThrottledSave();
        }
        catch (Exception ex)
        {
            await _dialogs.ShowExceptionAsync("Could not apply the active mods filter:\n", ex,
                "Apply Active Mods Filter");
        }
        finally
        {
            _lazyMainWindowVm.Value.IsLoadingFolders = false;
            if (splashScreen != null)
            {
                await splashScreen.CloseSplashScreenAsync();
            }
            _reapplyingActiveModsFilter = false;
        }
    }

    private Task SelectModlistAsync() =>
        PickInto("Select modlist.txt", "modlist.txt", ModlistPath, f => ModlistPath = f);

    private async Task PickInto(string title, string fileName, string? current, Action<string> set)
    {
        string? file = await _filePicker.PickTxtAsync(title, fileName, current);
        if (file != null)
        {
            set(file);
        }
    }

    private Task SelectAmethystPluginsAsync() =>
        PickInto("Select the profile's plugins.txt", "plugins.txt", AmethystPluginsPath, f => AmethystPluginsPath = f);

    private Task SelectSkyrimIniAsync() =>
        PickInto("Select the profile's skyrim.ini", "skyrim.ini", SkyrimIniPath, f => SkyrimIniPath = f);

    private async Task SelectMugshotsFolderAsync()
    {
        string? folder = await _filePicker.PickFolderAsync("Select Mugshots Folder",
            GetSafeInitialDirectory(MugshotsFolder));
        if (folder == null)
        {
            return;
        }

        MugshotsFolder = folder;
        await RelinkMugshotsAsync();
    }

    /// <summary>Re-links mugshots after a Mugshots Folder change (folder picker and setup wizard).</summary>
    private async Task RelinkMugshotsAsync()
    {
        SplashScreenViewModel? splashScreen = null;
        try
        {
            _lazyMainWindowVm.Value.IsLoadingFolders = true;
            splashScreen = ShowSplash(modal: false);

            // *** FIX: Removed the incorrect Task.Run wrapper. ***
            if (_lazyNpcSelectionBar.IsValueCreated)
            {
                await _lazyNpcSelectionBar.Value.InitializeAsync(splashScreen);
            }

            if (_lazyModListVM.IsValueCreated)
            {
                await _lazyModListVM.Value.PopulateModSettingsAsync(splashScreen);
            }

            if (_lazyModListVM.IsValueCreated)
            {
                _lazyModListVM.Value.ApplyFilters();
            }
        }
        finally
        {
            _lazyMainWindowVm.Value.IsLoadingFolders = false;
            // Ensure the splash screen is closed and the main window is re-enabled
            if (splashScreen != null)
            {
                await splashScreen.CloseSplashScreenAsync();
            }
        }
    }

    private async Task SelectFaceFinderMugshotsFolderAsync()
    {
        string? folder = await _filePicker.PickFolderAsync("Select FaceFinder Cache Folder",
            GetSafeInitialDirectory(FaceFinderMugshotsFolder, Settings.GetDefaultFaceFinderMugshotsFolder()));
        if (folder != null)
        {
            FaceFinderMugshotsFolder = folder;
        }
    }

    private async Task SelectAutogenMugshotsFolderAsync()
    {
        string? folder = await _filePicker.PickFolderAsync("Select Auto-Generated Mugshots Folder",
            GetSafeInitialDirectory(AutogenMugshotsFolder, Settings.GetDefaultAutogenMugshotsFolder()));
        if (folder != null)
        {
            AutogenMugshotsFolder = folder;
        }
    }

    private async Task SelectOutputDirectoryAsync()
    {
        string? folder = await _filePicker.PickFolderAsync("Select Output Directory",
            GetSafeInitialDirectory(OutputDirectory, Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)));
        if (folder != null)
        {
            OutputDirectory = folder;
        }
    }

    // Helper to get a valid initial directory for folder pickers
    private static string GetSafeInitialDirectory(string preferredPath, string? fallbackPath = null)
    {
        if (!string.IsNullOrWhiteSpace(preferredPath) && AppFiles.DirectoryExists(preferredPath))
        {
            return preferredPath;
        }

        if (!string.IsNullOrWhiteSpace(fallbackPath) && AppFiles.DirectoryExists(fallbackPath))
        {
            return fallbackPath;
        }

        // Final fallback if neither preferred nor specific fallback exists
        return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    }

    private async Task OpenModLinkerWindowAsync()
    {
        var linkerViewModel = new ModFaceFinderLinkerViewModel(_model, new FaceFinderClient(_model, _eventLogger), _lazyModListVM.Value);
        await _windows.ShowDialogAsync(linkerViewModel);
    }

    private async Task DeleteCachedFaceFinderImagesAsync()
    {
        if (!_lazyModListVM.IsValueCreated)
        {
            await _dialogs.ShowWarningAsync("Mod list has not been initialized yet.", "Cannot Delete Mugshots");
            return;
        }

        var modSettings = _lazyModListVM.Value.AllModSettings.ToList();
        if (modSettings.Count == 0)
        {
            await _dialogs.ShowMessageAsync("No mod settings found to process.", "No Mugshots");
            return;
        }

        // Create progress window
        var progressVM = new ProgressWindowViewModel
        {
            Title = "Scanning Mugshots",
            StatusMessage = SelectedMugshotSearchModeFF == MugshotSearchMode.Fast
                ? "Checking cached FaceFinder images..."
                : "Counting cached FaceFinder images...",
            IsIndeterminate = SelectedMugshotSearchModeFF == MugshotSearchMode.Fast
        };

        IDisposable progressWindow = _windows.Show(progressVM);

        try
        {
            // Declare cachedFiles outside the if/else to ensure it's always initialized
            var cachedFiles = new List<string>();
            int cachedCount = 0;

            if (SelectedMugshotSearchModeFF == MugshotSearchMode.Fast)
            {
                // FAST MODE: Use cached list
                await Task.Run(() =>
                {
                    // Filter cached paths to only existing files
                    cachedFiles = _model.CachedFaceFinderPaths
                        .Where(path => !string.IsNullOrWhiteSpace(path) && AppFiles.FileExists(path))
                        .ToList();

                    // Remove non-existent files from cache
                    var nonExistentFiles = _model.CachedFaceFinderPaths
                        .Where(path => !AppFiles.FileExists(path))
                        .ToList();

                    if (nonExistentFiles.Count > 0)
                    {
                        _uiThread.Invoke(() =>
                        {
                            foreach (string? file in nonExistentFiles)
                            {
                                _model.CachedFaceFinderPaths.Remove(file);
                            }
                            // Persist the FaceFinder cache pruning immediately
                            // (parallel to the Generated-cache pruning above)
                            // so an abnormal exit doesn't leave stale-on-disk
                            // entries.
                            RequestThrottledSave();
                            Debug.WriteLine($"Removed {nonExistentFiles.Count} non-existent FaceFinder files from cache.");
                        });
                    }

                    cachedCount = cachedFiles.Count;
                });
            }
            else
            {
                // COMPREHENSIVE MODE: Scan all folders
                var allMugshotFolders = new List<(ModSettingViewModel modSetting, string folder)>();

                // Collect all folders
                foreach (ModSettingViewModel? modSetting in modSettings)
                {
                    if (progressVM.IsCancellationRequested)
                    {
                        progressWindow.Dispose();
                        return;
                    }

                    foreach (string mugshotFolder in modSetting.MugShotFolderPaths)
                    {
                        if (string.IsNullOrWhiteSpace(mugshotFolder) || !AppFiles.DirectoryExists(mugshotFolder))
                        {
                            continue;
                        }

                        allMugshotFolders.Add((modSetting, mugshotFolder));
                    }
                }

                if (allMugshotFolders.Count == 0)
                {
                    progressWindow.Dispose();
                    await _dialogs.ShowMessageAsync("No mugshot folders found to process.", "No Mugshots");
                    return;
                }

                // Scan for FaceFinder cached files
                progressVM.IsIndeterminate = false;
                progressVM.ProgressMaximum = allMugshotFolders.Count;
                progressVM.StatusMessage = "Scanning for cached FaceFinder images...";

                int foldersScanned = 0;

                await Task.Run(() =>
                {
                    foreach ((ModSettingViewModel? modSetting, string? mugshotFolder) in allMugshotFolders)
                    {
                        if (progressVM.IsCancellationRequested)
                        {
                            return;
                        }

                        try
                        {
                            IEnumerable<string> imageFiles = AppFiles.EnumerateFiles(mugshotFolder, "*.*", SearchOption.AllDirectories)
                                .Where(f => f.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ||
                                           f.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ||
                                           f.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase));

                            foreach (string? imageFile in imageFiles)
                            {
                                if (progressVM.IsCancellationRequested)
                                {
                                    return;
                                }

                                // Check if this is a FaceFinder cached image
                                string metadataPath = imageFile + FaceFinderClient.MetadataFileExtension;
                                if (AppFiles.FileExists(metadataPath))
                                {
                                    try
                                    {
                                        string metadataJson = AppFiles.ReadAllText(metadataPath);
                                        FaceFinderClient.FaceFinderMetadata? metadata = JsonConvert.DeserializeObject<FaceFinderClient.FaceFinderMetadata>(metadataJson);

                                        if (metadata?.Source == "FaceFinder")
                                        {
                                            cachedFiles.Add(imageFile);
                                            cachedCount++;
                                        }
                                    }
                                    catch (Exception ex)
                                    {
                                        Debug.WriteLine($"Error reading metadata for {imageFile}: {ex.Message}");
                                    }
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            Debug.WriteLine($"Error scanning folder '{mugshotFolder}': {ex.Message}");
                        }

                        foldersScanned++;
                        _uiThread.Invoke(() =>
                        {
                            progressVM.UpdateProgress(foldersScanned,
                                $"Scanning folders... Found {cachedCount} cached FaceFinder images");
                        });
                    }
                });
            }

            if (progressVM.IsCancellationRequested)
            {
                progressWindow.Dispose();
                return;
            }

            if (cachedCount == 0 || cachedFiles.Count == 0)
            {
                progressWindow.Dispose();
                await _dialogs.ShowMessageAsync("No cached FaceFinder images found to delete.", "Nothing to Delete");
                return;
            }

            // Close progress window temporarily for confirmation dialog
            progressWindow.Dispose();

            // Group files by their containing folder for display
            var filesByFolder = cachedFiles
                .GroupBy(file => Path.GetDirectoryName(file) ?? string.Empty)
                .OrderBy(g => g.Key)
                .ToDictionary(g => g.Key, g => g.OrderBy(f => Path.GetFileName(f)).ToList());

            // Build the detailed message
            var messageBuilder = new StringBuilder();
            messageBuilder.AppendLine(CultureInfo.InvariantCulture, $"Found {cachedFiles.Count} cached FaceFinder image(s) in {filesByFolder.Count} folder(s).");
            messageBuilder.AppendLine();
            messageBuilder.AppendLine("This will permanently delete all cached FaceFinder images and their metadata.");
            messageBuilder.AppendLine("Empty folders will also be removed.");
            messageBuilder.AppendLine();
            messageBuilder.AppendLine("Files to be deleted:");
            messageBuilder.AppendLine("═══════════════════════════════════════════════════════════");
            messageBuilder.AppendLine();

            foreach (KeyValuePair<string, List<string>> folderGroup in filesByFolder)
            {
                messageBuilder.AppendLine(CultureInfo.InvariantCulture, $"📁 {folderGroup.Key}");
                foreach (string? file in folderGroup.Value)
                {
                    messageBuilder.AppendLine(CultureInfo.InvariantCulture, $"   • {Path.GetFileName(file)}");
                }
                messageBuilder.AppendLine(); // Empty line between folders
            }

            messageBuilder.AppendLine("═══════════════════════════════════════════════════════════");
            messageBuilder.AppendLine();
            messageBuilder.AppendLine("Are you sure you want to continue?");

            // Confirm deletion with scrollable list
            if (!await _dialogs.ConfirmAsync(messageBuilder.ToString(), "Confirm Deletion"))
            {
                return;
            }

            // Reopen progress window for deletion
            progressVM = new ProgressWindowViewModel
            {
                Title = "Deleting Images",
                StatusMessage = "Deleting cached FaceFinder images...",
                ProgressMaximum = cachedFiles.Count,
                IsIndeterminate = false
            };

            progressWindow = _windows.Show(progressVM);

            // Perform deletion
            int deletedCount = 0;
            var emptyFoldersToRemove = new Dictionary<ModSettingViewModel, List<string>>();

            await Task.Run(() =>
            {
                foreach (string imageFile in cachedFiles)
                {
                    if (progressVM.IsCancellationRequested)
                    {
                        return;
                    }

                    try
                    {
                        // Find which mod setting this file belongs to
                        ModSettingViewModel mugshotFolder = modSettings
                            .SelectMany(ms => ms.MugShotFolderPaths.Select(folder => (ms, folder)))
                            .FirstOrDefault(x => imageFile.StartsWith(x.folder, StringComparison.OrdinalIgnoreCase))
                            .ms;

                        // Delete the image file
                        AppFiles.DeleteFile(imageFile);
                        deletedCount++;

                        // Delete the metadata file
                        string metadataPath = imageFile + FaceFinderClient.MetadataFileExtension;
                        if (AppFiles.FileExists(metadataPath))
                        {
                            AppFiles.DeleteFile(metadataPath);
                        }

                        // Remove from cache + immediate throttled save so the
                        // entry doesn't survive the next session as a stale
                        // pointer to a now-deleted file.
                        _uiThread.Invoke(() =>
                        {
                            _model.CachedFaceFinderPaths.Remove(imageFile);
                            RequestThrottledSave();
                        });

                        // Clean up empty parent directories
                        if (mugshotFolder != null)
                        {
                            string? correspondingFolder = mugshotFolder.MugShotFolderPaths
                                .FirstOrDefault(f => imageFile.StartsWith(f, StringComparison.OrdinalIgnoreCase));

                            if (correspondingFolder != null)
                            {
                                string? parentDir = Path.GetDirectoryName(imageFile);
                                while (parentDir != null &&
                                       !parentDir.Equals(correspondingFolder, StringComparison.OrdinalIgnoreCase) &&
                                       AppFiles.DirectoryExists(parentDir) &&
                                       !AppFiles.EnumerateFileSystemEntries(parentDir).Any())
                                {
                                    try
                                    {
                                        AppFiles.DeleteDirectory(parentDir);
                                        Debug.WriteLine($"Deleted empty parent folder: {parentDir}");
                                        parentDir = Path.GetDirectoryName(parentDir);
                                    }
                                    catch (Exception deleteEx)
                                    {
                                        Debug.WriteLine($"Failed to delete empty parent folder '{parentDir}': {deleteEx.Message}");
                                        break;
                                    }
                                }

                                // Check if the root mugshot folder is now empty
                                if (AppFiles.DirectoryExists(correspondingFolder) &&
                                    !AppFiles.EnumerateFileSystemEntries(correspondingFolder).Any())
                                {
                                    try
                                    {
                                        AppFiles.DeleteDirectory(correspondingFolder, true);
                                        Debug.WriteLine($"Deleted empty mugshot folder: {correspondingFolder}");

                                        if (!emptyFoldersToRemove.TryGetValue(mugshotFolder, out List<string>? foldersForMugshot))
                                        {
                                            foldersForMugshot = new List<string>();
                                            emptyFoldersToRemove[mugshotFolder] = foldersForMugshot;
                                        }
                                        foldersForMugshot.Add(correspondingFolder);
                                    }
                                    catch (Exception deleteDirEx)
                                    {
                                        Debug.WriteLine($"Failed to delete empty folder '{correspondingFolder}': {deleteDirEx.Message}");
                                    }
                                }
                            }
                        }

                        _uiThread.Invoke(() =>
                        {
                            progressVM.UpdateProgress(deletedCount,
                                $"Deleted {deletedCount} of {cachedFiles.Count} images...");
                        });
                    }
                    catch (Exception deleteEx)
                    {
                        Debug.WriteLine($"Failed to delete file '{imageFile}': {deleteEx.Message}");
                        // Remove from cache even if delete failed (file doesn't exist)
                        _uiThread.Invoke(() =>
                        {
                            _model.CachedFaceFinderPaths.Remove(imageFile);
                            RequestThrottledSave();
                        });
                    }
                }
            });

            progressWindow.Dispose();

            if (progressVM.IsCancellationRequested)
            {
                await _dialogs.ShowMessageAsync($"Operation cancelled. Deleted {deletedCount} of {cachedFiles.Count} cached FaceFinder images.",
                    "Deletion Cancelled");
            }
            else
            {
                // Update mod settings on the UI thread
                await _uiThread.InvokeAsync(() =>
                {
                    foreach (KeyValuePair<ModSettingViewModel, List<string>> kvp in emptyFoldersToRemove)
                    {
                        ModSettingViewModel modSetting = kvp.Key;
                        List<string> foldersToRemove = kvp.Value;

                        foreach (string folder in foldersToRemove)
                        {
                            if (modSetting.MugShotFolderPaths.Remove(folder))
                            {
                                Debug.WriteLine($"Removed folder '{folder}' from mod setting '{modSetting.DisplayName}'");
                            }
                        }

                        // Recalculate mugshot validity for the mod
                        _lazyModListVM.Value?.RecalculateMugshotValidity(modSetting);
                    }

                    // Refresh the NPC view if it's loaded
                    if (_lazyNpcSelectionBar.IsValueCreated)
                    {
                        _lazyNpcSelectionBar.Value.RefreshCurrentNpcAppearanceSources();
                    }
                });

                await _dialogs.ShowMessageAsync($"Successfully deleted {deletedCount} cached FaceFinder image(s).",
                    "Deletion Complete");
            }
        }
        catch (Exception ex)
        {
            progressWindow?.Dispose();
            await _dialogs.ShowExceptionAsync("An error occurred: ", ex);
        }
    }

    // --- Placeholder Command Handlers ---
    private Task ShowPatchingModeHelpAsync()
    {
        string helpText = @"Patching Mode Help:

Create:
NPC Plugins are imported directly from their selected Appearance Mods.
When the output plugin is generated, place it as high as it will go in your load order, and then use Synthesis FaceFixer (or manually perform conflict resolution) to forward the faces to your final load order.

Create And Patch:
NPC plugins are imported from their conflict-winning override in your load order, and their appearance is modified to match their selected Appearance Mod.
When the ouptut plugin is generated, put it at the end of your load order.";

        return _dialogs.ShowMessageAsync(helpText, "Patching Mode Information");
    }

    private Task ShowOverrideHandlingModeHelpAsync()
    {
        string helpText = @"Override Handling Mode:

This setting determines how the default behavior for how the patcher handles mods that override/modify non-appearance records from the base game or other mods.

IMPORANT: Handling overrides makes patching take longer, and is only needed in very rare cases. You almost certainly should leave the default behavior as Ignore.

Options:

- Ignore:
  - The overriden records will be left as-is. If there are conflicts, it'll be up to you to patch them yourself.
  - The output plugin will be mastered to the mods providing the records being overridden.

- Include:
  - The overriden records will be copied into the output plugin.
  - In Create And Patch mode, only the changed aspects of the record will be applied.
  - The output plugin will still be mastered to the mods providing the records being overridden.

- Include As New:
  - The overridden records will be added to the output plugin as new records.
  - This mode may be appropriate if you have two Appearance Mods overriding the same record in different ways, which would make them incompatible with each other otherwise.";
        return _dialogs.ShowMessageAsync(helpText, "Override Handling Mode Information");
    }

    private async Task SelectBackgroundColorAsync()
    {
        RgbaColor? picked = await _colorPicker.PickColorAsync(MugshotBackgroundColor.Color.ToRgba());
        if (picked is { } c)
        {
            MugshotBackgroundColor = new SolidColorBrush(c.ToAvalonia());
        }
    }

    private async Task SelectInternalBackgroundColorAsync()
    {
        RgbaColor? picked = await _colorPicker.PickColorAsync(InternalBackgroundColor.Color.ToRgba());
        if (picked is { } c)
        {
            InternalBackgroundColor = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B));
        }
    }

    private async Task PickFaceGenColorAsync(Action<SolidColorBrush> setter, Func<Color> getInitial)
    {
        Color initial = getInitial();
        RgbaColor? picked = await _colorPicker.PickColorAsync(RgbaColor.FromRgb(initial.R, initial.G, initial.B));
        if (picked is { } c)
        {
            setter(new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B)));
        }
    }

    // --- NEW: Helper to validate JSON string ---
    private bool IsValidJson(string? str)
    {
        if (string.IsNullOrWhiteSpace(str))
        {
            return false;
        }

        try
        {
            JsonConvert.DeserializeObject(str);
            return true;
        }
        catch (JsonReaderException)
        {
            return false;
        }
    }

    private async Task GenerateAllMugshotsAsync()
    {
        if (!_lazyModListVM.IsValueCreated)
        {
            await _dialogs.ShowWarningAsync("Mod list has not been initialized yet.", "Cannot Generate Mugshots");
            return;
        }

        var modSettings = _lazyModListVM.Value.AllModSettings.ToList();
        if (modSettings.Count == 0)
        {
            await _dialogs.ShowMessageAsync("No mod settings found to process.", "No Mods");
            return;
        }

        // Honor the scope dropdown to the left of the button: "All" (or empty)
        // processes every mod; otherwise restrict the batch to the chosen mod.
        string selectedModScope = SelectedMugshotGenerationMod;
        bool generateForAllMods = string.IsNullOrEmpty(selectedModScope)
                                  || selectedModScope == AllMugshotModsOption;
        if (!generateForAllMods)
        {
            modSettings = modSettings
                .Where(m => string.Equals(m.DisplayName, selectedModScope, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (modSettings.Count == 0)
            {
                await _dialogs.ShowMessageAsync(
                    $"The selected mod '{selectedModScope}' was not found. It may have been removed or renamed; choose another option from the dropdown.",
                    "Mod Not Found");
                return;
            }
        }

        if (!UseAutoGeneration)
        {
            await _dialogs.ShowWarningAsync(
                "The local renderer (Auto-Generate missing mugshots) is disabled. Enable it under FaceFinder/Auto-Generate settings before running this batch.\n\n" +
                "FaceFinder downloads have their own \"Batch Download Mugshots\" button in the FaceFinder section.",
                "Nothing To Generate");
            return;
        }

        // An explicit batch is the user's "check again now": let stamped
        // missing-asset mugshots re-render even if their once-per-session
        // auto-re-render was already spent by a tile load.
        _batchMugshotGenerator.ResetMissingAssetRerenderClaims();

        // Build the work list. We resolve each NPC record once up-front so we
        // can sort by NpcGroupingKey (sex → race → worn-armor → head-parts →
        // hair) inside each mod. This minimizes the number of distinct
        // skeletons / body meshes / textures the renderer touches between
        // adjacent renders, without any NIF parsing.
        ILinkCache<ISkyrimMod, ISkyrimModGetter>? linkCache = _environmentStateProvider.LinkCache;
        if (linkCache == null)
        {
            await _dialogs.ShowErrorAsync(
                "The Skyrim load order isn't initialized; cannot resolve NPC records.",
                "Environment Not Ready");
            return;
        }

        var workList = new List<(ModSettingViewModel Mod, FormKey Npc, string Display, Auxilliary.NpcGroupingKey Key)>();
        foreach (ModSettingViewModel? mod in modSettings)
        {
            if (mod.NpcFormKeysToDisplayName == null || mod.NpcFormKeysToDisplayName.Count == 0)
            {
                continue;
            }
            // Group all of one mod's NPCs together (so the popup's mod name
            // is meaningful), then sort within the mod by the grouping key.
            var modBucket = new List<(ModSettingViewModel Mod, FormKey Npc, string Display, Auxilliary.NpcGroupingKey Key)>(
                mod.NpcFormKeysToDisplayName.Count);
            foreach ((FormKey fk, string? displayName) in mod.NpcFormKeysToDisplayName)
            {
                if (!linkCache.TryResolve<INpcGetter>(fk, out INpcGetter? npcGetter) || npcGetter == null)
                {
                    // Records that don't resolve in the current load order
                    // can't be rendered — skip silently. The batch counters
                    // never see them so progress totals stay accurate.
                    continue;
                }
                Auxilliary.NpcGroupingKey key = Auxilliary.BuildNpcGroupingKey(npcGetter);
                modBucket.Add((mod, fk, displayName, key));
            }
            modBucket.Sort((a, b) => a.Key.CompareTo(b.Key));
            workList.AddRange(modBucket);
        }

        if (workList.Count == 0)
        {
            await _dialogs.ShowMessageAsync("No NPCs found to process.", "Nothing To Generate");
            return;
        }

        var progressVM = new ProgressWindowViewModel
        {
            Title = generateForAllMods ? "Generate All Mugshots" : $"Generate Mugshots — {selectedModScope}",
            StatusMessage = $"Preparing to scan {workList.Count} NPC{(workList.Count == 1 ? "" : "s")}...",
            CurrentSubItem = string.Empty,
            EtaText = string.Empty,
            CancelButtonText = "Abort",
            ProgressMaximum = workList.Count,
            ProgressValue = 0,
            IsIndeterminate = false,
        };

        IDisposable progressWindow = _windows.Show(progressVM);

        int generatedCount = 0;
        int skippedCount = 0;
        int failedCount = 0;
        // Internal renders that completed but were discarded because the
        // user toggled AssetValidatedMugshotsOnly and the render reported
        // missing meshes/textures. Counted separately so the summary
        // distinguishes "no source could render this" (failed) from
        // "render produced an incomplete image and we suppressed it".
        int missingAssetSkippedCount = 0;
        // Snapshot the toggle at batch start: the WhenAnyValue write-through
        // could theoretically flip the model mid-batch if the user opens
        // settings while it runs, and we want consistent behavior across the
        // run rather than half-validated / half-not.
        bool assetValidatedOnly = AssetValidatedMugshotsOnly;
        // Generation-only timing for the ETA: pre-existing skips return in
        // milliseconds and would crash the average toward zero (then the ETA
        // creeps back up as real renders start). Tracking time spent only on
        // items that actually produced new bytes, paired with the running
        // rate-of-generation, keeps the estimate stable across mixed batches.
        var etaCalculator = new EtaCalculator();
        var stopwatch = Stopwatch.StartNew();

        try
        {
            await Task.Run(async () =>
            {
                for (int i = 0; i < workList.Count; i++)
                {
                    if (progressVM.IsCancellationRequested)
                    {
                        break;
                    }

                    (ModSettingViewModel? mod, FormKey npcFormKey, string? displayName, Auxilliary.NpcGroupingKey _) = workList[i];

                    // Marshal UI updates onto the dispatcher; everything else
                    // runs on the background pool so the UI stays responsive
                    // (and the popup remains minimizable / draggable).
                    _uiThread.Invoke(() =>
                    {
                        progressVM.CurrentSubItem = $"{mod.DisplayName} — {displayName}";
                        progressVM.StatusMessage = $"Generating mugshots ({i + 1} of {workList.Count})";
                    });

                    bool produced = false;
                    TimeSpan itemStart = stopwatch.Elapsed;
                    try
                    {
                        // The renderer is internally serialized; passing
                        // CancellationToken.None gives "soft abort" semantics
                        // (the in-flight render finishes naturally; the loop
                        // just stops dispatching new ones). Callers expecting
                        // a hard mid-render kill should use the per-tile
                        // pipeline which threads its own token through.
                        GenerationResult rendererResult = await _batchMugshotGenerator.RunSelectedRendererAsync(
                            npcFormKey, mod, CancellationToken.None, assetValidatedOnly);
                        if (rendererResult.AlreadyCurrent)
                        {
                            produced = true;
                            skippedCount++;
                        }
                        else if (rendererResult.Generated)
                        {
                            produced = true;
                            generatedCount++;
                        }
                        else if (assetValidatedOnly
                                 && (rendererResult.MissingMeshes.Count > 0
                                     || rendererResult.MissingTextures.Count > 0))
                        {
                            // Render completed but the validated-only gate
                            // discarded the bytes. Counted as a deliberate
                            // skip, NOT a failure — the user opted into
                            // this outcome.
                            produced = true;
                            missingAssetSkippedCount++;
                        }

                        if (!produced)
                        {
                            // No path produced a file — record as failure so
                            // the summary is honest. Common causes: NPC's
                            // mod has no folders,
                            // mesh resolution failed (Internal).
                            failedCount++;
                        }
                    }
                    catch (Exception ex)
                    {
                        failedCount++;
                        Debug.WriteLine($"Generate-all failed for {npcFormKey} ({mod.DisplayName}): {ex.Message}");
                        _eventLogger.Log($"Generate-all failed for {npcFormKey}: {ex.Message}", "BATCH_GEN_ERROR");
                    }

                    // Feed the wall-clock cost of EVERY item (cheap skips/cache hits
                    // included — the user waits for those too) into a recency-weighted
                    // estimator. Projecting from recent throughput rather than a
                    // cumulative average keeps the ETA honest when the heavy renders
                    // are front- or back-loaded in the work list.
                    etaCalculator.RecordItem((stopwatch.Elapsed - itemStart).TotalSeconds);

                    int processed = i + 1;
                    int remaining = workList.Count - processed;
                    TimeSpan? eta = etaCalculator.Estimate(remaining);

                    _uiThread.Invoke(() =>
                    {
                        progressVM.UpdateProgress(processed);
                        progressVM.SetEta(eta);
                    });
                }
            });
        }
        finally
        {
            stopwatch.Stop();
            try { progressWindow.Dispose(); }
            catch (Exception ex) { Debug.WriteLine($"Failed to close progress window: {ex.Message}"); }
        }

        var summary = new StringBuilder();
        summary.AppendLine(progressVM.IsCancellationRequested
            ? $"Mugshot generation aborted after {generatedCount + skippedCount + failedCount + missingAssetSkippedCount} of {workList.Count} NPCs."
            : $"Mugshot generation complete for {workList.Count} NPCs.");
        summary.AppendLine();
        summary.AppendLine(CultureInfo.InvariantCulture, $"Generated:    {generatedCount}");
        summary.AppendLine(CultureInfo.InvariantCulture, $"Already current: {skippedCount}");
        if (missingAssetSkippedCount > 0)
        {
            summary.AppendLine(CultureInfo.InvariantCulture, $"Skipped (missing assets): {missingAssetSkippedCount}");
        }
        summary.AppendLine(CultureInfo.InvariantCulture, $"Failed / no source: {failedCount}");
        summary.AppendLine();
        summary.AppendLine(CultureInfo.InvariantCulture, $"Elapsed: {FormatElapsed(stopwatch.Elapsed)}");

        await _dialogs.ShowMessageAsync(summary.ToString(),
            progressVM.IsCancellationRequested ? "Generation Aborted" : "Generation Complete");
    }

    /// <summary>FaceFinder-only batch. Uses the server's mod-level enumeration
    /// (<c>/api/public/mods/search</c> + <c>/api/public/mod/faces/search</c>)
    /// to pre-filter to NPCs the server actually has before issuing any
    /// image downloads — the older per-NPC probe was hitting the API once
    /// per local NPC even though ~90% of those returned empty, wasting most
    /// of the batch on database misses. Two-phase flow:
    /// <list type="number">
    /// <item>Pull the server's full mod catalog (paginated) once, build a
    /// case-insensitive name → id map.</item>
    /// <item>For each local mod whose name maps to a server id, fetch all
    /// of that mod's server-side faces in one paginated call, intersect with
    /// the user's local NPCs, and run cache-check / download on the matches
    /// (one HTTP request per cache miss instead of one per NPC).</item>
    /// </list>
    /// Deliberately orthogonal to the local-renderer "Batch Generate Mugshots"
    /// — neither falls back to the other, so the user can run them
    /// independently and see exactly which source provided what.</summary>
    private async Task BatchDownloadFaceFinderMugshotsAsync()
    {
        if (!_lazyModListVM.IsValueCreated)
        {
            await _dialogs.ShowWarningAsync("Mod list has not been initialized yet.", "Cannot Download Mugshots");
            return;
        }

        if (!UseFaceFinderFallback)
        {
            await _dialogs.ShowWarningAsync(
                "FaceFinder is disabled. Enable \"Use FaceFinder API for missing mugshots\" before running this batch.",
                "FaceFinder Disabled");
            return;
        }

        var modSettings = _lazyModListVM.Value.AllModSettings.ToList();
        if (modSettings.Count == 0)
        {
            await _dialogs.ShowMessageAsync("No mod settings found to process.", "No Mods");
            return;
        }

        // When caching is off, the batch can only ask the API "is this
        // available?" — no bytes get persisted. Warn the user up front so
        // they can either enable caching or back out, rather than running
        // a long batch that produces no on-disk artifacts.
        if (!CacheFaceFinderImages)
        {
            bool confirmNoCache = await _dialogs.ConfirmAsync(
                "FaceFinder image caching is OFF. The batch will query availability for every matched NPC " +
                "but will NOT download any images — they'll only be fetched on-demand at view time.\n\n" +
                "Continue with availability-only checks?",
                "FaceFinder Caching Disabled");
            if (!confirmNoCache)
            {
                return;
            }
        }

        ILinkCache<ISkyrimMod, ISkyrimModGetter>? linkCache = _environmentStateProvider.LinkCache;
        if (linkCache == null)
        {
            await _dialogs.ShowErrorAsync(
                "The Skyrim load order isn't initialized; cannot resolve NPC records.",
                "Environment Not Ready");
            return;
        }

        // Mods with at least one resolvable NPC in the current load order.
        // We intentionally skip mods with empty NPC lists — the server-side
        // face enumeration would have nothing to intersect against, so the
        // mod-catalog and faces-for-mod calls would both be wasted work.
        var modsWithNpcs = new List<(ModSettingViewModel Mod, Dictionary<string, (FormKey FormKey, string Display)> LocalByFormKeyString)>();
        foreach (ModSettingViewModel? mod in modSettings)
        {
            if (mod.NpcFormKeysToDisplayName == null || mod.NpcFormKeysToDisplayName.Count == 0)
            {
                continue;
            }

            var localByFormKeyString = new Dictionary<string, (FormKey FormKey, string Display)>(StringComparer.OrdinalIgnoreCase);
            foreach ((FormKey fk, string? displayName) in mod.NpcFormKeysToDisplayName)
            {
                if (!linkCache.TryResolve<INpcGetter>(fk, out INpcGetter? npcGetter) || npcGetter == null)
                {
                    continue;
                }
                // Mirror FaceFinderClient.GetFaceDataAsync's wire format so
                // the server's npc.form_key strings compare cleanly: uppercase
                // 8-char hex id + lowercase plugin filename.
                string keyStr = $"{fk.ID:X8}:{fk.ModKey.FileName.String.ToLowerInvariant()}";
                if (!localByFormKeyString.ContainsKey(keyStr))
                {
                    localByFormKeyString.Add(keyStr, (fk, displayName));
                }
            }
            if (localByFormKeyString.Count > 0)
            {
                modsWithNpcs.Add((mod, localByFormKeyString));
            }
        }

        if (modsWithNpcs.Count == 0)
        {
            await _dialogs.ShowMessageAsync("No NPCs found to process.", "Nothing To Download");
            return;
        }

        // Build the progress window now so the user sees the catalog-index
        // phase up front rather than a frozen UI for the first several
        // seconds. The progress maximum is set to the number of mods until
        // we transition to the per-NPC download phase below.
        var progressVM = new ProgressWindowViewModel
        {
            Title = "Batch Download FaceFinder Mugshots",
            StatusMessage = "Indexing FaceFinder mod catalog...",
            CurrentSubItem = string.Empty,
            EtaText = string.Empty,
            CancelButtonText = "Abort",
            ProgressMaximum = modsWithNpcs.Count,
            ProgressValue = 0,
            IsIndeterminate = true,
        };
        IDisposable progressWindow = _windows.Show(progressVM);

        int downloadedCount = 0;        // API hit, bytes fetched + cached.
        int availableCount = 0;         // API hit, caching off (not downloaded).
        int alreadyCachedCount = 0;     // Local cache file present + still current.
        int notAvailableCount = 0;      // Local NPC has no entry on server.
        int errorCount = 0;             // HTTP / parse error.
        int modsResolvedCount = 0;      // Local mods that matched a server mod.
        int modsNotOnServerCount = 0;   // Local mods absent from server catalog.
        // Snapshot the caching toggle once so a mid-batch flip can't
        // half-cache the run.
        bool cacheBytes = CacheFaceFinderImages;
        var etaCalculator = new EtaCalculator();
        var stopwatch = Stopwatch.StartNew();

        try
        {
            await Task.Run(async () =>
            {
                // Phase 1: index the server's mod catalog. One paginated
                // walk amortized across the whole batch.
                Dictionary<string, int> serverMods;
                try
                {
                    // v2 endpoint by default; reverts to the v1 amalgamation walk when
                    // FaceFinderSearchFallback.txt is present in the data folder.
                    serverMods = await _faceFinderClient.SearchAllModsAsync();
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"FaceFinder batch: mod catalog fetch failed: {ex.Message}");
                    _eventLogger.Log($"FaceFinder batch: mod catalog fetch failed: {ex.Message}", "FACEFINDER");
                    serverMods = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                }

                if (progressVM.IsCancellationRequested)
                {
                    return;
                }

                // Phase 2: per-mod face enumeration + download. Build a flat
                // list of (mod, localNpcFormKey, displayName, serverFace)
                // tuples so the inner loop can drive the progress bar one
                // tick per NPC regardless of how the mod resolved.
                var workItems = new List<(ModSettingViewModel Mod, FormKey Npc, string Display, FaceFinderModFaceResult? Face)>();
                int totalMods = modsWithNpcs.Count;
                int modIndex = 0;
                foreach ((ModSettingViewModel? mod, Dictionary<string, (FormKey FormKey, string Display)>? localByFormKeyString) in modsWithNpcs)
                {
                    if (progressVM.IsCancellationRequested)
                    {
                        break;
                    }

                    modIndex++;

                    _uiThread.Invoke(() =>
                    {
                        progressVM.CurrentSubItem = mod.DisplayName;
                        progressVM.StatusMessage = $"Indexing FaceFinder mod catalog ({modIndex} of {totalMods})";
                    });

                    // Resolve the FaceFinder name via the existing manual
                    // mapping table (Settings > "Link Mod Names to
                    // FaceFinder"), falling back to the local display name.
                    string faceFinderModName = mod.DisplayName;
                    if (_model.FaceFinderModNameMappings.TryGetValue(mod.DisplayName, out List<string>? mappedNames)
                        && mappedNames.LastOrDefault() is { } lastMappedName)
                    {
                        faceFinderModName = lastMappedName;
                    }

                    if (!serverMods.TryGetValue(faceFinderModName, out int modId))
                    {
                        modsNotOnServerCount++;
                        // Every local NPC for this mod counts as "not on
                        // FaceFinder" — the per-NPC summary line should
                        // still tally them so the user sees the breakdown.
                        notAvailableCount += localByFormKeyString.Count;
                        // Still tick the progress bar by the mod's NPC count
                        // so the bar moves smoothly between mod transitions.
                        foreach ((FormKey FormKey, string Display) entry in localByFormKeyString.Values)
                        {
                            workItems.Add((mod, entry.FormKey, entry.Display, null));
                        }
                        continue;
                    }

                    modsResolvedCount++;
                    List<FaceFinderModFaceResult> serverFaces;
                    try
                    {
                        // v2 endpoint by default; same FaceFinderSearchFallback.txt reverts to v1.
                        serverFaces = await _faceFinderClient.SearchFacesForModAsync(modId);
                    }
                    catch (Exception ex)
                    {
                        errorCount++;
                        Debug.WriteLine($"FaceFinder batch: faces fetch failed for {mod.DisplayName} (modId={modId}): {ex.Message}");
                        _eventLogger.Log($"FaceFinder batch faces fetch failed for {mod.DisplayName}: {ex.Message}", "FACEFINDER");
                        // Still enqueue the NPCs so they get a progress tick.
                        foreach ((FormKey FormKey, string Display) entry in localByFormKeyString.Values)
                        {
                            workItems.Add((mod, entry.FormKey, entry.Display, null));
                        }
                        continue;
                    }

                    var serverFacesByKey = new Dictionary<string, FaceFinderModFaceResult>(StringComparer.OrdinalIgnoreCase);
                    foreach (FaceFinderModFaceResult face in serverFaces)
                    {
                        serverFacesByKey.TryAdd(face.FormKey, face);
                    }

                    foreach ((string? keyStr, (FormKey FormKey, string Display) entry) in localByFormKeyString)
                    {
                        serverFacesByKey.TryGetValue(keyStr, out FaceFinderModFaceResult? face);
                        workItems.Add((mod, entry.FormKey, entry.Display, face));
                    }
                }

                if (progressVM.IsCancellationRequested)
                {
                    return;
                }

                // Phase 3: drive the per-NPC cache-check / download loop
                // off the pre-built work plan.
                int totalNpcs = workItems.Count;
                _uiThread.Invoke(() =>
                {
                    progressVM.IsIndeterminate = false;
                    progressVM.ProgressMaximum = totalNpcs;
                    progressVM.ProgressValue = 0;
                });

                for (int i = 0; i < workItems.Count; i++)
                {
                    if (progressVM.IsCancellationRequested)
                    {
                        break;
                    }

                    (ModSettingViewModel? mod, FormKey npcFormKey, string? displayName, FaceFinderModFaceResult? face) = workItems[i];
                    TimeSpan itemStart = stopwatch.Elapsed;

                    _uiThread.Invoke(() =>
                    {
                        progressVM.CurrentSubItem = $"{mod.DisplayName} — {displayName}";
                        progressVM.StatusMessage = $"Processing FaceFinder mugshots ({i + 1} of {totalNpcs})";
                    });

                    if (face == null)
                    {
                        // Already counted as notAvailable above (or counted
                        // as part of an errored mod); just advance the bar.
                    }
                    else
                    {
                        try
                        {
                            GenerationResult ffResult = await _batchMugshotGenerator.ProcessKnownFaceAsync(
                                npcFormKey, mod.DisplayName, face.ImageUrl,
                                face.UpdatedAt, face.ExternalUrl,
                                downloadBytesIfHit: cacheBytes,
                                token: CancellationToken.None);

                            switch (ffResult.Source)
                            {
                                case GenerationSource.FaceFinderCache:
                                    alreadyCachedCount++;
                                    break;
                                case GenerationSource.FaceFinderDownload:
                                    if (ffResult.ProducedFile)
                                    {
                                        downloadedCount++;
                                    }
                                    else
                                    {
                                        // In-memory bytes only — shouldn't
                                        // happen for the batch path (caching
                                        // gate matches cacheBytes), but count
                                        // defensively rather than miscount.
                                        availableCount++;
                                    }
                                    break;
                                case GenerationSource.FaceFinderAvailable:
                                    availableCount++;
                                    break;
                                default:
                                    // ProcessKnownFaceAsync returned None
                                    // (UseFaceFinderFallback flipped off
                                    // mid-run, or an unexpected error
                                    // logged inside the helper).
                                    errorCount++;
                                    break;
                            }
                        }
                        catch (Exception ex)
                        {
                            errorCount++;
                            Debug.WriteLine($"FaceFinder batch failed for {npcFormKey} ({mod.DisplayName}): {ex.Message}");
                            _eventLogger.Log($"FaceFinder batch failed for {npcFormKey}: {ex.Message}", "FACEFINDER");
                        }

                    }

                    // Record the wall-clock cost of every item (instant cache hits and
                    // "not available" entries included) and estimate from recent
                    // throughput, so the ETA tracks the real download mix as it unfolds
                    // instead of lagging behind a cumulative average.
                    etaCalculator.RecordItem((stopwatch.Elapsed - itemStart).TotalSeconds);

                    int processed = i + 1;
                    int remaining = totalNpcs - processed;
                    TimeSpan? eta = etaCalculator.Estimate(remaining);

                    _uiThread.Invoke(() =>
                    {
                        progressVM.UpdateProgress(processed);
                        progressVM.SetEta(eta);
                    });
                }
            });
        }
        finally
        {
            stopwatch.Stop();
            try { progressWindow.Dispose(); }
            catch (Exception ex) { Debug.WriteLine($"Failed to close progress window: {ex.Message}"); }
        }

        int totalProcessed = downloadedCount + availableCount + alreadyCachedCount
                             + notAvailableCount + errorCount;
        var summary = new StringBuilder();
        int totalNpcsExpected = modsWithNpcs.Sum(m => m.LocalByFormKeyString.Count);
        summary.AppendLine(progressVM.IsCancellationRequested
            ? $"FaceFinder batch aborted after {totalProcessed} of {totalNpcsExpected} NPCs."
            : $"FaceFinder batch complete for {totalNpcsExpected} NPCs.");
        summary.AppendLine();
        summary.AppendLine(CultureInfo.InvariantCulture, $"Mods matched on server: {modsResolvedCount}");
        summary.AppendLine(CultureInfo.InvariantCulture, $"Mods not on FaceFinder: {modsNotOnServerCount}");
        summary.AppendLine();
        summary.AppendLine(CultureInfo.InvariantCulture, $"Downloaded:          {downloadedCount}");
        summary.AppendLine(CultureInfo.InvariantCulture, $"Already cached:      {alreadyCachedCount}");
        if (availableCount > 0)
        {
            summary.AppendLine(CultureInfo.InvariantCulture, $"Available (not cached): {availableCount}");
        }
        summary.AppendLine(CultureInfo.InvariantCulture, $"Not on FaceFinder:   {notAvailableCount}");
        if (errorCount > 0)
        {
            summary.AppendLine(CultureInfo.InvariantCulture, $"Errors:              {errorCount}");
        }
        summary.AppendLine();
        summary.AppendLine(CultureInfo.InvariantCulture, $"Elapsed: {FormatElapsed(stopwatch.Elapsed)}");

        await _dialogs.ShowMessageAsync(summary.ToString(),
            progressVM.IsCancellationRequested ? "Download Aborted" : "Download Complete");
    }

    private static string FormatElapsed(TimeSpan elapsed)
    {
        if (elapsed.TotalHours >= 1)
        {
            return $"{(int)elapsed.TotalHours}h {elapsed.Minutes:D2}m {elapsed.Seconds:D2}s";
        }

        if (elapsed.TotalMinutes >= 1)
        {
            return $"{elapsed.Minutes}m {elapsed.Seconds:D2}s";
        }

        return $"{elapsed.Seconds}s";
    }

    private async Task DeleteAutoGeneratedMugshotsAsync()
    {
        if (!_lazyModListVM.IsValueCreated)
        {
            await _dialogs.ShowWarningAsync("Mod list has not been initialized yet.", "Cannot Delete Mugshots");
            return;
        }

        var modSettings = _lazyModListVM.Value.AllModSettings.ToList();
        if (modSettings.Count == 0)
        {
            await _dialogs.ShowMessageAsync("No mod settings found to process.", "No Mugshots");
            return;
        }

        // Create progress window
        var progressVM = new ProgressWindowViewModel
        {
            Title = "Scanning Mugshots",
            StatusMessage = SelectedMugshotSearchModePC == MugshotSearchMode.Fast
                ? "Checking cached generated mugshots..."
                : "Counting auto-generated mugshots...",
            IsIndeterminate = SelectedMugshotSearchModePC == MugshotSearchMode.Fast
        };

        IDisposable progressWindow = _windows.Show(progressVM);

        try
        {
            // Declare autoGenFiles outside the if/else to ensure it's always initialized
            var autoGenFiles = new List<string>();
            int autoGenCount = 0;

            if (SelectedMugshotSearchModePC == MugshotSearchMode.Fast)
            {
                // FAST MODE: Use cached list
                await Task.Run(() =>
                {
                    // Filter cached paths to only existing files
                    autoGenFiles = _model.GeneratedMugshotPaths
                        .Where(path => !string.IsNullOrWhiteSpace(path) && AppFiles.FileExists(path))
                        .ToList();

                    // Remove non-existent files from cache
                    var nonExistentFiles = _model.GeneratedMugshotPaths
                        .Where(path => !AppFiles.FileExists(path))
                        .ToList();

                    if (nonExistentFiles.Count > 0)
                    {
                        _uiThread.Invoke(() =>
                        {
                            foreach (string? file in nonExistentFiles)
                            {
                                _model.GeneratedMugshotPaths.Remove(file);
                            }
                            // Persist the cache pruning immediately so an
                            // abnormal exit doesn't leave stale-on-disk
                            // entries that no longer exist.
                            RequestThrottledSave();
                            Debug.WriteLine($"Removed {nonExistentFiles.Count} non-existent files from cache.");
                        });
                    }

                    autoGenCount = autoGenFiles.Count;
                });
            }
            else
            {
                // COMPREHENSIVE MODE: Scan all folders
                var allMugshotFolders = new List<(ModSettingViewModel modSetting, string folder)>();

                // Collect all folders
                foreach (ModSettingViewModel? modSetting in modSettings)
                {
                    if (progressVM.IsCancellationRequested)
                    {
                        progressWindow.Dispose();
                        return;
                    }

                    foreach (string mugshotFolder in modSetting.MugShotFolderPaths)
                    {
                        if (string.IsNullOrWhiteSpace(mugshotFolder) || !AppFiles.DirectoryExists(mugshotFolder))
                        {
                            continue;
                        }

                        allMugshotFolders.Add((modSetting, mugshotFolder));
                    }
                }

                if (allMugshotFolders.Count == 0)
                {
                    progressWindow.Dispose();
                    await _dialogs.ShowMessageAsync("No mugshot folders found to process.", "No Mugshots");
                    return;
                }

                // Scan for auto-generated files
                progressVM.IsIndeterminate = false;
                progressVM.ProgressMaximum = allMugshotFolders.Count;
                progressVM.StatusMessage = "Scanning for auto-generated mugshots...";

                int foldersScanned = 0;

                await Task.Run(() =>
                {
                    foreach ((ModSettingViewModel? modSetting, string? mugshotFolder) in allMugshotFolders)
                    {
                        if (progressVM.IsCancellationRequested)
                        {
                            return;
                        }

                        try
                        {
                            IEnumerable<string> pngFiles = AppFiles.EnumerateFiles(mugshotFolder, "*.png", SearchOption.AllDirectories);
                            foreach (string pngFile in pngFiles)
                            {
                                if (progressVM.IsCancellationRequested)
                                {
                                    return;
                                }

                                if (MugshotPngMetadata.TryRead(pngFile) != null)
                                {
                                    autoGenFiles.Add(pngFile);
                                    autoGenCount++;
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            Debug.WriteLine($"Error scanning folder '{mugshotFolder}': {ex.Message}");
                        }

                        foldersScanned++;
                        _uiThread.Invoke(() =>
                        {
                            progressVM.UpdateProgress(foldersScanned,
                                $"Scanning folders... Found {autoGenCount} auto-generated mugshots");
                        });
                    }
                });
            }

            if (progressVM.IsCancellationRequested)
            {
                progressWindow.Dispose();
                return;
            }

            if (autoGenCount == 0 || autoGenFiles.Count == 0)
            {
                progressWindow.Dispose();
                await _dialogs.ShowMessageAsync("No auto-generated mugshots found to delete.", "Nothing to Delete");
                return;
            }

            // Close progress window temporarily for confirmation dialog
            progressWindow.Dispose();

            // Group files by their containing folder for display
            var filesByFolder = autoGenFiles
                .GroupBy(file => Path.GetDirectoryName(file) ?? string.Empty)
                .OrderBy(g => g.Key)
                .ToDictionary(g => g.Key, g => g.OrderBy(f => Path.GetFileName(f)).ToList());

            // Build the detailed message
            var messageBuilder = new StringBuilder();
            messageBuilder.AppendLine(CultureInfo.InvariantCulture, $"Found {autoGenFiles.Count} auto-generated mugshot(s) in {filesByFolder.Count} folder(s).");
            messageBuilder.AppendLine();
            messageBuilder.AppendLine("This will permanently delete all auto-generated portrait images.");
            messageBuilder.AppendLine("Empty folders will also be removed.");
            messageBuilder.AppendLine();
            messageBuilder.AppendLine("Files to be deleted:");
            messageBuilder.AppendLine("═══════════════════════════════════════════════════════════");
            messageBuilder.AppendLine();

            foreach (KeyValuePair<string, List<string>> folderGroup in filesByFolder)
            {
                messageBuilder.AppendLine(CultureInfo.InvariantCulture, $"📁 {folderGroup.Key}");
                foreach (string? file in folderGroup.Value)
                {
                    messageBuilder.AppendLine(CultureInfo.InvariantCulture, $"   • {Path.GetFileName(file)}");
                }
                messageBuilder.AppendLine(); // Empty line between folders
            }

            messageBuilder.AppendLine("═══════════════════════════════════════════════════════════");
            messageBuilder.AppendLine();
            messageBuilder.AppendLine("Are you sure you want to continue?");

            // Confirm deletion with scrollable list
            if (!await _dialogs.ConfirmAsync(messageBuilder.ToString(), "Confirm Deletion"))
            {
                return;
            }

            // Reopen progress window for deletion
            progressVM = new ProgressWindowViewModel
            {
                Title = "Deleting Mugshots",
                StatusMessage = "Deleting auto-generated mugshots...",
                ProgressMaximum = autoGenFiles.Count,
                IsIndeterminate = false
            };

            progressWindow = _windows.Show(progressVM);

            // Perform deletion
            int deletedCount = 0;
            var emptyFoldersToRemove = new Dictionary<ModSettingViewModel, List<string>>();

            await Task.Run(() =>
            {
                foreach (string pngFile in autoGenFiles)
                {
                    if (progressVM.IsCancellationRequested)
                    {
                        return;
                    }

                    try
                    {
                        // Find which mod setting this file belongs to
                        ModSettingViewModel mugshotFolder = modSettings
                            .SelectMany(ms => ms.MugShotFolderPaths.Select(folder => (ms, folder)))
                            .FirstOrDefault(x => pngFile.StartsWith(x.folder, StringComparison.OrdinalIgnoreCase))
                            .ms;

                        AppFiles.DeleteFile(pngFile);
                        deletedCount++;

                        // Remove from cache + immediate throttled save so the
                        // entry doesn't survive the next session as a stale
                        // pointer to a now-deleted file.
                        _uiThread.Invoke(() =>
                        {
                            _model.GeneratedMugshotPaths.Remove(pngFile);
                            RequestThrottledSave();
                        });

                        // Clean up empty parent directories
                        if (mugshotFolder != null)
                        {
                            string? correspondingFolder = mugshotFolder.MugShotFolderPaths
                                .FirstOrDefault(f => pngFile.StartsWith(f, StringComparison.OrdinalIgnoreCase));

                            if (correspondingFolder != null)
                            {
                                string? parentDir = Path.GetDirectoryName(pngFile);
                                while (parentDir != null &&
                                       !parentDir.Equals(correspondingFolder, StringComparison.OrdinalIgnoreCase) &&
                                       AppFiles.DirectoryExists(parentDir) &&
                                       !AppFiles.EnumerateFileSystemEntries(parentDir).Any())
                                {
                                    try
                                    {
                                        AppFiles.DeleteDirectory(parentDir);
                                        Debug.WriteLine($"Deleted empty parent folder: {parentDir}");
                                        parentDir = Path.GetDirectoryName(parentDir);
                                    }
                                    catch (Exception deleteEx)
                                    {
                                        Debug.WriteLine($"Failed to delete empty parent folder '{parentDir}': {deleteEx.Message}");
                                        break;
                                    }
                                }

                                // Check if the root mugshot folder is now empty
                                if (AppFiles.DirectoryExists(correspondingFolder) &&
                                    !AppFiles.EnumerateFileSystemEntries(correspondingFolder).Any())
                                {
                                    try
                                    {
                                        AppFiles.DeleteDirectory(correspondingFolder, true);
                                        Debug.WriteLine($"Deleted empty mugshot folder: {correspondingFolder}");

                                        if (!emptyFoldersToRemove.TryGetValue(mugshotFolder, out List<string>? foldersForMugshot))
                                        {
                                            foldersForMugshot = new List<string>();
                                            emptyFoldersToRemove[mugshotFolder] = foldersForMugshot;
                                        }
                                        foldersForMugshot.Add(correspondingFolder);
                                    }
                                    catch (Exception deleteDirEx)
                                    {
                                        Debug.WriteLine($"Failed to delete empty folder '{correspondingFolder}': {deleteDirEx.Message}");
                                    }
                                }
                            }
                        }

                        _uiThread.Invoke(() =>
                        {
                            progressVM.UpdateProgress(deletedCount,
                                $"Deleted {deletedCount} of {autoGenFiles.Count} mugshots...");
                        });
                    }
                    catch (Exception deleteEx)
                    {
                        Debug.WriteLine($"Failed to delete file '{pngFile}': {deleteEx.Message}");
                        // Remove from cache even if delete failed (file doesn't exist)
                        _uiThread.Invoke(() =>
                        {
                            _model.GeneratedMugshotPaths.Remove(pngFile);
                            RequestThrottledSave();
                        });
                    }
                }
            });

            progressWindow.Dispose();

            if (progressVM.IsCancellationRequested)
            {
                await _dialogs.ShowMessageAsync($"Operation cancelled. Deleted {deletedCount} of {autoGenFiles.Count} auto-generated mugshots.",
                    "Deletion Cancelled");
            }
            else
            {
                // Update mod settings on the UI thread
                await _uiThread.InvokeAsync(() =>
                {
                    foreach (KeyValuePair<ModSettingViewModel, List<string>> kvp in emptyFoldersToRemove)
                    {
                        ModSettingViewModel modSetting = kvp.Key;
                        List<string> foldersToRemove = kvp.Value;

                        foreach (string folder in foldersToRemove)
                        {
                            if (modSetting.MugShotFolderPaths.Remove(folder))
                            {
                                Debug.WriteLine($"Removed folder '{folder}' from mod setting '{modSetting.DisplayName}'");
                            }
                        }

                        // Recalculate mugshot validity for the mod
                        _lazyModListVM.Value?.RecalculateMugshotValidity(modSetting);
                    }

                    // Refresh the NPC view if it's loaded
                    if (_lazyNpcSelectionBar.IsValueCreated)
                    {
                        _lazyNpcSelectionBar.Value.RefreshCurrentNpcAppearanceSources();
                    }
                });

                await _dialogs.ShowMessageAsync($"Successfully deleted {deletedCount} auto-generated mugshot(s).",
                    "Deletion Complete");
            }
        }
        catch (Exception ex)
        {
            progressWindow?.Dispose();
            await _dialogs.ShowExceptionAsync("An error occurred: ", ex);
        }
    }

    /// <summary>
    /// Rebuilds the Mod Import Settings list from the model. Public because ModsViewModel calls it after
    /// a Refresh All: that path mutates the cache without going through this VM, so the projection
    /// built here would otherwise keep showing the pre-refresh entries.
    /// </summary>
    public void RefreshNonAppearanceMods()
    {
        CachedNonAppearanceMods = new ObservableCollection<CachedNonAppearanceModEntry>(
            _model.CachedNonAppearanceMods
                .OrderBy(kvp => Path.GetFileName(kvp.Key) ?? kvp.Key, StringComparer.OrdinalIgnoreCase)
                .Select(kvp => new CachedNonAppearanceModEntry(
                    kvp.Key,
                    kvp.Value,
                    _model.CachedMissingMasterMods.TryGetValue(kvp.Key, out List<string>? missing) ? missing : null)));
        ApplyNonAppearanceFilter();
        UpdateHasMissingMasterMods();
    }

    private void UpdateHasMissingMasterMods()
    {
        HasMissingMasterMods = CachedNonAppearanceMods?.Any(e => e.IsMissingMasters) ?? false;
    }

    /// <summary>
    /// Clears and repopulates the filtered list based on the current filter text.
    /// </summary>
    private void ApplyNonAppearanceFilter()
    {
        if (CachedNonAppearanceMods == null)
        {
            return;
        }

        FilteredNonAppearanceMods.Clear();

        string filter = NonAppearanceModFilterText;
        ObservableCollection<CachedNonAppearanceModEntry> sourceList = CachedNonAppearanceMods;

        IEnumerable<CachedNonAppearanceModEntry> itemsToDisplay;

        if (string.IsNullOrWhiteSpace(filter))
        {
            itemsToDisplay = sourceList;
        }
        else
        {
            // Filter is applied to the Path
            itemsToDisplay = sourceList.Where(entry =>
                (Path.GetFileName(entry.Path) ?? entry.Path).Contains(filter, StringComparison.OrdinalIgnoreCase));
        }

        foreach (CachedNonAppearanceModEntry item in itemsToDisplay)
        {
            FilteredNonAppearanceMods.Add(item);
        }
    }

    // ---- Per-NPC logging list (Settings > Logging) ----

    /// <summary>The user's selected NPCs, sourced from the main NPC menu so the
    /// rows carry the same display string / search fields. Empty until the NPC
    /// menu has been populated.</summary>
    private IEnumerable<NpcsMenuSelectionViewModel> GetLoggableNpcSource()
    {
        NpcSelectionBarViewModel bar = _lazyNpcSelectionBar.Value;
        List<NpcsMenuSelectionViewModel>? all = bar?.AllNpcs;
        if (all == null)
        {
            return Enumerable.Empty<NpcsMenuSelectionViewModel>();
        }

        return all.Where(n => _consistencyProvider.DoesNpcHaveSelection(n.NpcFormKey));
    }

    private LoggedNpcViewModel BuildLoggedNpc(FormKey formKey)
    {
        NpcsMenuSelectionViewModel? match = _lazyNpcSelectionBar.Value?.AllNpcs?.FirstOrDefault(n => n.NpcFormKey.Equals(formKey));
        if (match != null)
        {
            return new LoggedNpcViewModel(formKey, match.DisplayName, match.NpcName, match.NpcEditorId);
        }
        // Selected NPC not present in the menu (e.g. no longer in the load order):
        // fall back to a FormKey-only row so it can still be seen and removed.
        return new LoggedNpcViewModel(formKey, formKey.ToString(), string.Empty, string.Empty);
    }

    private void LoadLoggedNpcsFromModel()
    {
        LoggedNpcs.Clear();
        foreach (LoggedNpcViewModel? loggedNpc in (_model.NpcsToLog ?? new List<FormKey>())
                 .Select(BuildLoggedNpc)
                 .OrderBy(n => n.DisplayName, StringComparer.OrdinalIgnoreCase))
        {
            LoggedNpcs.Add(loggedNpc);
        }
        UpdateNpcLogSearchResults();
    }

    private void UpdateNpcLogSearchResults()
    {
        NpcLogSearchResults.Clear();

        string? text = NpcLogSearchText?.Trim();
        if (string.IsNullOrWhiteSpace(text))
        {
            HasNpcLogSearchResults = false;
            return;
        }

        var already = LoggedNpcs.Select(l => l.NpcFormKey).ToHashSet();

        var matches = GetLoggableNpcSource()
            .Where(n => !already.Contains(n.NpcFormKey))
            .Where(n =>
                (n.DisplayName?.Contains(text, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (n.NpcName?.Contains(text, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (n.NpcEditorId?.Contains(text, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (n.NpcFormKeyString?.Contains(text, StringComparison.OrdinalIgnoreCase) ?? false))
            .OrderBy(n => n.DisplayName, StringComparer.OrdinalIgnoreCase)
            .Take(50)
            .Select(n => new LoggedNpcViewModel(n.NpcFormKey, n.DisplayName, n.NpcName, n.NpcEditorId))
            .ToList();

        foreach (LoggedNpcViewModel? m in matches)
        {
            NpcLogSearchResults.Add(m);
        }

        HasNpcLogSearchResults = NpcLogSearchResults.Count > 0;
    }

    private void AddNpcToLog(LoggedNpcViewModel npc)
    {
        if (npc == null || npc.NpcFormKey.IsNull)
        {
            return;
        }

        if (LoggedNpcs.Any(l => l.NpcFormKey.Equals(npc.NpcFormKey)))
        {
            return;
        }

        // Insert in sorted position to match the search/menu ordering.
        int insertIndex = 0;
        while (insertIndex < LoggedNpcs.Count &&
               string.Compare(LoggedNpcs[insertIndex].DisplayName, npc.DisplayName, StringComparison.OrdinalIgnoreCase) < 0)
        {
            insertIndex++;
        }
        LoggedNpcs.Insert(insertIndex, npc);

        if (_model.NpcsToLog == null)
        {
            _model.NpcsToLog = new List<FormKey>();
        }

        if (!_model.NpcsToLog.Contains(npc.NpcFormKey))
        {
            _model.NpcsToLog.Add(npc.NpcFormKey);
        }

        NpcLogSearchText = string.Empty; // collapses the match dropdown
        UpdateNpcLogSearchResults();
        RequestThrottledSave();
    }

    private void RemoveNpcFromLog(LoggedNpcViewModel npc)
    {
        if (npc == null)
        {
            return;
        }

        LoggedNpcViewModel? existing = LoggedNpcs.FirstOrDefault(l => l.NpcFormKey.Equals(npc.NpcFormKey));
        if (existing != null)
        {
            LoggedNpcs.Remove(existing);
        }

        _model.NpcsToLog?.RemoveAll(fk => fk.Equals(npc.NpcFormKey));

        UpdateNpcLogSearchResults(); // removed NPC may re-appear as a match
        RequestThrottledSave();
    }

    private async Task AddIgnoredModAsync()
    {
        IReadOnlyList<string> folders = await _filePicker.PickFoldersAsync(
            "Select folder(s) to ignore during mod import", GetSafeInitialDirectory(ModsFolder));
        if (folders.Count == 0)
        {
            return;
        }

        ModsViewModel modsVm = _lazyModListVM.Value;

        foreach (string folderPath in folders)
        {
            if (string.IsNullOrWhiteSpace(folderPath) || !AppFiles.DirectoryExists(folderPath))
            {
                continue;
            }

            // Skip if already ignored
            if (!_model.IgnoredMods.Add(folderPath))
            {
                continue;
            }

            // Insert in sorted position
            string folderName = Path.GetFileName(folderPath) ?? folderPath;
            int insertIndex = 0;
            for (int i = 0; i < IgnoredMods.Count; i++)
            {
                string existingName = Path.GetFileName(IgnoredMods[i]) ?? IgnoredMods[i];
                if (string.Compare(folderName, existingName, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    break;
                }

                insertIndex = i + 1;
            }
            IgnoredMods.Insert(insertIndex, folderPath);

            // Remove any existing ModSettingViewModel that correspond to this folder
            var matchingModSettings = modsVm.AllModSettings
                .Where(ms => ms.CorrespondingFolderPaths.Contains(folderPath, StringComparer.OrdinalIgnoreCase))
                .ToList();
            foreach (ModSettingViewModel? modSetting in matchingModSettings)
            {
                modsVm.RemoveModSetting(modSetting);
            }
        }

        ApplyIgnoredModFilter();
    }

    private void ApplyIgnoredModFilter()
    {
        FilteredIgnoredMods.Clear();

        string filter = IgnoredModFilterText;

        IEnumerable<string> itemsToDisplay;

        if (string.IsNullOrWhiteSpace(filter))
        {
            itemsToDisplay = IgnoredMods;
        }
        else
        {
            itemsToDisplay = IgnoredMods.Where(path =>
                (Path.GetFileName(path) ?? path).Contains(filter, StringComparison.OrdinalIgnoreCase));
        }

        foreach (string item in itemsToDisplay)
        {
            FilteredIgnoredMods.Add(item);
        }
    }

    private async Task RescanCachedModAsync(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !AppFiles.DirectoryExists(path))
        {
            await _dialogs.ShowWarningAsync($"The path '{path}' no longer exists and cannot be scanned.",
                "Path Not Found");
            return;
        }

        ModsViewModel modsVM = _lazyModListVM.Value;

        // Deconstruct the result to get the reason
        (bool wasReimported, string? failureReason) = await modsVM.RescanSingleModFolderAsync(path);

        if (wasReimported)
        {
            _model.CachedNonAppearanceMods.Remove(path);
            _model.CachedMissingMasterMods.Remove(path);

            CachedNonAppearanceModEntry? itemToRemove = CachedNonAppearanceMods.FirstOrDefault(e => e.Path == path);
            if (itemToRemove != null)
            {
                CachedNonAppearanceMods.Remove(itemToRemove);

                // Also remove from the filtered list bound to the UI
                FilteredNonAppearanceMods.Remove(itemToRemove);
            }

            UpdateHasMissingMasterMods();

            await _dialogs.ShowMessageAsync(
                $"Successfully re-imported '{Path.GetFileName(path)}' as an appearance mod. You can now find it in the Mods menu.",
                "Re-Scan Successful");
        }
        else
        {
            // Now includes the specific failure reason (e.g., "No FaceGen files found")
            await _dialogs.ShowMessageAsync(
                $"The mod at '{Path.GetFileName(path)}' is still not recognized as an appearance mod.\nReason: {failureReason}",
                "Re-Scan Failed");
        }
    }

    public string GetStatusReport()
    {
        var sb = new StringBuilder();

        sb.AppendLine("Mods Folder: " + ModsFolder);
        sb.AppendLine("Mugshots Folder: " + MugshotsFolder);
        sb.AppendLine("Patching Mode: " + SelectedPatchingMode);
        sb.AppendLine("Output Directory: " + OutputDirectory);
        sb.AppendLine("Output Name: " + TargetPluginName);
        sb.AppendLine("Default Override Handling: " + SelectedRecordOverrideHandlingMode);
        sb.AppendLine("Output Backend: " + SelectedOutputBackend +
                      (SelectedOutputBackend == OutputBackend.Recast ? $" ({SelectedRecastMode})" : ""));
        sb.AppendLine("AutoEslIfy: " + AutoEslIfy);
        sb.AppendLine("AutoSplitOutput: " + AutoSplitOutput);
        return sb.ToString();
    }

    private void UpdateDefaultOverrideControls()
    {
        // The entire row is visible when mode is not Ignore
        IsDefaultOverrideHandlingControlsVisible = SelectedRecordOverrideHandlingMode != RecordOverrideHandlingMode.Ignore;
        // Max Nested is visible only if mode is not Ignore AND "Include All" is not checked
        IsDefaultMaxNestedIntervalDepthVisible = SelectedRecordOverrideHandlingMode != RecordOverrideHandlingMode.Ignore && !DefaultIncludeAllOverrides;
    }

    public void Dispose()
    {
        _disposables.Dispose();
        GC.SuppressFinalize(this);
    }
}
