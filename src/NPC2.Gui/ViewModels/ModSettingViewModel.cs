using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Diagnostics; // For Debug.WriteLine
using System.IO;
using System.Reactive;
using System.Reactive.Disposables;
using System.Reactive.Disposables.Fluent;
using System.Reactive.Linq; // Needed for Select and ObservableAsPropertyHelper
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Forms; // For FolderBrowserDialog
using DynamicData;
using GongSolutions.Wpf.DragDrop;
using Mutagen.Bethesda;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Plugins.Cache;
using Mutagen.Bethesda.Plugins.Order;
using Mutagen.Bethesda.Skyrim;
using Mutagen.Bethesda.Strings;
using NPC2.Core.Models;
using NPC2.Core.Services;
using NPC2.Gui.Services;
using NPC2.Gui.Views;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using DragDrop = GongSolutions.Wpf.DragDrop.DragDrop;
using IDropTarget = GongSolutions.Wpf.DragDrop.IDropTarget;

namespace NPC2.Gui.ViewModels;

/// <summary>
/// Enum to specify the type of path being modified for merge checks.
/// </summary>
public enum PathType
{
    MugshotFolder,
    ModFolder
}

[DebuggerDisplay("{DisplayName}")]
public class ModSettingViewModel : ReactiveObject, IDisposable, IDropTarget
{
    public void Dispose()
    {
        _disposables.Dispose();
    }

    private readonly CompositeDisposable _disposables = new CompositeDisposable();

    // --- Factory Delegates ---
    public delegate ModSettingViewModel FromModelFactory(ModSetting model, ModsViewModel parentVm);

    public delegate ModSettingViewModel FromMugshotPathFactory(string displayName, string mugshotPath, ModsViewModel parentVm);

    public delegate ModSettingViewModel FromModFolderFactory(string modFolderPath, IEnumerable<ModKey>? plugins,
        ModsViewModel parentVm);

    // --- Properties ---
    [Reactive] public string DisplayName { get; set; } = string.Empty;
    [Reactive] public ObservableCollection<string> MugShotFolderPaths { get; private set; } = new();
    [Reactive] public ObservableCollection<ModKey> CorrespondingModKeys { get; private set; } = new();
    [Reactive] public HashSet<ModKey> ResourceOnlyModKeys { get; set; } = new();

    // Sparse per-plugin merge-in overrides set from the Set Resource-Only Plugins dialog.
    // Absent = follow the live default in MergeEligibility. See Models.ModSetting.
    [Reactive] public Dictionary<ModKey, bool> PluginMergeInOverrides { get; set; } = new();

    [Reactive] public ObservableCollection<string> CorrespondingFolderPaths { get; private set; } = new();

    /// <summary>
    /// Paths within <see cref="CorrespondingFolderPaths"/> that a Refresh must not drop. See
    /// <see cref="ModSetting.LockedFolderPaths"/> for the rationale and
    /// <see cref="Services.LockedFolderOrdering"/> for how position is preserved across a rebuild.
    /// </summary>
    [Reactive] public ObservableCollection<string> LockedFolderPaths { get; private set; } = new();

    /// <summary>
    /// Bumped on every lock change. The per-folder lock button in ModsView binds a string item to a
    /// lock state held on this VM, which no per-item binding can observe on its own; including this
    /// counter in that MultiBinding is what makes the icons re-evaluate when a lock is toggled.
    /// </summary>
    [Reactive] public int LockedFolderRevision { get; private set; }

    [Reactive] public bool MergeInDependencyRecords { get; set; } = true;
    [Reactive] public bool MergeInDependencyRecordsVisible { get; set; } = true;
    [Reactive] public bool IncludeOutfits { get; set; } = false;
    [Reactive] public bool CopyAssets { get; set; } = true;

    // Base-game-overwrite protection (see Models.ModSetting for semantics). The checkbox is
    // only shown when the import/refresh scan found colliding asset paths in this mod.
    [Reactive] public bool OverwriteBaseGameAssets { get; set; } = false;
    [Reactive] public bool HasBaseGameAssetPaths { get; set; } = false;
    [Reactive] public int BaseGameAssetPathCount { get; set; } = 0;
    [ObservableAsProperty] public string OverwriteBaseGameAssetsToolTip { get; }

    [Reactive] public string MergeInToolTip { get; set; } = ModSetting.DefaultMergeInTooltip;
    [Reactive] public bool HasAlteredMergeLogic { get; set; } = false;
    [Reactive] public bool HandleInjectedRecords { get; set; } = false;
    [Reactive] public bool HasAlteredHandleInjectedRecordsLogic { get; set; } = false;
    [Reactive] public string HandleInjectedOverridesToolTip { get; set; } = ModSetting.DefaultRecordInjectionToolTip;

    [Reactive] public RecordOverrideHandlingMode? OverrideRecordOverrideHandlingMode { get; set; }
    [Reactive] public bool IsOverrideHandlingControlsVisible { get; set; }
    [Reactive] public ObservableCollection<string> Keywords { get; set; } = new();
    private const string DefaultKeywordsToolTip = "Add Keyword records that will be applied to all NPCs receiving appearances from this mod.";
    [ObservableAsProperty] public string KeywordsToolTip { get; }

    public IEnumerable<KeyValuePair<RecordOverrideHandlingMode?, string>> RecordOverrideHandlingModes { get; }
        = new[]
            {
                new KeyValuePair<RecordOverrideHandlingMode?, string>(null, "Default")
            }
            .Concat(Enum.GetValues(typeof(RecordOverrideHandlingMode))
                .Cast<RecordOverrideHandlingMode>()
                .Select(e =>
                    new KeyValuePair<RecordOverrideHandlingMode?, string>(e, e.ToString())
                ));

    // SelectedItem bridge for the dropdown (see the sync subscriptions in the
    // constructor). WPF's SelectedValue/SelectedValuePath matching cannot
    // ESTABLISH a selection when the bound value is null (the "Default"
    // entry's Key), so any mod whose persisted mode was null rendered a blank
    // ComboBox on every launch — interactive clicks set SelectedItem directly,
    // which masked the bug until the next load. Binding SelectedItem to the
    // actual KeyValuePair (struct, structural equality) displays the null-keyed
    // entry correctly; OverrideRecordOverrideHandlingMode stays the persisted
    // source of truth.
    [Reactive] public KeyValuePair<RecordOverrideHandlingMode?, string> SelectedRecordOverrideHandlingItem { get; set; }

    [Reactive] public int MaxNestedIntervalDepth { get; set; } = 2;
    [Reactive] public bool IsMaxNestedIntervalDepthVisible { get; set; }
    [Reactive] public bool IncludeAllOverrides { get; set; } = false;

    // Which NPC fields the override search may start from for this mod. Null = follow the global
    // default, which is how a mod the user never opened the dialog for keeps tracking it.
    [Reactive] public HashSet<NpcRootField>? OverrideTraversalRoots { get; set; }

    /// <summary>Button caption, e.g. "Override Roots (8/31)" — surfaces a non-default selection
    /// without making the user open the dialog to discover it.</summary>
    [ObservableAsProperty] public string OverrideTraversalRootsSummary { get; }

    // Wig/antler detection + per-mod handling modes (see Models.ModSetting /
    // Models.WigHandlingMode / Models.AntlerHandlingMode). Each dropdown is shown
    // only when the analysis scan found that class AND wig/antler handling is
    // active for the current output mode (Create-and-Patch or SkyPatcher). Wigs
    // and antlers are controlled independently.
    public HashSet<FormKey> DetectedWigArmors { get; set; } = new();
    public HashSet<FormKey> DetectedWigArmatures { get; set; } = new();
    public HashSet<FormKey> DetectedAntlerArmors { get; set; } = new();
    public HashSet<FormKey> DetectedAntlerArmatures { get; set; } = new();
    public HashSet<FormKey> DetectedAntlerHeadParts { get; set; } = new();
    /// <summary>Per-NPC wig-source association map from the analysis scan —
    /// see <see cref="ModSetting.NpcWigSources"/>.</summary>
    public Dictionary<FormKey, List<NpcWigSource>> NpcWigSources { get; set; } = new();
    [Reactive] public bool HasWigArmors { get; set; }
    /// <summary>Wig-class gate: scan detections (outfit ARMOs or WNAM hair
    /// ARMAs) or manual designations. Recomputed by <see cref="RecomputeHasWigs"/>.</summary>
    [Reactive] public bool HasWigs { get; set; }
    [Reactive] public bool HasAntlers { get; set; }
    [Reactive] public WigHandlingMode? OverrideWigHandlingMode { get; set; }
    [Reactive] public AntlerHandlingMode? OverrideAntlerHandlingMode { get; set; }

    /// <summary>Per-mod override of the global Converted Wig Hair Color setting
    /// (null = Default). Only meaningful under Convert To Headparts, but shown
    /// alongside the wig dropdown whenever <see cref="HasWigs"/>.</summary>
    [Reactive] public WigHairTintMode? OverrideWigHairTintMode { get; set; }
    [Reactive] public bool IsWigHandlingVisible { get; set; }
    [Reactive] public bool IsAntlerHandlingVisible { get; set; }

    /// <summary>Per-mod override of the global Templated NPCs setting
    /// (Settings.TemplateHandlingMode; null = Default). Shown only when the
    /// analysis scan found Traits-templated NPCs in this mod
    /// (<see cref="HasTemplatedNpcs"/>). Unlike the wig/antler dropdowns there
    /// is no output-mode gate — the mode applies to record and SkyPatcher
    /// output alike, in either PatchingMode.</summary>
    [Reactive] public TemplateHandlingMode? OverrideTemplateHandlingMode { get; set; }

    /// <summary>Templated-NPC gate: any scan-recorded Template notification.
    /// Recomputed by <see cref="RecomputeHasTemplatedNpcs"/>.</summary>
    [Reactive] public bool HasTemplatedNpcs { get; set; }

    // Friendly names in display order (None last; see HandlingModeDisplay), with
    // the null-keyed "Default" entry first — matching the global Settings
    // dropdowns so both menus read identically.
    public IEnumerable<KeyValuePair<WigHandlingMode?, string>> WigHandlingModes { get; }
        = new[]
            {
                new KeyValuePair<WigHandlingMode?, string>(null, "Default")
            }
            .Concat(HandlingModeDisplay.WigModesInDisplayOrder
                .Select(e =>
                    new KeyValuePair<WigHandlingMode?, string>(e, HandlingModeDisplay.ToDisplayString(e))
                ));

    public IEnumerable<KeyValuePair<WigHairTintMode?, string>> WigHairTintModes { get; }
        = new[]
            {
                new KeyValuePair<WigHairTintMode?, string>(null, "Default")
            }
            .Concat(HandlingModeDisplay.WigHairTintModesInDisplayOrder
                .Select(e =>
                    new KeyValuePair<WigHairTintMode?, string>(e, HandlingModeDisplay.ToDisplayString(e))
                ));

    public IEnumerable<KeyValuePair<AntlerHandlingMode?, string>> AntlerHandlingModes { get; }
        = new[]
            {
                new KeyValuePair<AntlerHandlingMode?, string>(null, "Default")
            }
            .Concat(HandlingModeDisplay.AntlerModesInDisplayOrder
                .Select(e =>
                    new KeyValuePair<AntlerHandlingMode?, string>(e, HandlingModeDisplay.ToDisplayString(e))
                ));

    public IEnumerable<KeyValuePair<TemplateHandlingMode?, string>> TemplateHandlingModes { get; }
        = new[]
            {
                new KeyValuePair<TemplateHandlingMode?, string>(null, "Default")
            }
            .Concat(HandlingModeDisplay.TemplateModesInDisplayOrder
                .Select(e =>
                    new KeyValuePair<TemplateHandlingMode?, string>(e, HandlingModeDisplay.ToDisplayString(e))
                ));

    // SelectedItem bridges — same null-key display fix as
    // SelectedRecordOverrideHandlingItem (null = "Default" is these dropdowns'
    // normal state, so without the bridge they rendered blank for every mod).
    [Reactive] public KeyValuePair<WigHandlingMode?, string> SelectedWigHandlingItem { get; set; }
    [Reactive] public KeyValuePair<WigHairTintMode?, string> SelectedWigHairTintItem { get; set; }
    [Reactive] public KeyValuePair<AntlerHandlingMode?, string> SelectedAntlerHandlingItem { get; set; }
    [Reactive] public KeyValuePair<TemplateHandlingMode?, string> SelectedTemplateHandlingItem { get; set; }

    public HashSet<string> NpcNames { get; set; } = new();
    public HashSet<string> NpcEditorIDs { get; set; } = new();
    public HashSet<FormKey> NpcFormKeys { get; set; } = new();
    public Dictionary<FormKey, string> NpcFormKeysToDisplayName { get; set; } = new();

    /// <summary>
    /// ModKeys of NPCs that this mod replaces at runtime through a SkyPatcher ini (the "target"
    /// NPC in <c>filterByNpcs=...</c>) or a Recast patch (the <c>target</c> of a face entry).
    /// Populated during AnalyzeModSettingsAsync by <see cref="GetReplacerTargetModKeysAsync"/>.
    /// Used by <see cref="ModsViewModel.FindAndAddMissingMasters"/> to treat the foundation plugin as an
    /// effective NPC source so the cleanup pass doesn't re-attach the foundation folder for
    /// runtime replacers (e.g. <c>t_Amalee_Replacer.esp</c> → <c>3DNPC.esp</c>).
    ///
    /// Intentionally NOT persisted: it's only consulted by the cleanup pass that runs
    /// inside the same <c>PopulateModSettingsAsync</c> call that populates it. On
    /// subsequent launches the persisted folder list is already correct, so an empty
    /// transient set is fine.
    /// </summary>
    public HashSet<ModKey> ReplacerTargetModKeys { get; set; } = new();

    public Dictionary<FormKey, List<ModKey>> AvailablePluginsForNpcs { get; set; } =
        new(); // tracks which plugins contain which Npc entry

    public Dictionary<FormKey, (NpcIssueType IssueType, string IssueMessage, FormKey? ReferencedFormKey)>
        NpcFormKeysToNotifications
            = new();
    // tracks any notifications the user should be alerted to for the given Npc

    // New Property: Maps NPC FormKey to the ModKey from which it should inherit data,
    // specifically for NPCs appearing in multiple plugins within this ModSetting.
    // This is loaded from and saved to Models.ModSetting.
    public Dictionary<FormKey, ModKey> NpcPluginDisambiguation { get; set; }

    // Stores FormKeys of NPCs found in multiple plugins within this setting (Error State)
    public HashSet<FormKey> AmbiguousNpcFormKeys { get; private set; } = new();
    [Reactive] public int NpcCount { get; private set; }
    public ModStateSnapshot? LastKnownState { get; set; } // hang on to DTO for serialization

    private readonly SkyrimRelease _skyrimRelease;
    private readonly EnvironmentStateProvider _environmentStateProvider;
    private readonly Auxilliary _aux;
    private readonly BsaHandler _bsaHandler;
    private readonly PluginProvider _pluginProvider;
    private readonly RecordHandler _recordHandler;
    private readonly Lazy<SettingsViewModel> _lazySettingsVm;

    [Reactive] public bool IsRefreshing { get; set; } = false;

    // Flag indicating if this VM was created dynamically only from a Mugshot folder
    // and wasn't loaded from the persisted ModSettings.
    public bool IsMugshotOnlyEntry { get; set; } = false;

    // Flag indicating if this VM was created from a facegen-only Mod folder (in which case only NPCs with facegen
    // rather than all NPCs in the corresponding plugins should be displayed.
    // [Reactive] because it is assigned after construction (model load, folder scan, refresh) and
    // MergeInDependencyRecordsVisible is derived from it via a WhenAnyValue subscription.
    [Reactive] public bool IsFaceGenOnlyEntry { get; set; } = false;

    public HashSet<FormKey> FaceGenOnlyNpcFormKeys { get; set; } =
        new(); // NPCs contained in the given FaceGen-only mod

    // Flag indicating if this VM was created automatically from base game or creation club (in which case its data
    // folder path should remain unset.
    public bool IsAutoGenerated { get; set; } = false;

    // Helper properties derived from other reactive properties for UI Styling/Logic
    [ObservableAsProperty]
    public bool HasMugshotPathAssigned { get; } // True if MugShotFolderPath is not null/whitespace

    [ObservableAsProperty] public bool HasModPathsAssigned { get; } // True if CorrespondingFolderPaths has items

    // Calculated property for displaying the ModKey suffix in the UI
    private readonly ObservableAsPropertyHelper<string> _modKeyDisplaySuffix;
    public string ModKeyDisplaySuffix => _modKeyDisplaySuffix.Value;

    // Calculated property for displaying whether or not the contained plugins have an override
    private readonly HashSet<ModKey> _pluginsWithOverrideRecords = new();
    public bool HasPluginWithOverrideRecords => _pluginsWithOverrideRecords.Any();

    // HasValidMugshots now indicates if *actual* mugshots are present.
    // If false, but MugShotFolderPath is assigned (or even if not),
    // the mod is still "clickable" to show placeholders.
    [Reactive] public bool HasValidMugshots { get; set; }

    private readonly ObservableAsPropertyHelper<bool> _canUnlinkMugshots;

    public bool CanUnlinkMugshots => _canUnlinkMugshots.Value;

    // Reactive property to control Delete button visibility ***
    [ObservableAsProperty] public bool CanDelete { get; }

    // Property control if additional expensive checks are performed the first time a mod is discovered
    public bool IsNewlyCreated { get; set; } = false;

    // Populated by ModsViewModel.FindAndAddMissingMasters when a master listed in a plugin
    // header could not be located in any mod folder. Read by
    // PruneEmptyNewlyCreatedAppearanceMods to encode the "missing master" reason
    // in Settings.CachedMissingMasterMods. Not persisted -- recomputed on every scan.
    public List<string> UnresolvedMastersAtScan { get; set; } = new();

    // --- Commands ---
    public ReactiveCommand<Unit, Unit> AddFolderPathCommand { get; }
    public ReactiveCommand<string, Unit> BrowseFolderPathCommand { get; }
    public ReactiveCommand<string, Unit> RemoveFolderPathCommand { get; }
    public ReactiveCommand<string, Unit> ToggleFolderLockCommand { get; }
    public ReactiveCommand<Unit, Unit> AddMugshotFolderPathCommand { get; }
    public ReactiveCommand<string, Unit> BrowseMugshotFolderPathCommand { get; }
    public ReactiveCommand<string, Unit> RemoveMugshotFolderPathCommand { get; }
    public ReactiveCommand<Unit, Unit> UnlinkMugshotDataCommand { get; }
    public ReactiveCommand<Unit, Unit> SetResourcePluginsCommand { get; }
    public ReactiveCommand<Unit, Unit> SetOverrideTraversalRootsCommand { get; }
    public ReactiveCommand<Unit, Unit> SetKeywordsCommand { get; }
    public ReactiveCommand<Unit, Unit> DeleteCommand { get; }
    public ReactiveCommand<Unit, Unit> RefreshCommand { get; }

    // --- Private Fields ---
    private readonly ModsViewModel _parentVm; // Reference to the parent VM (ModsViewModel)
    private readonly bool _isLoadingFromModel = false;

    // --- Block reactive notifications if performing batch action
    public bool IsPerformingBatchAction { get; set; } = false;

    // --- Constructors ---

    /// <summary>
    /// Constructor used when loading from an existing Models.ModSetting.
    /// Called by FromModelFactory.
    /// </summary>
    public ModSettingViewModel(ModSetting model, ModsViewModel parentVm, Auxilliary aux, BsaHandler bsaHandler,
        PluginProvider pluginProvider, RecordHandler recordHandler, Lazy<SettingsViewModel> lazySettingsVm)
        : this(model.DisplayName, parentVm, aux, bsaHandler, pluginProvider, recordHandler, lazySettingsVm, isMugshotOnly: false,
            correspondingFolderPaths: model.CorrespondingFolderPaths,
            correspondingModKeys: model.CorrespondingModKeys)
    {
        _isLoadingFromModel = true;
        // Properties specific to loading existing model
        IsAutoGenerated = model.IsAutoGenerated; // make sure this loads first
        ResourceOnlyModKeys = new HashSet<ModKey>(model.ResourceOnlyModKeys ?? new HashSet<ModKey>());
        PluginMergeInOverrides =
            new Dictionary<ModKey, bool>(model.PluginMergeInOverrides ?? new Dictionary<ModKey, bool>());
        MugShotFolderPaths = new ObservableCollection<string>(model.MugShotFolderPaths);
        LockedFolderPaths = new ObservableCollection<string>(
            (model.LockedFolderPaths ?? new List<string>()).Distinct(StringComparer.OrdinalIgnoreCase));
        NpcPluginDisambiguation =
            new Dictionary<FormKey, ModKey>(model.NpcPluginDisambiguation ?? new Dictionary<FormKey, ModKey>());
        MergeInDependencyRecords = model.MergeInDependencyRecords;
        HasAlteredHandleInjectedRecordsLogic = model.HasAlteredHandleInjectedRecordsLogic;
        IncludeOutfits = model.IncludeOutfits;
        CopyAssets = model.CopyAssets;
        OverwriteBaseGameAssets = model.OverwriteBaseGameAssets;
        HasBaseGameAssetPaths = model.HasBaseGameAssetPaths;
        BaseGameAssetPathCount = model.BaseGameAssetPathCount;
        MergeInToolTip = model.MergeInToolTip;
        HandleInjectedRecords = model.HandleInjectedRecords;
        HasAlteredHandleInjectedRecordsLogic = model.HasAlteredHandleInjectedRecordsLogic;
        HandleInjectedOverridesToolTip = model.HandleInjectedOverridesToolTip;
        OverrideRecordOverrideHandlingMode = model.ModRecordOverrideHandlingMode;
        IncludeAllOverrides = model.IncludeAllOverrides;
        MaxNestedIntervalDepth = model.MaxNestedIntervalDepth;
        OverrideTraversalRoots = model.OverrideTraversalRoots == null ? null : new HashSet<NpcRootField>(model.OverrideTraversalRoots);
        DetectedWigArmors = new HashSet<FormKey>(model.DetectedWigArmors ?? new HashSet<FormKey>());
        DetectedWigArmatures = new HashSet<FormKey>(model.DetectedWigArmatures ?? new HashSet<FormKey>());
        DetectedAntlerArmors = new HashSet<FormKey>(model.DetectedAntlerArmors ?? new HashSet<FormKey>());
        DetectedAntlerArmatures = new HashSet<FormKey>(model.DetectedAntlerArmatures ?? new HashSet<FormKey>());
        DetectedAntlerHeadParts = new HashSet<FormKey>(model.DetectedAntlerHeadParts ?? new HashSet<FormKey>());
        NpcWigSources = new Dictionary<FormKey, List<NpcWigSource>>(
            model.NpcWigSources ?? new Dictionary<FormKey, List<NpcWigSource>>());
        HasWigArmors = DetectedWigArmors.Count > 0;
        RecomputeHasWigs();
        RecomputeHasAntlers();
        OverrideWigHandlingMode = model.ModWigHandlingMode;
        OverrideAntlerHandlingMode = model.ModAntlerHandlingMode;
        OverrideWigHairTintMode = model.ModWigHairTintMode;
        OverrideTemplateHandlingMode = model.ModTemplateHandlingMode;
        // AvailablePluginsForNpcs should be re-calculated on load.
        // IsMugshotOnlyEntry is set to false via chaining
        IsFaceGenOnlyEntry = model.IsFaceGenOnlyEntry;
        FaceGenOnlyNpcFormKeys = new(model.FaceGenOnlyNpcFormKeys);

        _pluginsWithOverrideRecords = model.PluginsWithOverrideRecords;
        HasAlteredMergeLogic = model.HasAlteredMergeLogic;
        LastKnownState = model.LastKnownState;

        NpcFormKeys = new HashSet<FormKey>(model.NpcFormKeys);
        NpcFormKeysToDisplayName = new Dictionary<FormKey, string>(model.NpcFormKeysToDisplayName);
        AvailablePluginsForNpcs = new Dictionary<FormKey, List<ModKey>>(model.AvailablePluginsForNpcs);
        AmbiguousNpcFormKeys = new HashSet<FormKey>(model.AmbiguousNpcFormKeys);
        NpcFormKeysToNotifications = new(model.NpcFormKeysToNotifications);
        RecomputeHasTemplatedNpcs();
        Keywords = new ObservableCollection<string>(model.Keywords ?? new HashSet<string>());
        _isLoadingFromModel = false;
    }

    /// <summary>
    /// Constructor used when creating dynamically from a Mugshot folder.
    /// Called by FromMugshotPathFactory.
    /// </summary>
    public ModSettingViewModel(string displayName, string mugshotPath, ModsViewModel parentVm, Auxilliary aux,
        BsaHandler bsaHandler, PluginProvider pluginProvider, RecordHandler recordHandler, Lazy<SettingsViewModel> lazySettingsVm)
        : this(displayName, parentVm, aux, bsaHandler, pluginProvider, recordHandler, lazySettingsVm, isMugshotOnly: true)
    {
        MugShotFolderPaths = new() { mugshotPath };
    }

    /// <summary>
    /// Constructor used when creating from a new mod folder entry.
    /// Called by FromModFolderFactory.
    /// </summary>
    public ModSettingViewModel(string modFolderPath, IEnumerable<ModKey>? plugins, ModsViewModel parentVm, Auxilliary aux,
        BsaHandler bsaHandler, PluginProvider pluginProvider, RecordHandler recordHandler, Lazy<SettingsViewModel> lazySettingsVm)
        : this(Path.GetFileName(modFolderPath) ?? "Invalid Path",
            parentVm, aux, bsaHandler, pluginProvider, recordHandler, lazySettingsVm,
            isMugshotOnly: false,
            correspondingFolderPaths: new List<string>() { modFolderPath },
            correspondingModKeys: plugins ?? aux.GetModKeysInDirectory(modFolderPath, new List<string>(), false))
    {

    }

    /// <summary>
    /// Base constructor (private to enforce factory usage for specific scenarios if desired, or internal).
    /// Making it public for simplicity with Autofac delegate factories if they directly target this,
    /// but current setup chains to it.
    /// </summary>
    private ModSettingViewModel(string displayName, ModsViewModel parentVm, Auxilliary aux, BsaHandler bsaHandler,
        PluginProvider pluginProvider, RecordHandler recordHandler, Lazy<SettingsViewModel> lazySettingsVm, bool isMugshotOnly,
        IEnumerable<string>? correspondingFolderPaths = null, IEnumerable<ModKey>? correspondingModKeys = null)
    {
        _parentVm = parentVm;
        DisplayName = displayName;
        IsMugshotOnlyEntry = isMugshotOnly; // Set the flag based on how it was created
        _skyrimRelease = parentVm.SkyrimRelease; // Get SkyrimRelease from parent
        _environmentStateProvider = parentVm.EnvironmentStateProvider; // Get EnvironmentStateProvider from parent
        _aux = aux;
        _bsaHandler = bsaHandler;
        _pluginProvider = pluginProvider;
        _recordHandler = recordHandler;
        _lazySettingsVm = lazySettingsVm;

        // Initialize NpcPluginDisambiguation if not loaded from model (chained constructors handle this)
        if (NpcPluginDisambiguation ==
            null) // Should only be null if this base constructor is called directly without chaining from model constructor
        {
            NpcPluginDisambiguation = new Dictionary<FormKey, ModKey>();
        }

        // Set paths and trigger key update BEFORE subscriptions are created
        if (correspondingFolderPaths != null)
        {
            CorrespondingFolderPaths = new ObservableCollection<string>(correspondingFolderPaths);
        }

        if (correspondingModKeys == null)
        {
            UpdateCorrespondingModKeys();
        }
        else
        {
            CorrespondingModKeys = new(correspondingModKeys);
        }

        // --- Setup for ModKeyDisplaySuffix ---
        _modKeyDisplaySuffix = this
            .WhenAnyValue(x => x.DisplayName, x => x.CorrespondingModKeys.Count) // Trigger on count change
            .Select(_ =>
            {
                string name = DisplayName;
                ObservableCollection<ModKey> keys = CorrespondingModKeys;
                if (keys == null || !keys.Any())
                {
                    return string.Empty;
                }

                var keyStrings = keys.Select(k => k.ToString()).ToList();

                // Try to find a key matching the display name
                ModKey matchingKey = keys.FirstOrDefault(k =>
                    !string.IsNullOrEmpty(name) && name.Equals(k.FileName, StringComparison.OrdinalIgnoreCase));
                if (keys.Count == 1)
                {
                    return $"({keys.First()})"; // Display single key if no match
                }
                else
                {
                    return $"({keys.Count} Plugins)"; // Indicate multiple plugins
                }
            })
            .ToProperty(this, x => x.ModKeyDisplaySuffix, scheduler: RxApp.MainThreadScheduler)
            .DisposeWith(_disposables);

        // --- Setup Reactive Helper Properties for UI ---
        this.WhenAnyValue(x => x.MugShotFolderPaths)
            .Select(paths =>
            {
                if (paths is null)
                {
                    return Observable.Return(false);
                }

                // Observe this collection's changes + seed current value
                IObservable<EventPattern<NotifyCollectionChangedEventArgs>?> changes = Observable
                    .FromEventPattern<NotifyCollectionChangedEventHandler, NotifyCollectionChangedEventArgs>(
                        h => paths.CollectionChanged += h,
                        h => paths.CollectionChanged -= h)
                    .StartWith((EventPattern<NotifyCollectionChangedEventArgs>?)null);

                return changes.Select(_ => HasAnyAssignedPath(paths));
            })
            .Switch() // switch to the latest collection
            .DistinctUntilChanged()
            .ToPropertyEx(this, x => x.HasMugshotPathAssigned)
            .DisposeWith(_disposables);

        Observable.Merge(
                this.WhenAnyValue(x => x.CorrespondingFolderPaths.Count).Select(count => count > 0),
                Observable.Return(CorrespondingFolderPaths?.Any() ?? false) // Initial check
            )
            .DistinctUntilChanged()
            .ToPropertyEx(this, x => x.HasModPathsAssigned)
            .DisposeWith(_disposables);

        // Merge-in is meaningless for FaceGen-only entries (no plugins to merge from; the
        // patcher neutralizes it per NPC anyway) and hard-disabled for the synthetic Base
        // Game / Creation Club entries — hide the checkbox in both cases. Reactive because
        // IsFaceGenOnlyEntry is assigned after construction (model load, folder scan, refresh).
        this.WhenAnyValue(x => x.IsFaceGenOnlyEntry)
            .Subscribe(isFaceGenOnly => MergeInDependencyRecordsVisible =
                !isFaceGenOnly &&
                DisplayName != ModsViewModel.BaseGameModSettingName &&
                DisplayName != ModsViewModel.CreationClubModsettingName)
            .DisposeWith(_disposables);

        // When folder paths are added or removed, trigger a full refresh of this mod setting.
        this.WhenAnyValue(x => x.CorrespondingFolderPaths.Count)
            .Skip(1) // Skip the initial value set in the constructor to avoid a refresh on load.
            .Throttle(TimeSpan.FromMilliseconds(500),
                RxApp.MainThreadScheduler) // Throttle to prevent rapid firing if multiple changes occur.
            .Select(_ => Unit.Default)
            .InvokeCommand(this, x => x.RefreshCommand) // Invoke the existing RefreshCommand.
            .DisposeWith(_disposables);

        // When MugShotFolderPath changes OR CorrespondingModKeys.Count changes,
        // re-evaluate HasValidMugshots.
        Observable.Merge(
                // React to the collection *instance* changing, then to its item changes
                this.WhenAnyValue(x => x.MugShotFolderPaths)
                    .Select(paths =>
                    {
                        if (paths is null)
                        {
                            return Observable.Return(Unit.Default); // nothing to watch yet
                        }

                        // Fire once immediately, then on add/remove/reset/etc.
                        return Observable
                            .FromEventPattern<NotifyCollectionChangedEventHandler, NotifyCollectionChangedEventArgs>(
                                h => paths.CollectionChanged += h,
                                h => paths.CollectionChanged -= h)
                            .StartWith((EventPattern<NotifyCollectionChangedEventArgs>?)null)
                            .Select(_ => Unit.Default);
                    })
                    .Switch(),

                // Still watch count changes on the other collection
                this.WhenAnyValue(x => x.CorrespondingModKeys.Count).Select(_ => Unit.Default)
            )
            .Skip(1) // keep your existing behavior if you don't want an initial recalc
            .Throttle(TimeSpan.FromMilliseconds(100))
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(_ => _parentVm?.RecalculateMugshotValidity(this))
            .DisposeWith(_disposables);

        // --- Setup for CanUnlinkMugshots ---
        // Build a stream that re-evaluates when either collection (or its items) changes
        IObservable<Unit> mugshotChanges =
            this.WhenAnyValue(x => x.MugShotFolderPaths)
                .Select(ObserveItems)
                .Switch();

        IObservable<Unit> dataFolderChanges =
            this.WhenAnyValue(x => x.CorrespondingFolderPaths)
                .Select(ObserveItems)
                .Switch();

        IObservable<Unit> dataCountChanges =
            this.WhenAnyValue(x => x.CorrespondingFolderPaths.Count).Select(_ => Unit.Default);

        // Merge all triggers and compute the bool
        _canUnlinkMugshots =
            Observable.Merge(mugshotChanges, dataFolderChanges, dataCountChanges)
                .StartWith(Unit.Default) // compute an initial value
                .Select(_ =>
                {
                    HashSet<string> mugshotNames = SafeFolderNames(MugShotFolderPaths);
                    if (mugshotNames.Count == 0)
                    {
                        return false;
                    }

                    HashSet<string> dataNames = SafeFolderNames(CorrespondingFolderPaths);
                    if (dataNames.Count == 0)
                    {
                        return false;
                    }

                    // Can unlink iff NO mugshot folder name matches ANY data folder name
                    return !mugshotNames.Overlaps(dataNames);
                })
                .DistinctUntilChanged()
                .ObserveOn(RxApp.MainThreadScheduler)
                .ToProperty(this, x => x.CanUnlinkMugshots)
                .DisposeWith(_disposables);

        this.WhenAnyValue(x => x.MugShotFolderPaths.Count)
            .Select(count => count > 0)
            .ToPropertyEx(this, x => x.HasMugshotPathAssigned)
            .DisposeWith(_disposables);

        // --- Setup for CanDelete ---
        // Condition: MugShotFolderPaths are empty AND NO CorrespondingFolderPaths are assigned OR exist on disk.
        this.WhenAnyValue(
                x => x.MugShotFolderPaths.Count,
                x => x.CorrespondingFolderPaths.Count,
                (mugshotCount, _) =>
                {
                    bool mugshotIsEmpty = mugshotCount == 0;
                    // Check if ANY path in the CorrespondingFolderPaths collection is assigned AND exists.
                    // If any such path exists, the item cannot be deleted.
                    bool anyModPathExists = CorrespondingFolderPaths.Any(path =>
                        !string.IsNullOrWhiteSpace(path) && System.IO.Directory.Exists(path)
                    );
                    return mugshotIsEmpty && !anyModPathExists;
                }
            )
            .ToPropertyEx(this, x => x.CanDelete)
            .DisposeWith(_disposables);

        this.WhenAnyValue(x => x.CopyAssets)
            .Skip(1) // Skip initial value
            .Where(isChecked => !isChecked) // Only trigger when unchecked
            .Subscribe(_ =>
            {
                if (!_isLoadingFromModel && !IsPerformingBatchAction && !_parentVm.SuppressPopupWarnings)
                {
                    const string message =
                        "Disabling asset copying means only FaceGen files (.nif/.dds) will be transferred.\n\n" +
                        "It becomes your responsibility to ensure that all other required assets (meshes, textures for armor, hair, eyes, etc.) are still available, though you can disable or hide the source mod plugins.\n\n" +
                        "Are you sure you want to disable asset copying for this mod?";

                    if (!ScrollableMessageBox.Confirm(message, "Confirm Disable Asset Copying"))
                    {
                        // Revert if user cancels
                        Observable.Timer(TimeSpan.FromMilliseconds(1), RxApp.MainThreadScheduler)
                            .Subscribe(__ => { CopyAssets = true; });
                    }
                }
            })
            .DisposeWith(_disposables);

        this.WhenAnyValue(x => x.Keywords)
            .Select(keywords =>
            {
                if (keywords is null)
                {
                    return Observable.Return(DefaultKeywordsToolTip);
                }

                return Observable.FromEventPattern<NotifyCollectionChangedEventHandler, NotifyCollectionChangedEventArgs>(
                        h => keywords.CollectionChanged += h,
                        h => keywords.CollectionChanged -= h)
                    .StartWith((EventPattern<NotifyCollectionChangedEventArgs>?)null)
                    .Select(_ => keywords.Count > 0
                        ? $"Keywords: {string.Join(", ", keywords)}"
                        : DefaultKeywordsToolTip);
            })
            .Switch()
            .ToPropertyEx(this, x => x.KeywordsToolTip, initialValue: DefaultKeywordsToolTip, scheduler: RxApp.MainThreadScheduler)
            .DisposeWith(_disposables);

        this.WhenAnyValue(x => x.BaseGameAssetPathCount)
            .Select(BuildOverwriteBaseGameAssetsToolTip)
            .ToPropertyEx(this, x => x.OverwriteBaseGameAssetsToolTip,
                initialValue: BuildOverwriteBaseGameAssetsToolTip(0), scheduler: RxApp.MainThreadScheduler)
            .DisposeWith(_disposables);

        // --- Command Initializations ---
        AddFolderPathCommand = ReactiveCommand.CreateFromTask(AddFolderPathAsync).DisposeWith(_disposables);
        BrowseFolderPathCommand = ReactiveCommand.CreateFromTask<string>(BrowseFolderPathAsync).DisposeWith(_disposables);
        RemoveFolderPathCommand = ReactiveCommand.Create<string>(RemoveFolderPath).DisposeWith(_disposables);
        ToggleFolderLockCommand = ReactiveCommand.Create<string>(ToggleFolderLock).DisposeWith(_disposables);
        AddMugshotFolderPathCommand = ReactiveCommand.CreateFromTask(AddMugshotFolderPathAsync).DisposeWith(_disposables);
        BrowseMugshotFolderPathCommand =
            ReactiveCommand.CreateFromTask<string>(BrowseMugshotFolderPathAsync).DisposeWith(_disposables);
        RemoveMugshotFolderPathCommand =
            ReactiveCommand.Create<string>(RemoveMugshotFolderPath).DisposeWith(_disposables);
        UnlinkMugshotDataCommand = ReactiveCommand
            .CreateFromTask(UnlinkMugshotDataAsync, this.WhenAnyValue(x => x.CanUnlinkMugshots)).DisposeWith(_disposables);
        UnlinkMugshotDataCommand.ThrownExceptions
            .Subscribe(ex => ScrollableMessageBox.ShowError($"Error unlinking mugshot data: {ExceptionLogger.GetExceptionStack(ex)}"))
            .DisposeWith(_disposables);
        SetResourcePluginsCommand = ReactiveCommand.Create(SetResourcePlugins).DisposeWith(_disposables);
        SetResourcePluginsCommand.ThrownExceptions
            .Subscribe(ex => ScrollableMessageBox.ShowError($"Error refreshing mod '{DisplayName}': {ExceptionLogger.GetExceptionStack(ex)}"))
            .DisposeWith(_disposables);
        SetOverrideTraversalRootsCommand = ReactiveCommand.Create(SetOverrideTraversalRoots).DisposeWith(_disposables);
        SetOverrideTraversalRootsCommand.ThrownExceptions
            .Subscribe(ex => ScrollableMessageBox.ShowError($"Error setting override roots for mod '{DisplayName}': {ExceptionLogger.GetExceptionStack(ex)}"))
            .DisposeWith(_disposables);

        // Recomputed whenever the selection changes so the button caption never lags the dialog.
        this.WhenAnyValue(x => x.OverrideTraversalRoots)
            .Select(_ => BuildOverrideTraversalRootsSummary())
            .ToPropertyEx(this, x => x.OverrideTraversalRootsSummary)
            .DisposeWith(_disposables);

        SetKeywordsCommand = ReactiveCommand.Create(SetKeywords).DisposeWith(_disposables);
        SetKeywordsCommand.ThrownExceptions
            .Subscribe(ex => ScrollableMessageBox.ShowError($"Error setting keywords for mod '{DisplayName}': {ExceptionLogger.GetExceptionStack(ex)}"))
            .DisposeWith(_disposables);
        DeleteCommand = ReactiveCommand.Create(Delete, this.WhenAnyValue(x => x.CanDelete)).DisposeWith(_disposables);
        DeleteCommand.ThrownExceptions.Subscribe(ex => Debug.WriteLine($"Error executing DeleteCommand: {ExceptionLogger.GetExceptionStack(ex)}"))
            .DisposeWith(_disposables);
        RefreshCommand = ReactiveCommand.CreateFromTask(RefreshAsync).DisposeWith(_disposables);
        RefreshCommand.ThrownExceptions
            .Subscribe(ex => ScrollableMessageBox.ShowError($"Error refreshing mod '{DisplayName}': {ExceptionLogger.GetExceptionStack(ex)}"))
            .DisposeWith(_disposables);

        this.WhenAnyValue(x => x.CorrespondingFolderPaths.Count)
            .Subscribe(_ => this.RaisePropertyChanged(nameof(CanUnlinkMugshots)))
            .DisposeWith(_disposables);
        ; // Manually trigger update if needed, though WhenAnyValue should handle it

        this.WhenAnyValue(x => x.OverrideRecordOverrideHandlingMode)
            .Skip(1) // Skip initial value when loading from model
            .Subscribe(mode =>
            {
                // A non-default mode has been selected.
                if (!_isLoadingFromModel &&
                    !IsPerformingBatchAction &&
                    !_parentVm.SuppressPopupWarnings &&
                    mode.HasValue &&
                    mode.Value != RecordOverrideHandlingMode.Ignore)
                {
                    // Note: To implement the "Don't show me popup warnings" setting,
                    // a check against that global setting would be added here.

                    const string message =
                        "WARNING: Setting the override handling mode to anything other than 'Default' is generally not recommended.\n\n" +
                        "It can significantly increase patching time and is only necessary in very specific, rare scenarios.\n\n" +
                        "Only enable override handling for plugins if you see they need it via SSEedit, or if troubleshooting an NPC with bugged appearance.\n\n" +
                        "Are you sure you want to change this setting for this specific mod?";

                    if (!ScrollableMessageBox.Confirm(message, "Confirm Override Handling Mode"))
                    {
                        // If user clicks "No", schedule a reversion to the default (null) value.
                        // This runs on the UI thread after a short delay to allow the ComboBox to process the initial selection.
                        Observable.Timer(TimeSpan.FromMilliseconds(1), RxApp.MainThreadScheduler)
                            .Subscribe(_ => { OverrideRecordOverrideHandlingMode = null; });
                    }
                }
            })
            .DisposeWith(_disposables);
        ;

        // Convert To Headparts is experimental — confirm before enabling it for
        // THIS mod (mirrors the override-handling-mode confirmation above).
        // Buffer(2,1) yields (previous, current) pairs starting with the first
        // change after the model load, and a decline reverts to the previous
        // selection (usually "Default") rather than always to null.
        this.WhenAnyValue(x => x.OverrideWigHandlingMode)
            .Buffer(2, 1)
            .Subscribe(pair =>
            {
                WigHandlingMode? previous = pair[0];
                WigHandlingMode? current = pair[1];
                if (current != WigHandlingMode.ConvertToHeadParts ||
                    previous == WigHandlingMode.ConvertToHeadParts ||
                    _isLoadingFromModel ||
                    IsPerformingBatchAction ||
                    _parentVm.SuppressPopupWarnings)
                {
                    return;
                }

                if (!ScrollableMessageBox.Confirm(HandlingModeDisplay.ConvertToHeadPartsWarning,
                        HandlingModeDisplay.ConvertToHeadPartsWarningTitle, MessageBoxImage.Warning))
                {
                    // Revert on the UI thread after a short delay so the ComboBox
                    // finishes processing the selection first.
                    Observable.Timer(TimeSpan.FromMilliseconds(1), RxApp.MainThreadScheduler)
                        .Subscribe(_ => { OverrideWigHandlingMode = previous; });
                }
            })
            .DisposeWith(_disposables);

        this.WhenAnyValue(x => x.IncludeOutfits)
            .Skip(1) // Skip the initial value loaded from the model
            .Where(isChecked => isChecked) // Only trigger when the box is checked (i.e., set to true)
            .Subscribe(_ =>
            {
                // Only show the popup if warnings are not suppressed
                if (!_isLoadingFromModel &&
                    !IsPerformingBatchAction &&
                    !_parentVm.SuppressPopupWarnings)
                {
                    const string message =
                        "Modifying NPC outfits on an existing save can lead to NPCs unequipping their outifts entirely. Are you sure you want to enable outfit modification?";

                    if (!ScrollableMessageBox.Confirm(message, "Confirm Outfit Forwarding"))
                    {
                        // If the user clicks "No", revert the checkbox state to false.
                        // The timer prevents UI contention with the checkbox's state.
                        Observable.Timer(TimeSpan.FromMilliseconds(1), RxApp.MainThreadScheduler)
                            .Subscribe(__ => { IncludeOutfits = false; });
                    }
                }
            })
            .DisposeWith(_disposables);

        this.WhenAnyValue(x => x.HandleInjectedRecords)
            .Skip(1) // Skip the initial value loaded from the model
            .Where(isChecked => isChecked) // Only trigger when the box is checked (i.e., set to true)
            .Subscribe(_ =>
            {
                // Only show the popup if warnings are not suppressed
                if (!_isLoadingFromModel &&
                    !IsPerformingBatchAction &&
                    !_parentVm.SuppressPopupWarnings)
                {
                    const string message =
                        "Searching for injected records makes patching take longer, and most appearance mods don't need it. Are you sure you want to enable this?";

                    if (!ScrollableMessageBox.Confirm(message, "Confirm Injected Record Search"))
                    {
                        // If the user clicks "No", revert the checkbox state to false.
                        // The timer prevents UI contention with the checkbox's state.
                        Observable.Timer(TimeSpan.FromMilliseconds(1), RxApp.MainThreadScheduler)
                            .Subscribe(__ => { HandleInjectedRecords = false; });
                    }
                }
            })
            .DisposeWith(_disposables);

        this.WhenAnyValue(x => x.OverrideRecordOverrideHandlingMode)
            .Subscribe(_ => UpdateIsMaxNestedIntervalDepthVisible())
            .DisposeWith(_disposables);

        _lazySettingsVm.Value.WhenAnyValue(x => x.SelectedRecordOverrideHandlingMode)
            .Subscribe(_ => UpdateIsMaxNestedIntervalDepthVisible())
            .DisposeWith(_disposables);

        // Wig / Antler dropdown visibility: each dropdown shows only when the
        // analysis scan detected that class AND the output mode activates the
        // handling — Create-and-Patch record mode, or surrogate output (SkyPatcher or
        // Recast) in either PatchingMode (mirrors Settings.WigHandlingActiveForOutputMode).
        // Wigs and antlers are gated on their own detection sets (not the union),
        // so a mod with antlers-only shows only the Antler dropdown and vice versa.
        this.WhenAnyValue(x => x.HasWigs)
            .CombineLatest(
                _lazySettingsVm.Value.WhenAnyValue(x => x.SelectedPatchingMode, x => x.SelectedOutputBackend),
                (hasWigs, output) => hasWigs &&
                                     (output.Item2 != OutputBackend.ESP || output.Item1 == PatchingMode.CreateAndPatch))
            .Subscribe(visible => IsWigHandlingVisible = visible)
            .DisposeWith(_disposables);
        this.WhenAnyValue(x => x.HasAntlers)
            .CombineLatest(
                _lazySettingsVm.Value.WhenAnyValue(x => x.SelectedPatchingMode, x => x.SelectedOutputBackend),
                (hasAntlers, output) => hasAntlers &&
                                        (output.Item2 != OutputBackend.ESP || output.Item1 == PatchingMode.CreateAndPatch))
            .Subscribe(visible => IsAntlerHandlingVisible = visible)
            .DisposeWith(_disposables);

        // Two-way sync between the persisted nullable modes and their
        // SelectedItem bridges (see the bridge properties for why SelectedValue
        // can't be bound directly). Mode → item registers FIRST so each bridge
        // is initialized from the current mode before its own writer attaches;
        // Fody's if-changed setters terminate the ping-pong (KeyValuePair is a
        // struct with structural equality). Programmatic writes (model load,
        // batch actions, the decline-popup revert to null) flow into the
        // display, and user selections flow back through the same
        // OverrideRecordOverrideHandlingMode / OverrideWigHandlingMode
        // properties, so the existing confirmation-popup subscriptions keep
        // working unchanged.
        this.WhenAnyValue(x => x.OverrideRecordOverrideHandlingMode)
            .Subscribe(mode => SelectedRecordOverrideHandlingItem =
                RecordOverrideHandlingModes.First(kv => kv.Key == mode))
            .DisposeWith(_disposables);
        this.WhenAnyValue(x => x.SelectedRecordOverrideHandlingItem)
            .Subscribe(item => OverrideRecordOverrideHandlingMode = item.Key)
            .DisposeWith(_disposables);
        this.WhenAnyValue(x => x.OverrideWigHandlingMode)
            .Subscribe(mode => SelectedWigHandlingItem =
                WigHandlingModes.First(kv => kv.Key == mode))
            .DisposeWith(_disposables);
        this.WhenAnyValue(x => x.SelectedWigHandlingItem)
            .Subscribe(item => OverrideWigHandlingMode = item.Key)
            .DisposeWith(_disposables);
        this.WhenAnyValue(x => x.OverrideTemplateHandlingMode)
            .Subscribe(mode => SelectedTemplateHandlingItem =
                TemplateHandlingModes.First(kv => kv.Key == mode))
            .DisposeWith(_disposables);
        this.WhenAnyValue(x => x.SelectedTemplateHandlingItem)
            .Subscribe(item => OverrideTemplateHandlingMode = item.Key)
            .DisposeWith(_disposables);
        this.WhenAnyValue(x => x.OverrideTemplateHandlingMode).Skip(1)
            .Where(_ => !_isLoadingFromModel)
            .Subscribe(_ => _parentVm?.RequestTemplateIndicatorRecalculation())
            .DisposeWith(_disposables);
        this.WhenAnyValue(x => x.OverrideWigHairTintMode)
            .Subscribe(mode => SelectedWigHairTintItem =
                WigHairTintModes.First(kv => kv.Key == mode))
            .DisposeWith(_disposables);
        this.WhenAnyValue(x => x.SelectedWigHairTintItem)
            .Subscribe(item => OverrideWigHairTintMode = item.Key)
            .DisposeWith(_disposables);
        this.WhenAnyValue(x => x.OverrideAntlerHandlingMode)
            .Subscribe(mode => SelectedAntlerHandlingItem =
                AntlerHandlingModes.First(kv => kv.Key == mode))
            .DisposeWith(_disposables);
        this.WhenAnyValue(x => x.SelectedAntlerHandlingItem)
            .Subscribe(item => OverrideAntlerHandlingMode = item.Key)
            .DisposeWith(_disposables);

        this.WhenAnyValue(x => x.IncludeAllOverrides)
            .Skip(1) // Skip initial value
            .Where(isChecked => isChecked) // Only trigger when checked
            .Subscribe(_ =>
            {
                if (!_isLoadingFromModel && !IsPerformingBatchAction && !_parentVm.SuppressPopupWarnings)
                {
                    const string message =
                        "WARNING: The 'Include All' option will grab ALL override records from the selected plugins, " +
                        "not just those linked to the NPCs being processed.\n\n" +
                        "This method might include overrides that aren't relevant to the NPCs being selected.\n\n" +
                        "This option should only be used if:\n" +
                        "• You are selecting ALL NPCs in this mod, OR\n" +
                        "• As a fallback if you can't set the right Max Nested Search Layers without your computer running out of memory and crashing.\n\n" +
                        "Are you sure you want to enable this option?";

                    if (!ScrollableMessageBox.Confirm(message, "Confirm Include All Overrides"))
                    {
                        // Revert if user cancels
                        Observable.Timer(TimeSpan.FromMilliseconds(1), RxApp.MainThreadScheduler)
                            .Subscribe(__ => { IncludeAllOverrides = false; });
                    }
                }
                UpdateIsMaxNestedIntervalDepthVisible();
            })
            .DisposeWith(_disposables);

        this.WhenAnyValue(x => x.IncludeAllOverrides)
            .Skip(1)
            .Where(isChecked => !isChecked) // When unchecked, just update visibility
            .Subscribe(_ => UpdateIsMaxNestedIntervalDepthVisible())
            .DisposeWith(_disposables);

        UpdateIsMaxNestedIntervalDepthVisible();
    }

    private static string BuildOverwriteBaseGameAssetsToolTip(int count)
    {
        return $"This mod contains {count} asset file(s) at the same paths as base game assets (e.g. body/skin textures)." +
               Environment.NewLine +
               "If unchecked (default), those files are NOT copied to the output, so the versions from your other installed mods (e.g. skin replacers) stay in effect." +
               Environment.NewLine +
               "If checked, this mod's versions are copied into the output and will override them game-wide (not just for this mod's NPCs)." +
               Environment.NewLine +
               "Note: leaving this unchecked can make skin textures in game differ slightly from the mugshot." +
               Environment.NewLine +
               "FaceGen files are unaffected by this setting and are always copied.";
    }

    /// <summary>
    /// Detects wig/antler armors in this mod's loaded plugins and stores the
    /// result on the VM (persisted via <see cref="SaveToModel"/>). Runs only
    /// on analysis cache misses — same lifecycle as the base-game-asset scan —
    /// so unchanged mods keep their persisted detection across launches.
    /// ARMA links the mod inherits from masters resolve through the
    /// load-order link cache.
    /// </summary>
    public void ScanForWigs(IReadOnlyCollection<ISkyrimModGetter> plugins)
    {
        ModScanEntry entry = ToScanEntry();
        _parentVm.ScanService.ScanForWigs(entry, plugins);
        ApplyScanEntry(entry);
    }

    /// <summary>Recomputes HasWigs from scan detections plus manual designations, so the Wig Handling dropdown appears for a manual-only mod without a restart.</summary>
    public void RecomputeHasWigs()
    {
        HasWigs = DetectedWigArmors.Count > 0 || DetectedWigArmatures.Count > 0 ||
                  _parentVm.HasManualWigDesignations(DisplayName);
    }

    /// <summary>HasTemplatedNpcs = any scan-recorded Template notification
    /// (<see cref="NpcIssueType.Template"/>). Recomputed after the model load
    /// and after <c>RefreshNpcLists</c> repopulates the notification map, so
    /// the Templated NPCs dropdown appears once analysis finds a
    /// Traits-templated NPC in this mod.</summary>
    public void RecomputeHasTemplatedNpcs()
    {
        HasTemplatedNpcs = NpcFormKeysToNotifications.Values.Any(
            n => n.IssueType == NpcIssueType.Template);
    }

    /// <summary>HasAntlers = scan-detected antlers (any source) OR user-designated
    /// manual antler head parts for this mod. Recomputed after detection changes
    /// and after a manual designation via the 3D preview selector (so the Antler
    /// Handling dropdown appears for a manual-only mod without a restart).</summary>
    public void RecomputeHasAntlers()
    {
        HasAntlers = DetectedAntlerArmors.Count > 0 || DetectedAntlerArmatures.Count > 0 ||
                     DetectedAntlerHeadParts.Count > 0 ||
                     _parentVm.HasManualAntlerHeadParts(DisplayName);
    }

    public ModSetting SaveToModel()
    {
        var model = new ModSetting
        {
            DisplayName = DisplayName,
            CorrespondingModKeys = CorrespondingModKeys.ToList(),
            ResourceOnlyModKeys = ResourceOnlyModKeys.ToHashSet(),
            PluginMergeInOverrides = new Dictionary<ModKey, bool>(PluginMergeInOverrides),
            // Important: Create new lists/collections when saving to the model
            // to avoid potential issues with shared references if the VM is reused.
            CorrespondingFolderPaths = CorrespondingFolderPaths.ToList(),
            LockedFolderPaths = LockedFolderPaths.ToList(),
            MugShotFolderPaths = MugShotFolderPaths.ToList(), // Save the mugshot folder path
            NpcPluginDisambiguation = new Dictionary<FormKey, ModKey>(NpcPluginDisambiguation),
            AvailablePluginsForNpcs = new Dictionary<FormKey, List<ModKey>>(AvailablePluginsForNpcs),
            NpcFormKeys = NpcFormKeys,
            NpcFormKeysToDisplayName = NpcFormKeysToDisplayName,
            AmbiguousNpcFormKeys = AmbiguousNpcFormKeys,
            IsFaceGenOnlyEntry = IsFaceGenOnlyEntry,
            FaceGenOnlyNpcFormKeys = FaceGenOnlyNpcFormKeys,
            MergeInDependencyRecords = MergeInDependencyRecords,
            IncludeOutfits = IncludeOutfits,
            CopyAssets = CopyAssets,
            OverwriteBaseGameAssets = OverwriteBaseGameAssets,
            HasBaseGameAssetPaths = HasBaseGameAssetPaths,
            BaseGameAssetPathCount = BaseGameAssetPathCount,
            MergeInToolTip = MergeInToolTip,
            HasAlteredMergeLogic = HasAlteredMergeLogic,
            HandleInjectedRecords = HandleInjectedRecords,
            HasAlteredHandleInjectedRecordsLogic = HasAlteredHandleInjectedRecordsLogic,
            HandleInjectedOverridesToolTip = HandleInjectedOverridesToolTip,
            ModRecordOverrideHandlingMode = OverrideRecordOverrideHandlingMode,
            MaxNestedIntervalDepth = MaxNestedIntervalDepth,
            OverrideTraversalRoots = OverrideTraversalRoots == null ? null : new HashSet<NpcRootField>(OverrideTraversalRoots),
            DetectedWigArmors = new HashSet<FormKey>(DetectedWigArmors),
            DetectedWigArmatures = new HashSet<FormKey>(DetectedWigArmatures),
            DetectedAntlerArmors = new HashSet<FormKey>(DetectedAntlerArmors),
            DetectedAntlerArmatures = new HashSet<FormKey>(DetectedAntlerArmatures),
            DetectedAntlerHeadParts = new HashSet<FormKey>(DetectedAntlerHeadParts),
            NpcWigSources = new Dictionary<FormKey, List<NpcWigSource>>(NpcWigSources),
            ModWigHandlingMode = OverrideWigHandlingMode,
            ModWigHairTintMode = OverrideWigHairTintMode,
            ModAntlerHandlingMode = OverrideAntlerHandlingMode,
            ModTemplateHandlingMode = OverrideTemplateHandlingMode,
            IsAutoGenerated = IsAutoGenerated,
            PluginsWithOverrideRecords = _pluginsWithOverrideRecords,
            IncludeAllOverrides = IncludeAllOverrides,
            NpcFormKeysToNotifications = NpcFormKeysToNotifications,
            Keywords = new HashSet<string>(Keywords),
            LastKnownState = LastKnownState
        };
        return model;
    }

    // --- Command Implementations ---

    private async Task AddFolderPathAsync()
    {
        using (var dialog = new FolderBrowserDialog())
        {
            dialog.Description = $"Select a corresponding folder for {DisplayName}";
            string initialPath = _parentVm.ModsFolderSetting;
            if (string.IsNullOrWhiteSpace(initialPath) || !Directory.Exists(initialPath))
            {
                initialPath = CorrespondingFolderPaths.FirstOrDefault(p => Directory.Exists(p)) ??
                              Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            }

            dialog.SelectedPath = initialPath;

            if (dialog.ShowDialog() == DialogResult.OK)
            {
                string addedPath = dialog.SelectedPath;
                if (!CorrespondingFolderPaths.Contains(addedPath, StringComparer.OrdinalIgnoreCase))
                {
                    // Store state *before* modification for merge check
                    bool hadMugshotBefore = HasMugshotPathAssigned;
                    bool hadModPathsBefore = HasModPathsAssigned;

                    CorrespondingFolderPaths.Add(addedPath); // Modify the collection

                    // A hand-added folder is by definition one the master-chain detector did not find,
                    // so lock it by default — otherwise the next Refresh would drop it again.
                    SetFolderLocked(addedPath, true);

                    AutoSetResourcePlugins(addedPath);

                    // *** Notify parent VM AFTER path is added ***
                    await _parentVm.CheckForAndPerformMergeAsync(this, addedPath, PathType.ModFolder, hadMugshotBefore,
                        hadModPathsBefore);
                }
            }
        }
    }

    private async Task BrowseFolderPathAsync(string existingPath)
    {
        // The primary folder is the one whose name matches DisplayName, and a great deal of the app keys
        // a mod to that correspondence. The UI hides Browse... on that row; this is the backstop.
        if (IsPrimaryFolderPath(existingPath))
        {
            return;
        }

        using (var dialog = new FolderBrowserDialog())
        {
            dialog.Description = $"Change corresponding folder for {DisplayName}";
            dialog.SelectedPath = Directory.Exists(existingPath) ? existingPath : _parentVm.ModsFolderSetting;
            if (string.IsNullOrWhiteSpace(dialog.SelectedPath) || !Directory.Exists(dialog.SelectedPath))
            {
                dialog.SelectedPath = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            }

            if (dialog.ShowDialog() == DialogResult.OK)
            {
                string newPath = dialog.SelectedPath;
                int index = CorrespondingFolderPaths.IndexOf(existingPath);

                // Check if path actually changed and isn't already in the list elsewhere
                if (index >= 0 &&
                    !newPath.Equals(existingPath, StringComparison.OrdinalIgnoreCase) &&
                    !CorrespondingFolderPaths.Contains(newPath, StringComparer.OrdinalIgnoreCase))
                {
                    // Store state *before* modification for merge check
                    bool hadMugshotBefore = HasMugshotPathAssigned;
                    bool hadModPathsBefore =
                        CorrespondingFolderPaths.Count > 0; // Had paths if count was > 0 before change

                    CorrespondingFolderPaths[index] = newPath; // Modify the collection

                    // Move the lock onto the new path — a hand-picked folder gets the same default as
                    // AddFolderPathAsync. SetFolderLocked drops the request if the new path turns out to
                    // be this mod's primary folder, which is never at risk from a Refresh.
                    SetFolderLocked(existingPath, false);
                    SetFolderLocked(newPath, true);

                    AutoSetResourcePlugins(newPath);

                    // *** Notify parent VM AFTER path is changed ***
                    await _parentVm.CheckForAndPerformMergeAsync(this, newPath, PathType.ModFolder, hadMugshotBefore,
                        hadModPathsBefore);
                }
                else if (index >= 0 && newPath.Equals(existingPath, StringComparison.OrdinalIgnoreCase))
                {
                    /* No change needed */
                }
                else if (index >= 0) // Path didn't change but new path already exists elsewhere
                {
                    ScrollableMessageBox.ShowWarning(
                        $"Cannot change path. The new path '{newPath}' already exists in the list.", "Browse Error");
                }
                else // index < 0
                {
                    ScrollableMessageBox.ShowWarning(
                        $"Cannot change path. The original path '{existingPath}' was not found.", "Browse Error");
                }
            }
        }
    }

    private void RemoveFolderPath(string pathToRemove)
    {
        // The primary folder is the one whose name matches DisplayName, and the mods-folder scan
        // re-creates this entry around it — so removing it is circular: the Refresh below drops the
        // entry (or strips it back), and the next scan builds it again from the same folder. The UI
        // hides the X on that row; this is the backstop (mirrors BrowseFolderPathAsync).
        if (IsPrimaryFolderPath(pathToRemove))
        {
            return;
        }

        // Removing a path doesn't trigger the merge check.
        if (CorrespondingFolderPaths.Contains(pathToRemove))
        {
            CorrespondingFolderPaths.Remove(pathToRemove);
        }

        // Drop the lock too, or the Refresh triggered below would immediately put the folder back.
        SetFolderLocked(pathToRemove, false);

        RefreshCommand.Execute().Subscribe();
    }

    // --- Locked folder paths ---

    /// <summary>True if <paramref name="path"/> is pinned against Refresh.</summary>
    public bool IsFolderLocked(string? path) =>
        !string.IsNullOrWhiteSpace(path) &&
        LockedFolderPaths.Contains(path, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Adds or removes a lock, keeping <see cref="LockedFolderPaths"/> free of case-variant
    /// duplicates (paths reach this VM from folder enumeration, dialogs and persisted settings,
    /// which do not agree on casing) and bumping <see cref="LockedFolderRevision"/> so the UI
    /// re-evaluates.
    /// </summary>
    public void SetFolderLocked(string? path, bool locked)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        // The primary folder is the anchor a Refresh rebuilds around, so it is never at risk and can
        // never be locked. Requests to lock it are dropped rather than honoured; requests to unlock it
        // still fall through, so a lock inherited from a rename or a merge gets cleaned up.
        if (locked && IsPrimaryFolderPath(path))
        {
            return;
        }

        var existing = LockedFolderPaths
            .Where(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (locked)
        {
            if (existing.Count == 1)
            {
                return; // already locked, nothing to notify
            }

            foreach (string? dupe in existing)
            {
                LockedFolderPaths.Remove(dupe);
            }

            LockedFolderPaths.Add(path);
        }
        else
        {
            if (existing.Count == 0)
            {
                return;
            }

            foreach (string? match in existing)
            {
                LockedFolderPaths.Remove(match);
            }
        }

        LockedFolderRevision++;
    }

    private void ToggleFolderLock(string path)
    {
        SetFolderLocked(path, !IsFolderLocked(path));
    }

    /// <summary>
    /// True when <paramref name="path"/> is this mod's own root folder — the one whose folder name
    /// matches <see cref="DisplayName"/>. That row hides its Browse..., lock and remove buttons:
    /// repointing or dropping the anchor folder either breaks the mod-to-folder correspondence the
    /// app keys on, or is simply undone by the next scan. Mirrors the primary-folder test in
    /// <c>ModsViewModel.CleanupCorrespondingFolders</c>, which is the entry that always survives a Refresh.
    /// </summary>
    public bool IsPrimaryFolderPath(string? path) => LockedFolderOrdering.IsPrimaryFolderPath(path, DisplayName);

    private static bool HasAnyAssignedPath(IReadOnlyCollection<string>? paths) =>
        paths != null && paths.Any(p =>
            !string.IsNullOrWhiteSpace(
                p?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)));

    // Helper: turn an OC<string> into a change stream that fires initially and on add/remove/reset
    private IObservable<Unit> ObserveItems(ObservableCollection<string>? oc) =>
        oc is null
            ? Observable.Return(Unit.Default)
            : Observable
                .FromEventPattern<NotifyCollectionChangedEventHandler, NotifyCollectionChangedEventArgs>(
                    h => oc.CollectionChanged += h,
                    h => oc.CollectionChanged -= h)
                .StartWith((EventPattern<NotifyCollectionChangedEventArgs>?)null)
                .Select(_ => Unit.Default);

    // Helper: safely get folder names from paths (trim trailing slashes, ignore invalid/blank)
    private HashSet<string> SafeFolderNames(IEnumerable<string>? paths)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (paths is null)
        {
            return set;
        }

        foreach (string p in paths)
        {
            if (string.IsNullOrWhiteSpace(p))
            {
                continue;
            }

            try
            {
                string name = Path.GetFileName(p.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                if (!string.IsNullOrWhiteSpace(name))
                {
                    set.Add(name);
                }
            }
            catch (ArgumentException)
            {
                /* ignore invalid path */
            }
        }

        return set;
    }

    public void UpdateCorrespondingModKeys(IEnumerable<ModKey>? explicitModKeys = null)
    {
        // For auto-generated mods, keys are set explicitly and should not be
        // recalculated based on folder paths. If this method is called
        // without explicit keys (e.g., from the folder path subscription),
        // we should not modify the existing keys.
        if (IsAutoGenerated && explicitModKeys == null)
        {
            return;
        }

        List<ModKey> correspondingModKeys = new();
        if (IsAutoGenerated)
        {
            if (explicitModKeys != null)
            {
                correspondingModKeys.AddRange(explicitModKeys);
            }
        }

        else
        {
            foreach (string path in CorrespondingFolderPaths)
            {
                correspondingModKeys.AddRange(_aux.GetModKeysInDirectory(path, new(), false));
            }
        }

        CorrespondingModKeys.Clear();
        CorrespondingModKeys.AddRange(correspondingModKeys);

        RecomputeResourceOnlyPlugins();
    }

    private async Task AddMugshotFolderPathAsync()
    {
        string? selectedMugshotPath = SelectMugshotFolderPath(null);
        if (selectedMugshotPath != null)
        {
            // Store state *before* modification for merge check
            bool hadMugshotBefore = HasMugshotPathAssigned;
            bool hadModPathsBefore = HasModPathsAssigned;

            MugShotFolderPaths.Add(selectedMugshotPath); // Modify the property

            // *** Notify parent VM AFTER path is set ***
            await _parentVm.CheckForAndPerformMergeAsync(this, selectedMugshotPath, PathType.MugshotFolder, hadMugshotBefore,
                hadModPathsBefore);
        }
    }

    private async Task BrowseMugshotFolderPathAsync(string currentPath)
    {
        string? selectedMugshotPath = SelectMugshotFolderPath(null);
        if (selectedMugshotPath != null)
        {
            // Store state *before* modification for merge check
            bool hadMugshotBefore = HasMugshotPathAssigned;
            bool hadModPathsBefore = HasModPathsAssigned;

            MugShotFolderPaths.Replace(currentPath, selectedMugshotPath); // Modify the property

            // *** Notify parent VM AFTER path is set ***
            await _parentVm.CheckForAndPerformMergeAsync(this, selectedMugshotPath, PathType.MugshotFolder, hadMugshotBefore,
                hadModPathsBefore);
        }
    }

    private void RemoveMugshotFolderPath(string pathToRemove)
    {
        if (MugShotFolderPaths.Contains(pathToRemove))
        {
            MugShotFolderPaths.Remove(pathToRemove);
        }

        RefreshCommand.Execute().Subscribe();
    }

    private string? SelectMugshotFolderPath(string? existingPath)
    {
        string? selectedPath = null;
        using (var dialog = new FolderBrowserDialog())
        {
            dialog.Description = $"Select the Mugshot Folder for {DisplayName}";
            string initialPath = _parentVm.MugshotsFolderSetting;
            if (existingPath != null)
            {
                initialPath = existingPath;
            }

            if (string.IsNullOrWhiteSpace(initialPath) || !Directory.Exists(initialPath))
            {
                initialPath = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            }

            dialog.SelectedPath = initialPath;

            if (dialog.ShowDialog() == DialogResult.OK)
            {
                string newPath = dialog.SelectedPath;
                if (Directory.Exists(newPath) &&
                    !MugShotFolderPaths.Contains(newPath, StringComparer.OrdinalIgnoreCase))
                {
                    selectedPath = newPath;
                }
                else if (!Directory.Exists(newPath))
                {
                    ScrollableMessageBox.ShowWarning($"The selected folder does not exist: '{newPath}'",
                        "Browse Error");
                }
                else if (MugShotFolderPaths.Contains(newPath, StringComparer.OrdinalIgnoreCase))
                {
                    ScrollableMessageBox.ShowWarning($"The selected folder is already listed for this Mod: '{newPath}'",
                        "Browse Error");
                }
            }
        }

        return selectedPath;
    }

    // --- Other Methods ---

    /// <summary>
    /// Reads associated plugin files (based on CorrespondingModKey and CorrespondingFolderPaths)
    /// and populates the NPC lists (NpcNames, NpcEditorIDs, NpcFormKeys, NpcFormKeysToDisplayName).
    /// Should typically be run asynchronously during initial load or after significant changes.
    /// </summary>
    public void RefreshNpcLists(Dictionary<string, HashSet<string>> allFaceGenLooseFiles,
        Dictionary<string, HashSet<string>> allFaceGenBsaFiles,
        HashSet<ISkyrimModGetter> plugins,
        Language? language)
    {
        ModScanEntry entry = ToScanEntry();
        _parentVm.ScanService.RefreshNpcLists(entry, allFaceGenLooseFiles, allFaceGenBsaFiles, plugins, language);
        ApplyScanEntry(entry);
    }

    public ModScanEntry ToScanEntry()
    {
        var entry = new ModScanEntry(SaveToModel())
        {
            IsMugshotOnlyEntry = IsMugshotOnlyEntry,
            IsNewlyCreated = IsNewlyCreated,
            ReplacerTargetModKeys = new HashSet<ModKey>(ReplacerTargetModKeys),
            UnresolvedMastersAtScan = UnresolvedMastersAtScan.ToList(),
        };
        entry.NpcNames.UnionWith(NpcNames);
        entry.NpcEditorIDs.UnionWith(NpcEditorIDs);
        return entry;
    }

    public static ModSettingViewModel FromScanEntry(FromModelFactory factory, ModScanEntry entry, ModsViewModel parent)
    {
        ModSettingViewModel vm = factory(entry.Setting, parent);
        vm.IsMugshotOnlyEntry = entry.IsMugshotOnlyEntry;
        vm.IsNewlyCreated = entry.IsNewlyCreated;
        vm.UnresolvedMastersAtScan = entry.UnresolvedMastersAtScan;
        vm.ReplacerTargetModKeys = entry.ReplacerTargetModKeys;
        vm.NpcNames = entry.NpcNames;
        vm.NpcEditorIDs = entry.NpcEditorIDs;
        return vm;
    }

    public void ApplyScanEntry(ModScanEntry entry)
    {
        ModSetting m = entry.Setting;
        bool batch = IsPerformingBatchAction;
        IsPerformingBatchAction = true;
        try
        {
            ReplaceContents(CorrespondingFolderPaths, m.CorrespondingFolderPaths);
            ReplaceContents(CorrespondingModKeys, m.CorrespondingModKeys);
            ReplaceContents(LockedFolderPaths, m.LockedFolderPaths);
            ReplaceContents(MugShotFolderPaths, m.MugShotFolderPaths);
            ResourceOnlyModKeys = m.ResourceOnlyModKeys;
            NpcFormKeys = m.NpcFormKeys;
            NpcFormKeysToDisplayName = m.NpcFormKeysToDisplayName;
            AvailablePluginsForNpcs = m.AvailablePluginsForNpcs;
            AmbiguousNpcFormKeys = m.AmbiguousNpcFormKeys;
            NpcPluginDisambiguation = m.NpcPluginDisambiguation;
            NpcFormKeysToNotifications = m.NpcFormKeysToNotifications;
            FaceGenOnlyNpcFormKeys = m.FaceGenOnlyNpcFormKeys;
            IsFaceGenOnlyEntry = m.IsFaceGenOnlyEntry;
            MergeInDependencyRecords = m.MergeInDependencyRecords;
            MergeInToolTip = m.MergeInToolTip;
            HasAlteredMergeLogic = m.HasAlteredMergeLogic;
            HandleInjectedRecords = m.HandleInjectedRecords;
            HandleInjectedOverridesToolTip = m.HandleInjectedOverridesToolTip;
            HasAlteredHandleInjectedRecordsLogic = m.HasAlteredHandleInjectedRecordsLogic;
            HasBaseGameAssetPaths = m.HasBaseGameAssetPaths;
            BaseGameAssetPathCount = m.BaseGameAssetPathCount;
            DetectedWigArmors = m.DetectedWigArmors;
            DetectedWigArmatures = m.DetectedWigArmatures;
            DetectedAntlerArmors = m.DetectedAntlerArmors;
            DetectedAntlerArmatures = m.DetectedAntlerArmatures;
            DetectedAntlerHeadParts = m.DetectedAntlerHeadParts;
            NpcWigSources = m.NpcWigSources;
            LastKnownState = m.LastKnownState;
            if (!ReferenceEquals(_pluginsWithOverrideRecords, m.PluginsWithOverrideRecords))
            {
                _pluginsWithOverrideRecords.Clear();
                _pluginsWithOverrideRecords.UnionWith(m.PluginsWithOverrideRecords);
            }

            NpcNames = entry.NpcNames;
            NpcEditorIDs = entry.NpcEditorIDs;
            ReplacerTargetModKeys = entry.ReplacerTargetModKeys;
            UnresolvedMastersAtScan = entry.UnresolvedMastersAtScan;
            IsNewlyCreated = entry.IsNewlyCreated;
            HasWigArmors = DetectedWigArmors.Count > 0;
            RecomputeHasWigs();
            RecomputeHasAntlers();
            RecomputeHasTemplatedNpcs();
            RefreshNpcCount();
        }
        finally
        {
            IsPerformingBatchAction = batch;
        }
    }

    private static void ReplaceContents<T>(ObservableCollection<T> target, List<T> source)
    {
        if (target.SequenceEqual(source))
        {
            return;
        }

        List<T> copy = source.ToList();
        target.Clear();
        foreach (T item in copy)
        {
            target.Add(item);
        }
    }

    public void RefreshNpcCount() => NpcCount = NpcFormKeys.Count;

    /// <summary>
    /// Checks if FaceGen for the given FormKey exists using pre-cached sets of file paths.
    /// </summary>
    public bool FaceGenExists(FormKey formKey, Dictionary<string, HashSet<string>> looseFileCache,
        HashSet<string> bsaFileCache) =>
        ModScanService.FaceGenExists(CorrespondingFolderPaths, formKey, looseFileCache, bsaFileCache);

    /// <summary>
    /// Decides the default state of "Merge Dependencies" via <see cref="MergeInClassifier"/>:
    /// a mod is an appearance replacer (merge) when its NPC records predominantly OVERRIDE
    /// NPCs defined outside this ModSetting (or it targets them via SkyPatcher visual INIs)
    /// and its non-appearance record volume stays within the classifier's allowance;
    /// otherwise it is a base/source mod and merge-in is disabled by default.
    /// Runs identically for the initial folder scan, single-mod refresh, and refresh-all
    /// (which repopulates through the scan path) — all three call this method.
    /// </summary>
    public void CheckMergeInSuitability(Action<string>? showMessageAction)
    {
        ModScanEntry entry = ToScanEntry();
        _parentVm.ScanService.CheckMergeInSuitability(entry,
            showMessageAction == null ? null : new CallbackModScanReporter(w => showMessageAction(w is GenericWarning g ? g.Message : w.GroupKey)));
        ApplyScanEntry(entry);
    }

    /// <summary>
    /// Checks that all records expected in master plugins actually exist in those plugins
    /// If one doesn't, the plugin is flagged as having injected records
    /// </summary>
    public async Task<bool> CheckForInjectedRecords(Action<InitializationWarning>? reportWarning, Language? language)
    {
        ModScanEntry entry = ToScanEntry();
        bool found = await _parentVm.ScanService.CheckForInjectedRecords(entry,
            reportWarning == null ? null : new CallbackModScanReporter(reportWarning), language);
        ApplyScanEntry(entry);
        return found;
    }

    public ModStateSnapshot? GenerateSnapshot() => _parentVm.ScanService.GenerateSnapshot(ToScanEntry());

    /// <summary>
    /// Sets the source plugin for a single NPC that has multiple potential source plugins within this ModSetting.
    /// This method directly updates NpcPluginDisambiguation and NpcSourcePluginMap.
    /// Returns true if the source was successfully updated internally.
    /// </summary>
    public bool SetSingleNpcSourcePlugin(FormKey npcKey, ModKey newSourcePlugin)
    {
        // This first check is important: if the NPC is no longer considered ambiguous 
        // (e.g., due to a background refresh or other changes), don't proceed.
        if (!AmbiguousNpcFormKeys.Contains(npcKey))
        {
            Debug.WriteLine(
                $"NPC {npcKey} ({NpcFormKeysToDisplayName.GetValueOrDefault(npcKey, "N/A")}) in ModSetting '{DisplayName}' is no longer ambiguous or choice is not needed. Ignoring SetSingleNpcSourcePlugin.");
            return false;
        }

        // Check if the chosen plugin is actually one of the CorrespondingModKeys associated with this ModSetting.
        if (!CorrespondingModKeys.Contains(newSourcePlugin))
        {
            Debug.WriteLine(
                $"Error: Plugin {newSourcePlugin.FileName} is not a valid source choice within ModSetting '{DisplayName}' because it's not in CorrespondingModKeys.");
            ScrollableMessageBox.ShowError(
                $"Cannot set {newSourcePlugin.FileName} as source for {NpcFormKeysToDisplayName.GetValueOrDefault(npcKey, npcKey.ToString())} because {newSourcePlugin.FileName} is not one of the plugins associated with the '{DisplayName}' mod entry.",
                "Invalid Source Plugin");
            return false;
        }

        // Further check: Does the newSourcePlugin *actually* contain this NPC according to our last full scan?
        // This requires having the result of the last `npcFoundInPlugins` scan or re-querying.
        // For performance, we might skip this very deep check here and rely on the initial population
        // of AvailableSourcePlugins in ModsMenuMugshotViewModel to be correct.
        // If an invalid choice were somehow presented and selected, NpcSourcePluginMap would be briefly inconsistent
        // until the next full RefreshNpcLists(). This is a trade-off.

        bool disambiguationChanged = false;
        if (!NpcPluginDisambiguation.TryGetValue(npcKey, out ModKey currentDisambiguation) ||
            currentDisambiguation != newSourcePlugin)
        {
            NpcPluginDisambiguation[npcKey] = newSourcePlugin;
            disambiguationChanged = true; // The user's preference has been recorded/changed.
            Debug.WriteLine(
                $"NpcPluginDisambiguation updated: NPC {npcKey} in ModSetting '{DisplayName}' now prefers {newSourcePlugin.FileName}.");
        }

        // If either the user's preference changed or the actual map entry changed, return true.
        // Typically, if disambiguationChanged is true, mapChanged will also be true.
        if (disambiguationChanged)
        {
            // We are intentionally NOT calling RefreshNpcLists() here to avoid lag.
            // The NpcSourcePluginMap is updated directly for this NPC.
            // Other aspects that RefreshNpcLists() handles (like re-evaluating AmbiguousNpcFormKeys
            // if this change made the NPC no longer ambiguous) will not be updated until the next full refresh.
            // This is acceptable for this specific UI interaction.
            return true;
        }
        else
        {
            Debug.WriteLine(
                $"No change made for NPC {npcKey} in ModSetting '{DisplayName}'; new source {newSourcePlugin.FileName} was already the effective one.");
            return false;
        }
    }

    /// <summary>
    /// Sets a given plugin as the source for all NPCs in this ModSetting that are found within that plugin
    /// AND are listed in AmbiguousNpcFormKeys.
    /// Updates NpcPluginDisambiguation and NpcSourcePluginMap directly.
    /// </summary>
    /// <returns>A list of FormKeys for NPCs whose source was actually changed.</returns>
    public List<FormKey> SetSourcePluginForAllApplicableNpcs(ModKey newGlobalSourcePlugin, bool showMessages = true)
    {
        var changedNpcKeys = new List<FormKey>();

        if (!CorrespondingModKeys.Contains(newGlobalSourcePlugin))
        {
            Debug.WriteLine(
                $"Error: Plugin {newGlobalSourcePlugin.FileName} is not part of this ModSetting '{DisplayName}'. Cannot set as global source.");
            if (showMessages)
            {
                ScrollableMessageBox.ShowError(
                    $"Plugin {newGlobalSourcePlugin.FileName} is not associated with the mod entry '{DisplayName}'.",
                    "Invalid Global Source Plugin");
            }

            return changedNpcKeys;
        }

        string? pluginFilePath = null;
        foreach (string dirPath in CorrespondingFolderPaths)
        {
            string? potentialPath = CaseInsensitivePath.ResolveFile(dirPath, newGlobalSourcePlugin.FileName);
            if (potentialPath != null)
            {
                pluginFilePath = potentialPath;
                break;
            }
        }

        if (pluginFilePath == null)
        {
            Debug.WriteLine(
                $"Error: Could not find plugin file {newGlobalSourcePlugin.FileName} for ModSetting '{DisplayName}'.");
            if (showMessages)
            {
                ScrollableMessageBox.ShowError(
                    $"Could not locate the file for plugin {newGlobalSourcePlugin.FileName} within the specified mod folders for '{DisplayName}'.",
                    "Plugin File Not Found");
            }

            return changedNpcKeys;
        }

        var npcsActuallyInSelectedPlugin = new HashSet<FormKey>();
        try
        {
            using ISkyrimModDisposableGetter mod = SkyrimMod.CreateFromBinaryOverlay(pluginFilePath, _skyrimRelease);
            foreach (INpcGetter npcGetter in mod.Npcs)
            {
                npcsActuallyInSelectedPlugin.Add(npcGetter.FormKey);
            }
        }
        catch (Exception e)
        {
            Debug.WriteLine(
                $"Error reading NPCs from {newGlobalSourcePlugin.FileName} for ModSetting '{DisplayName}': {e.Message}");
            if (showMessages)
            {
                ScrollableMessageBox.ShowError(
                    $"Error reading NPC data from plugin {newGlobalSourcePlugin.FileName}:\n{e.Message}",
                    "Plugin Read Error");
            }

            return changedNpcKeys;
        }

        // Iterate a copy of AmbiguousNpcFormKeys if modifications to it are possible indirectly,
        // though direct updates to NpcSourcePluginMap shouldn't affect AmbiguousNpcFormKeys here.
        foreach (FormKey ambiguousNpcKey in AmbiguousNpcFormKeys.ToList())
        {
            // If this multi-origin NPC *can* be sourced from the 'newGlobalSourcePlugin'
            if (npcsActuallyInSelectedPlugin.Contains(ambiguousNpcKey))
            {
                bool disambiguationChanged = false;
                if (!NpcPluginDisambiguation.TryGetValue(ambiguousNpcKey, out ModKey currentDisambiguation) ||
                    currentDisambiguation != newGlobalSourcePlugin)
                {
                    NpcPluginDisambiguation[ambiguousNpcKey] = newGlobalSourcePlugin;
                    disambiguationChanged = true;
                }

                if (disambiguationChanged)
                {
                    changedNpcKeys.Add(ambiguousNpcKey);
                    Debug.WriteLine(
                        $"ModSetting '{DisplayName}': Globally set source for NPC {ambiguousNpcKey} to {newGlobalSourcePlugin.FileName} (direct map update).");
                }
            }
        }

        if (showMessages)
        {
            if (changedNpcKeys.Any())
            {
                ScrollableMessageBox.Show(
                    $"Set {newGlobalSourcePlugin.FileName} as the source for {changedNpcKeys.Count} applicable NPC(s) in '{DisplayName}'.",
                    "Global Source Updated");
            }
            else
            {
                ScrollableMessageBox.Show(
                    $"No NPC source plugin assignments were changed for '{DisplayName}'. This may be because all relevant NPCs already used {newGlobalSourcePlugin.FileName} as their source, or no ambiguous NPCs are present in that plugin.",
                    "No Changes Made");
            }
        }

        return changedNpcKeys;
    }

    /// <summary>
    /// Sets the source plugin for all applicable ambiguous NPCs and notifies the parent
    /// VM to refresh the UI. This is called by the context menu command.
    /// </summary>
    public void SetAndNotifySourcePluginForAll(ModKey newGlobalSourcePlugin)
    {
        // Call the existing logic to update the data model, but suppress the pop-up messages.
        List<FormKey> changedKeys = SetSourcePluginForAllApplicableNpcs(newGlobalSourcePlugin, showMessages: false);

        if (changedKeys.Any())
        {
            // Use the existing reference to the parent VM to signal that the mugshot
            // panel needs to be reloaded to reflect the data changes.
            _parentVm.NotifyMultipleNpcSourcesChanged(this);

            // Also notify the NpcSelectionBar to refresh its view, in case this
            // command was initiated from the NpcsView.
            _parentVm.RequestNpcSelectionBarRefreshView();
        }
    }

    private async Task UnlinkMugshotDataAsync()
    {
        if (!CanUnlinkMugshots)
        {
            return; // Should be caught by CanExecute, but defensive check
        }

        var mugshotDirs = MugShotFolderPaths
            .GroupBy(x => Path.GetFileName(
                    x.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)),
                StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var mugshotDirNames = mugshotDirs.Select(x => x.Key).ToList();

        StringBuilder sb = new();
        if (mugshotDirNames.Count() == 1)
        {
            sb.AppendLine(
                $"Are you sure you want to unlink the mugshot folder '{mugshotDirNames.First()}' from '{DisplayName}'?");
            sb.AppendLine($"This will create a new, separate entry for '{mugshotDirNames.First()}' (mugshots only), ");
        }
        else
        {
            sb.AppendLine(
                $"Are you sure you want to unlink the mugshot folders '{string.Join(", ", mugshotDirNames)}' from '{DisplayName}'?");
            sb.AppendLine(
                $"This will create new, separate entries for '{string.Join(", ", mugshotDirNames)}' (mugshots only), ");
        }

        sb.AppendLine($"and '{DisplayName}' will no longer have these mugshots associated.");

        // Confirm with user
        if (!ScrollableMessageBox.Confirm(sb.ToString(), "Confirm Unlink Mugshot Data"))
        {
            return;
        }

        foreach (KeyValuePair<string, string> mugshotEntry in mugshotDirs)
        {
            // 1. Create the new "Mugshot-Only" VM
            // It will be mugshot-only by definition because it has no CorrespondingFolderPaths/CorrespondingModKeys initially
            var newMugshotOnlyVm = new ModSettingViewModel(displayName: mugshotEntry.Key, mugshotPath: mugshotEntry.Value,
                parentVm: _parentVm, aux: _aux, bsaHandler: _bsaHandler, pluginProvider: _pluginProvider,
                recordHandler: _recordHandler, lazySettingsVm: _lazySettingsVm);
            // Ensure IsMugshotOnlyEntry is correctly set based on its initial state
            newMugshotOnlyVm.IsMugshotOnlyEntry = true;
            // It won't have NPC lists immediately, that will be populated if/when ModsViewModel calls RefreshNpcLists on all.
            // Or, if it's purely for mugshots, NPC lists aren't relevant for *its* data.

            // 2. Add the new VM to ModsViewModel and refresh
            await _parentVm.AddAndRefreshModSettingAsync(newMugshotOnlyVm);
        }

        // 3. Modify the current VM (this instance) to be "Data-Only" regarding this mugshot path
        MugShotFolderPaths.Clear(); // Clear the mugshot path
        // HasValidMugshots will update reactively via RecalculateMugshotValidity call below.
        // IsMugshotOnlyEntry status of 'this' vm might also change if it now has no paths at all.
        // This will be re-evaluated by ModsViewModel.PopulateModSettings next time or by logic within ModsViewModel
        IsMugshotOnlyEntry = !CorrespondingFolderPaths.Any() && !CorrespondingModKeys.Any();

        // 4. Trigger a recalculation of valid mugshots for the current (now data-only) VM
        _parentVm.RecalculateMugshotValidity(this);

        // 5. Notify selection bar to refresh appearance sources for current NPC if necessary
        _parentVm.RequestNpcSelectionBarRefreshView();
    }

    // Method executed by DeleteCommand ***
    private void Delete()
    {
        // The CanExecute already prevents this if paths/mugshot are assigned,
        // but a final check is good practice.
        if (!CanDelete)
        {
            Debug.WriteLine($"Attempted to delete ModSettingViewModel '{DisplayName}' but CanDelete was false.");
            return;
        }

        // Confirm with user, spelling out the NPC state that goes with the entry.
        (int selectionCount, int shareCount) = _parentVm.CountNpcStateForMod(DisplayName);
        var message = new StringBuilder();
        message.AppendLine($"Are you sure you want to permanently delete the entry for '{DisplayName}'?");
        if (selectionCount > 0 || shareCount > 0)
        {
            message.AppendLine();
            message.AppendLine("This will also:");
            if (selectionCount > 0)
            {
                message.AppendLine($"  • Deselect {selectionCount} NPC(s) that currently use this mod's appearance");
            }
            if (shareCount > 0)
            {
                message.AppendLine($"  • Unshare {shareCount} appearance(s) this mod supplied to other NPCs");
            }
        }
        message.AppendLine();
        message.Append("This action cannot be undone.");

        if (!ScrollableMessageBox.Confirm(message.ToString(), "Confirm Deletion"))
        {
            return;
        }

        // Request the parent VM to remove this instance from its list
        _parentVm.RemoveModSetting(this);

        // Note: The removal from the underlying Settings model list
        // will happen when ModsViewModel.SaveModSettingsToModel is called.
    }

    public async Task FindPluginsWithOverrides(PluginProvider pluginProvider)
    {
        ModScanEntry entry = ToScanEntry();
        await _parentVm.ScanService.FindPluginsWithOverrides(entry);
        ApplyScanEntry(entry);
    }

    private async Task RefreshAsync()
    {
        if (_parentVm == null)
        {
            Debug.WriteLine($"Cannot refresh '{DisplayName}': Parent VM is null.");
            return; // Exit if parent is not available
        }

        try
        {
            IsRefreshing = true; // Show the "Refreshing..." indicator

            // Measured up front so the message below can report what the refresh cost: a refresh
            // that drops the entry (or drops NPCs from it) deselects the NPCs that relied on it,
            // and that shouldn't happen silently when the user just edited a folder path.
            (int Selections, int Shares) stateBefore = _parentVm.CountNpcStateForMod(DisplayName);

            // Ask the parent VM to perform the refresh and get result + reason
            (bool isValid, string? failureReason) = await _parentVm.RefreshSingleModSettingAsync(this);

            // This mod's analysis logs were just cleared and rewritten, so anything the Settings
            // tab already parsed still describes the previous run.
            _parentVm.NotifyAnalysisLogsRewritten();

            if (!isValid)
            {
                // If the refresh determined the mod is no longer valid, notify the user.
                var message = new StringBuilder();
                message.AppendLine($"The mod '{DisplayName}' no longer contains any plugins or FaceGen files.");
                message.AppendLine($"Reason: {failureReason}");
                message.AppendLine();
                message.Append("It has been removed from the appearance mods list");
                message.AppendLine(DescribeClearedNpcState(stateBefore) is { Length: > 0 } cost
                    ? $", which also {cost}."
                    : ".");
                ScrollableMessageBox.Show(message.ToString(), "Mod Removed");
            }
            else
            {
                // The entry survived, but it may have stopped providing NPCs that were selected
                // from it (a removed folder, a removed plugin); those selections are gone now.
                (int Selections, int Shares) stateAfter = _parentVm.CountNpcStateForMod(DisplayName);
                string cost = DescribeClearedNpcState(
                    (stateBefore.Selections - stateAfter.Selections, stateBefore.Shares - stateAfter.Shares));
                if (cost.Length > 0)
                {
                    ScrollableMessageBox.Show(
                        $"'{DisplayName}' no longer provides some of the NPCs it used to, which {cost}.",
                        "Selections Updated");
                }
            }
        }
        finally
        {
            IsRefreshing = false; // Always hide the indicator when done
        }
    }

    /// <summary>
    /// Phrases the NPC state a refresh/removal discarded ("deselected 3 NPC(s) and unshared 1
    /// appearance(s)"), or an empty string when it discarded nothing. Non-positive counts are
    /// treated as nothing so a refresh that ADDS NPCs never reports a loss.
    /// </summary>
    private static string DescribeClearedNpcState((int Selections, int Shares) cleared)
    {
        var parts = new List<string>();
        if (cleared.Selections > 0)
        {
            parts.Add($"deselected {cleared.Selections} NPC(s)");
        }

        if (cleared.Shares > 0)
        {
            parts.Add($"unshared {cleared.Shares} appearance(s) it had supplied to other NPCs");
        }

        return string.Join(" and ", parts);
    }

    public async Task<List<(FormKey TargetNpc, FormKey SourceNpc, string ModDisplayName, string SourceNpcDisplayName)>>
        GetReplacerImportsAsync(
            IReadOnlyDictionary<string, HashSet<FormKey>> environmentEditorIdMap,
            IReadOnlyDictionary<string, HashSet<FormKey>> modEditorIdMap) =>
        await ModScanService.GetReplacerImportsAsync(ToScanEntry(), environmentEditorIdMap, modEditorIdMap);

    /// <summary>
    /// Every face entry in this mod's own Recast patch TOMLs
    /// (<c>SKSE\Plugins\Recast\Patches\**.toml</c> in each of its folders), all three Recast
    /// syntaxes included. Files and entries Recast itself would skip are skipped and logged.
    /// </summary>


    /// <summary>
    /// Lightweight variant of <see cref="GetReplacerImportsAsync"/> that returns just the
    /// distinct <see cref="ModKey"/>s this mod targets via SkyPatcher INIs (the
    /// <c>filterByNpcs=...</c> side). Unlike the full importer — which only resolves targets
    /// against the load order so guest-appearance entries in <c>_settings.SelectedAppearanceMods</c>
    /// don't accumulate FormKeys that aren't reachable in-game — this method falls back to
    /// <paramref name="modEditorIdMap"/> when the env map misses, so foundations that exist
    /// on disk but aren't enabled in the load order can still be identified.
    ///
    /// That fallback is exactly what <see cref="ModsViewModel.CleanupCorrespondingFolders"/> needs:
    /// the polluted state has the foundation folder attached as a VM resource, so its plugins
    /// ARE loaded and ARE in the per-VM map even though the LO doesn't include them. Without
    /// this widened lookup, SkyPatcher-template replacers (e.g. <c>t_Amalee_Replacer.esp</c>
    /// → <c>3DNPC.esp</c>) would slip through the cleanup whenever the user hasn't enabled
    /// the foundation in their LO.
    /// </summary>
    public async Task<HashSet<ModKey>> GetReplacerTargetModKeysAsync(
        IReadOnlyDictionary<string, HashSet<FormKey>> environmentEditorIdMap,
        IReadOnlyDictionary<string, HashSet<FormKey>> modEditorIdMap) =>
        await ModScanService.GetReplacerTargetModKeysAsync(ToScanEntry(), environmentEditorIdMap, modEditorIdMap);



    /// <summary>
    /// Opens a dialog for the user to select which plugins should be treated as resource-only.
    /// If the selection changes, triggers a refresh of the mod setting.
    /// </summary>
    /// <summary>The set actually in force: this mod's selection, else the global default, else the
    /// catalog's appearance set. Same precedence the patcher applies.</summary>
    private IReadOnlySet<NpcRootField> ResolveEffectiveOverrideTraversalRoots() =>
        OverrideTraversalRoots
        ?? _lazySettingsVm.Value.DefaultOverrideTraversalRoots
        ?? NpcRootFieldCatalog.Defaults;

    private string BuildOverrideTraversalRootsSummary() =>
        $"Override Roots ({ResolveEffectiveOverrideTraversalRoots().Count}/{NpcRootFieldCatalog.All.Count})";

    /// <summary>
    /// Opens the per-mod Override Roots dialog. The selection is persisted as null while it matches
    /// the catalog defaults, so a mod the user merely looked at keeps following the global default
    /// rather than freezing today's default into its settings.
    /// </summary>
    private void SetOverrideTraversalRoots()
    {
        var selectorVm = new OverrideRootSelectorViewModel(
            ResolveEffectiveOverrideTraversalRoots(), DisplayName);

        var window = new OverrideRootSelectorWindow
        {
            DataContext = selectorVm,
            ViewModel = selectorVm
        };
        window.Owner = System.Windows.Application.Current.Windows.OfType<Window>().SingleOrDefault(x => x.IsActive);
        window.ShowDialog();

        if (selectorVm.HasChanged)
        {
            OverrideTraversalRoots = selectorVm.IsAtDefaults ? null : selectorVm.GetSelection();
        }
    }

    private void SetResourcePlugins()
    {
        // The dialog's Merge In defaults come from the same resolver the patcher uses, which
        // needs to see the OTHER mod entries: a resource-only plugin here is frequently a full
        // mod entry of its own, and that entry's Merge Dependencies setting is the default.
        // Snapshots are taken from the live VMs (not the persisted models) so unsaved toggles
        // are reflected.
        ModSetting ownerSnapshot = ToMergeEligibilitySnapshot();
        Dictionary<ModKey, ModSetting> ownerIndex = MergeEligibility.BuildNpcProvidingOwnerIndex(
            _parentVm?.AllModSettings?.Select(vm => vm.ToMergeEligibilitySnapshot())
            ?? Enumerable.Empty<ModSetting>());

        var selectorVm = new ResourcePluginSelectorViewModel(CorrespondingModKeys,
            new HashSet<ModKey>(ResourceOnlyModKeys), ownerSnapshot, ownerIndex);
        var window = new ResourcePluginSelectorWindow
        {
            DataContext = selectorVm,
            ViewModel = selectorVm // Add this line for consistency with the working example
        };

        // Find the currently active window to set as the owner. This is more robust
        // than using Application.Current.MainWindow.
        window.Owner = System.Windows.Application.Current.Windows.OfType<Window>().SingleOrDefault(x => x.IsActive);

        window.ShowDialog(); // The dialog result is now handled by the event in the view's code-behind

        if (selectorVm.HasChanged)
        {
            ResourceOnlyModKeys = selectorVm.GetSelectedModKeys();
            PluginMergeInOverrides = selectorVm.GetMergeInOverrides();
            RefreshCommand.Execute().Subscribe();
        }
    }

    /// <summary>
    /// A lightweight <see cref="ModSetting"/> carrying only what
    /// <see cref="MergeEligibility"/> reads. Avoids a full <see cref="SaveToModel"/> (which deep
    /// copies every NPC map) just to answer per-plugin merge questions for the mods list.
    /// </summary>
    public ModSetting ToMergeEligibilitySnapshot() => new()
    {
        DisplayName = DisplayName,
        CorrespondingModKeys = CorrespondingModKeys.ToList(),
        ResourceOnlyModKeys = ResourceOnlyModKeys.ToHashSet(),
        PluginMergeInOverrides = new Dictionary<ModKey, bool>(PluginMergeInOverrides),
        MergeInDependencyRecords = MergeInDependencyRecords,
        NpcFormKeys = NpcFormKeys, // read-only here (Count only); no need to copy
    };

    /// <summary>
    /// Checks if a given folder should be treated as a resource folder.
    /// A folder is a resource if it contains no plugins, or if all of its plugins
    /// are masters of other plugins already in this mod setting.
    /// </summary>
    private void AutoSetResourcePlugins(string folderPath)
    {
        // Find all plugins within the new folder path.
        List<ModKey> pluginsInNewFolder = _aux.GetModKeysInDirectory(folderPath, new List<string>(), false);

        if (!pluginsInNewFolder.Any())
        {
            return;
        }

        // Condition B: Check if the folder's plugins are masters of existing plugins.
        var existingPluginPaths = CorrespondingFolderPaths.ToHashSet();
        var allExistingMasters = new HashSet<ModKey>();

        // Compile a set of all masters required by plugins already in this mod setting.
        foreach (ModKey modKey in CorrespondingModKeys)
        {
            if (_pluginProvider.TryGetPlugin(modKey, existingPluginPaths, out ISkyrimModGetter? plugin) && plugin != null)
            {
                foreach (Mutagen.Bethesda.Plugins.Records.IMasterReferenceGetter masterRef in plugin.ModHeader.MasterReferences)
                {
                    allExistingMasters.Add(masterRef.Master);
                }
            }
        }

        foreach (ModKey modKey in pluginsInNewFolder)
        {
            if (allExistingMasters.Contains(modKey))
            {
                ResourceOnlyModKeys.Add(modKey);
            }
        }

        _pluginProvider.UnloadPlugins(CorrespondingModKeys, existingPluginPaths);
    }

    /// <summary>
    /// Recomputes <see cref="ResourceOnlyModKeys"/> from folder layout and per-plugin content.
    /// The mod setting's "root" folder is the entry in <see cref="CorrespondingFolderPaths"/>
    /// whose folder name matches <see cref="DisplayName"/>. The classification is:
    ///
    ///   - Plugin lives outside the root folder (i.e. in a dependency folder pulled in by
    ///     <see cref="ModsViewModel.FindAndAddMissingMasters"/>): resource-only regardless of content.
    ///     This is "guilt by association" — siblings in a dependency folder may define their own
    ///     NPC records that have nothing to do with this mod, and we must not present them as
    ///     belonging to it.
    ///   - Plugin lives in the root folder and contains no NPC records (e.g. a centralized
    ///     "Aela - Resources.esp" that hosts skins / headparts / texturesets but no NPC overrides):
    ///     resource-only.
    ///   - Plugin lives in the root folder and contains NPC records (own or override): appearance
    ///     plugin, not resource-only.
    ///
    /// Falls back to prune-only (drop entries no longer in <see cref="CorrespondingModKeys"/>)
    /// when no root folder can be identified — e.g. auto-generated entries (Base Game, Creation
    /// Club) which have no folder paths, or the rare case where the user renamed the mod folder
    /// out of sync with the mod setting.
    /// </summary>
    public void RecomputeResourceOnlyPlugins()
    {
        ModScanEntry entry = ToScanEntry();
        _parentVm.ScanService.RecomputeResourceOnlyPlugins(entry);
        ApplyScanEntry(entry);
    }

    private void UpdateIsMaxNestedIntervalDepthVisible()
    {
        RecordOverrideHandlingMode effectiveMode = OverrideRecordOverrideHandlingMode ?? _lazySettingsVm.Value.SelectedRecordOverrideHandlingMode;
        // The entire row is visible when mode is not Ignore
        IsOverrideHandlingControlsVisible = effectiveMode != RecordOverrideHandlingMode.Ignore;
        // Max Nested is visible only if mode is not Ignore AND "Include All" is not checked
        IsMaxNestedIntervalDepthVisible = effectiveMode != RecordOverrideHandlingMode.Ignore && !IncludeAllOverrides;
    }

    /// <summary>
    /// Opens a dialog for the user to manage keywords for this mod setting.
    /// </summary>
    private void SetKeywords()
    {
        // Gather all unique keywords from other mod settings
        var otherKeywords = _parentVm.AllModSettings
            .Where(m => m != this)
            .SelectMany(m => m.Keywords)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var window = new KeywordSelectionWindow();
        window.Initialize(DisplayName, Keywords, otherKeywords);

        // Find the currently active window to set as the owner
        window.Owner = System.Windows.Application.Current.Windows.OfType<Window>().SingleOrDefault(x => x.IsActive);

        window.ShowDialog();

        if (window.HasChanged)
        {
            Keywords.Clear();
            foreach (string? keyword in window.GetKeywords().OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
            {
                Keywords.Add(keyword);
            }
        }
    }

    #region Drag and Drop Logic

    void IDropTarget.DragOver(IDropInfo dropInfo)
    {
        // --- START DEBUGGING LOGIC ---

        // Get the source UI element (where the drag started)
        var sourceElement = dropInfo.DragInfo.VisualSource as FrameworkElement;

        // Get the target UI element (what the mouse is currently over)
        var targetElement = dropInfo.VisualTarget as FrameworkElement;

        // Get the ViewModel for each element from its DataContext
        var sourceVm = sourceElement?.DataContext as ModSettingViewModel;
        var targetVm = targetElement?.DataContext as ModSettingViewModel;

        if (sourceVm != null && targetVm != null)
        {
            // Print the names to the debug output window in Visual Studio
            Debug.WriteLine($"Source: {sourceVm.DisplayName} | Target: {targetVm.DisplayName}");
        }

        // --- END DEBUGGING LOGIC ---


        // The actual drop condition is based on comparing the ViewModel instances
        if (sourceVm != null && targetVm != null && sourceVm == targetVm)
        {
            // YES: The drop is on the original list. Allow it.
            dropInfo.DropTargetAdorner = DropTargetAdorners.Insert;
            dropInfo.Effects = System.Windows.DragDropEffects.Move;
        }
        else
        {
            // NO: The drop is on a DIFFERENT list. Forbid it.
            dropInfo.Effects = System.Windows.DragDropEffects.None;
        }
    }

    void IDropTarget.Drop(IDropInfo dropInfo)
    {
        // The Gong library provides a helper to handle the collection move.
        // It handles different collection types automatically.
        DragDrop.DefaultDropHandler.Drop(dropInfo);
    }

    #endregion
}
