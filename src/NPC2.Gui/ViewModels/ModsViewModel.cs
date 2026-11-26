using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Reactive;
using System.Reactive.Concurrency;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using DynamicData;
using Microsoft.Build.Experimental.BuildCheck;
using Mutagen.Bethesda.Archives;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Plugins.Cache.Internals.Implementations;
using Mutagen.Bethesda.Plugins.Order;
using Mutagen.Bethesda.Skyrim;
using Noggog;
using NPC2.Core.Models;
using NPC2.Core.Services;
using NPC2.Gui.Services;
using NPC2.Gui.Services.CharacterViewerHost;
using NPC2.Gui.Views;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;


namespace NPC2.Gui.ViewModels;

public class ModsViewModel : ReactiveObject, ISearchFilterHost
{
    private readonly Settings _settings;
    private readonly EnvironmentStateProvider _environmentStateProvider;
    private readonly NpcSelectionBarViewModel _npcSelectionBar; // To access AllNpcs and navigate
    private readonly NpcConsistencyProvider _consistencyProvider;
    private readonly Lazy<MainWindowViewModel> _lazyMainWindowVm; // *** NEW: To switch tabs ***
    private readonly Lazy<SettingsViewModel> _lazySettingsVM;
    private readonly Auxilliary _aux;
    private readonly PluginProvider _pluginProvider;
    private readonly BsaHandler _bsaHandler;
    private readonly ImagePacker _imagePacker;
    private readonly ModScanService _scanService;

    private CancellationTokenSource? _mugshotLoadingCts;
    // Per-load mugshot-generation state (gate + completion counter + dedupe set).
    // Recreated by ShowMugshotsAsync; consumed by TriggerAsyncMugshotGeneration.
    private MugshotGenerationBatch? _mugshotGenerationBatch;
    private TaskCompletionSource<PackingResult> _packingCompletionSource;
    private readonly IDisposable? _packingCompletedSubscription;

    private readonly CompositeDisposable _disposables = new();

    public const string BaseGameModSettingName = ReservedModNames.BaseGame;
    public const string CreationClubModsettingName = ReservedModNames.CreationClub;

    private readonly ObservableAsPropertyHelper<PatchingMode> _currentPatchingMode;
    public PatchingMode CurrentPatchingMode => _currentPatchingMode.Value;

    // Subject and Observable for scroll requests
    private readonly BehaviorSubject<ModSettingViewModel?> _requestScrollToModSubject =
        new BehaviorSubject<ModSettingViewModel?>(null);

    public IObservable<ModSettingViewModel?> RequestScrollToModObservable => _requestScrollToModSubject.AsObservable();

    // --- Filtering Properties (Left Panel) ---
    [Reactive] public string NameFilterText { get; set; } = string.Empty;
    [Reactive] public string PluginFilterText { get; set; } = string.Empty;
    [Reactive] public ModNpcSearchType SelectedNpcSearchType { get; set; } = ModNpcSearchType.Name;
    [Reactive] public string NpcSearchText { get; set; } = string.Empty;
    public Array AvailableNpcSearchTypes => Enum.GetValues(typeof(ModNpcSearchType));
    [Reactive] public bool ShowMugshotOnlyMods { get; set; } = true;
    [Reactive] public bool IsLoadingNpcData { get; private set; }

    // --- Data Lists (Left Panel) ---
    private readonly List<ModSettingViewModel> _allModSettingsInternal = new();
    public IReadOnlyList<ModSettingViewModel> AllModSettings => _allModSettingsInternal; // Public access
    public ObservableCollection<ModSettingViewModel> ModSettingsList { get; } = new();

    // --- Right Panel Properties ---
    [Reactive] public ModSettingViewModel? SelectedModForMugshots { get; private set; }
    public ObservableCollection<ModsMenuMugshotViewModel> CurrentModNpcMugshots { get; } = new();

    [Reactive] public bool IsLoadingMugshots { get; private set; }
    [Reactive] public string TotalModsLoadedText { get; private set; } = "0 mods loaded";

    // This property will be set to true by the View (ModsView.xaml.cs) when the user
    // directly interacts with zoom (Ctrl+Scroll, +/- buttons).
    [Reactive] public bool ModsViewHasUserManuallyZoomed { get; set; } = false;

    // Subject for triggering right panel image refresh
    private readonly Subject<Unit> _refreshMugshotSizesSubject = new Subject<Unit>();
    public IObservable<Unit> RefreshMugshotSizesObservable => _refreshMugshotSizesSubject.AsObservable();

    /// <summary>Lets a tile request a mugshot-panel re-size/re-pack, e.g. when
    /// it toggles Live Tile mode and its reported source dimensions change.</summary>
    public void RequestMugshotResize() => _refreshMugshotSizesSubject.OnNext(Unit.Default);

    // Record for Refresh All Mods
    private record ModSettingsBackup(
        List<string> MugShotFolderPaths,
        // Refresh All discards every VM and re-derives the mod list from disk, so locked folders have
        // to be carried across by hand. The ordered folder snapshot is the anchor list that
        // LockedFolderOrdering needs to restore each locked folder's relative position.
        List<string> CorrespondingFolderPaths,
        List<string> LockedFolderPaths,
        bool MergeInDependencyRecords,
        bool HasAlteredMergeLogic,
        bool IncludeOutfits,
        bool HandleInjectedRecords,
        bool HasAlteredHandleInjectedRecordsLogic,
        RecordOverrideHandlingMode? OverrideRecordOverrideHandlingMode
    );

    // --- Batch Action Controls ---
    [Reactive] public bool ShouldRescanNonAppearanceMods { get; set; } = false;
    public ReactiveCommand<Unit, Unit> RefreshAllModsCommand { get; }
    public ReactiveCommand<Unit, Unit> BatchEnableMergeInCommand { get; }
    public ReactiveCommand<Unit, Unit> BatchForceEnableMergeInCommand { get; }
    public ReactiveCommand<Unit, Unit> BatchDisableMergeInCommand { get; }
    public ReactiveCommand<Unit, Unit> BatchIncludeOutfitsCommand { get; }
    public ReactiveCommand<Unit, Unit> BatchExcludeOutfitsCommand { get; }
    public ReactiveCommand<Unit, Unit> BatchEnableInjectedRecordsCommand { get; }
    public ReactiveCommand<Unit, Unit> BatchDisableInjectedRecordsCommand { get; }
    public ReactiveCommand<Unit, Unit> BatchEnableCopyAssetsCommand { get; }
    public ReactiveCommand<Unit, Unit> BatchDisableCopyAssetsCommand { get; }

    [Reactive] public string CotRKeyword { get; set; }
    public ReactiveCommand<Unit, Unit> ApplyCotRKeywordCommand { get; }
    public ReactiveCommand<Unit, Unit> WriteRsvExclusionCommand { get; }

    // --- NEW: Zoom Control Properties & Commands for ModsView ---
    [Reactive] public double ModsViewZoomLevel { get; set; }
    [Reactive] public bool ModsViewIsZoomLocked { get; set; }
    public ReactiveCommand<Unit, Unit> ZoomInModsCommand { get; }
    public ReactiveCommand<Unit, Unit> ZoomOutModsCommand { get; }
    public ReactiveCommand<Unit, Unit> ResetZoomModsCommand { get; }
    private const double _minZoomPercentage = 1.0;
    private const double _maxZoomPercentage = 1000.0;
    private const double _zoomStepPercentage = 2.5; // For +/- buttons and scroll wheel

    /// <summary>
    /// Persisted pixel width of the left (mod list) panel — i.e. the GridSplitter
    /// position. Read once when the view loads and written back on drag; 0 means the
    /// user has never dragged it, so the view falls back to its 25%-of-width default.
    /// Not [Reactive]: nothing binds to it, the view drives it directly.
    /// </summary>
    public double LeftPanelWidth
    {
        get => _settings.ModsViewLeftPanelWidth;
        set => _settings.ModsViewLeftPanelWidth = value;
    }

    // --- New: Other Display Controls
    public bool NormalizeImageDimensions => _settings.NormalizeImageDimensions;
    public int MaxMugshotsToFit => _settings.MaxMugshotsToFit;

    // --- NEW: Source Plugin Disambiguation (Right Panel - Above Mugshots, below Mod Name) ---
    [Reactive] public ModKey? SelectedSourcePluginForDisambiguation { get; set; }
    [ObservableAsProperty] public bool ShowSourcePluginControls { get; }
    [ObservableAsProperty] public ObservableCollection<ModKey> AvailableSourcePluginsForSelectedMod { get; }
    public ReactiveCommand<Unit, Unit> SetGlobalSourcePluginCommand { get; }

    /// <summary>"Lock 3D View" camera sync for this menu's live tiles.</summary>
    public LiveTileCameraSyncGroup LiveTileCameraSync { get; } = new();
    /// <summary>True when 2+ mugshot tiles are live — gates the Lock 3D View toggle.</summary>
    [ObservableAsProperty] public bool HasMultipleLiveTiles { get; }

    // --- Placeholder Image Configuration --- 
    private const string PlaceholderResourceRelativePath = @"Resources\No Mugshot.png";

    public static readonly string FullPlaceholderPath =
        Path.Combine(AppContext.BaseDirectory, PlaceholderResourceRelativePath);

    private static readonly bool PlaceholderExists = File.Exists(FullPlaceholderPath);

    // --- Commands ---
    public ReactiveCommand<ModSettingViewModel, Unit> ShowMugshotsCommand { get; }
    public ReactiveCommand<Unit, Unit> CancelMugshotLoadCommand { get; }

    // Expose for binding in ModSettingViewModel commands
    public string ModsFolderSetting => _settings.ModsFolder;
    public string MugshotsFolderSetting => _settings.MugshotsFolder; // Needed for BrowseMugshotFolder
    public SkyrimRelease SkyrimRelease => _settings.SkyrimRelease;
    public EnvironmentStateProvider EnvironmentStateProvider => _environmentStateProvider;

    // Concurrency management
    private readonly bool _isPopulatingModSettings = false;

    public bool SuppressPopupWarnings => _settings.SuppressPopupWarnings;

    // Factory fields
    private readonly ModSettingViewModel.FromModelFactory _modSettingFromModelFactory;
    private readonly ModSettingViewModel.FromMugshotPathFactory _modSettingFromMugshotPathFactory;
    private readonly ModSettingViewModel.FromModFolderFactory _modSettingFromModFolderFactory;
    private readonly ModsMenuMugshotViewModel.Factory _mugshotFactory;

    // Helpers
    public ModScanService ScanService => _scanService;

    // *** Updated Constructor Signature ***
    public ModsViewModel(Settings settings, EnvironmentStateProvider environmentStateProvider,
        NpcSelectionBarViewModel npcSelectionBar, NpcConsistencyProvider consistencyProvider,
        Lazy<MainWindowViewModel> lazyMainWindowVm, Lazy<SettingsViewModel> lazySettingsVm, Auxilliary aux,
        PluginProvider pluginProvider, BsaHandler bsaHandler,
        ModSettingViewModel.FromModelFactory modSettingFromModelFactory,
        ModSettingViewModel.FromMugshotPathFactory modSettingFromMugshotPathFactory,
        ModSettingViewModel.FromModFolderFactory modSettingFromModFolderFactory,
        ImagePacker imagePacker, ModsMenuMugshotViewModel.Factory mugshotFactory, ModScanService scanService)
    {
        _scanService = scanService;
        _settings = settings;
        _environmentStateProvider = environmentStateProvider;
        _npcSelectionBar = npcSelectionBar;
        _consistencyProvider = consistencyProvider;
        _lazyMainWindowVm = lazyMainWindowVm;
        _lazySettingsVM = lazySettingsVm;
        _aux = aux;
        _pluginProvider = pluginProvider;
        _bsaHandler = bsaHandler;
        _modSettingFromModelFactory = modSettingFromModelFactory;
        _modSettingFromMugshotPathFactory = modSettingFromMugshotPathFactory;
        _modSettingFromModFolderFactory = modSettingFromModFolderFactory;
        _imagePacker = imagePacker;
        _mugshotFactory = mugshotFactory;

        ModSettingsList.CollectionChanged += (_, _) =>
            TotalModsLoadedText = $"{ModSettingsList.Count} mod{(ModSettingsList.Count == 1 ? "" : "s")} loaded";

        RefreshAllModsCommand = ReactiveCommand.CreateFromTask(() => RefreshAllModSettingsAsync(null)).DisposeWith(_disposables);
        RefreshAllModsCommand.ThrownExceptions.Subscribe(ex => ScrollableMessageBox.ShowError($"Error refreshing all mods: {ExceptionLogger.GetExceptionStack(ex)}")).DisposeWith(_disposables);

        ShowMugshotsCommand = ReactiveCommand.CreateFromTask<ModSettingViewModel>(ShowMugshotsAsync).DisposeWith(_disposables);
        ShowMugshotsCommand.ThrownExceptions.Subscribe(ex =>
        {
            ScrollableMessageBox.ShowError($"Error loading mugshots: {ExceptionLogger.GetExceptionStack(ex)}");
            IsLoadingMugshots = false;
        }).DisposeWith(_disposables);

        CancelMugshotLoadCommand = ReactiveCommand.Create(() =>
        {
            _mugshotLoadingCts?.Cancel();
            IsLoadingMugshots = false; // Set UI state immediately for responsiveness
        }).DisposeWith(_disposables);
        CancelMugshotLoadCommand.ThrownExceptions.Subscribe(ex =>
        {
            ScrollableMessageBox.ShowError($"Error cancelling mugshot load: {ExceptionLogger.GetExceptionStack(ex)}");
        }).DisposeWith(_disposables);

        CotRKeyword = _settings.CotRKeyword;
        this.WhenAnyValue(x => x.CotRKeyword)
            .Skip(1)
            .Throttle(TimeSpan.FromMilliseconds(300))
            .Subscribe(keyword =>
            {
                _settings.CotRKeyword = keyword ?? "CotR";
            })
            .DisposeWith(_disposables);

        // --- NEW: Initialize Zoom Settings from _settings ---
        ModsViewZoomLevel =
            Math.Max(_minZoomPercentage,
                Math.Min(_maxZoomPercentage, _settings.ModsViewZoomLevel)); // Clamp initial load
        ModsViewIsZoomLocked = _settings.ModsViewIsZoomLocked;
        Debug.WriteLine(
            $"ModsViewModel.Constructor: Initial ZoomLevel: {ModsViewZoomLevel:F2}, IsZoomLocked: {ModsViewIsZoomLocked}");

        // --- NEW: Zoom Commands ---
        ZoomInModsCommand = ReactiveCommand.Create(() =>
        {
            Debug.WriteLine("ModsViewModel: ZoomInModsCommand executed.");
            ModsViewHasUserManuallyZoomed = true;
            ModsViewZoomLevel = Math.Min(_maxZoomPercentage, ModsViewZoomLevel + _zoomStepPercentage);
        }).DisposeWith(_disposables);
        ZoomOutModsCommand = ReactiveCommand.Create(() =>
        {
            Debug.WriteLine("ModsViewModel: ZoomOutModsCommand executed.");
            ModsViewHasUserManuallyZoomed = true;
            ModsViewZoomLevel = Math.Max(_minZoomPercentage, ModsViewZoomLevel - _zoomStepPercentage);
        }).DisposeWith(_disposables);
        ResetZoomModsCommand = ReactiveCommand.Create(() =>
        {
            Debug.WriteLine("ModsViewModel: ResetZoomModsCommand executed.");
            ModsViewIsZoomLocked = false;
            ModsViewHasUserManuallyZoomed = false; // This allows packer to take over
            // The key is that the VIEW needs to be told to re-evaluate its layout
            // BEFORE the packer uses the ScrollViewer's dimensions.
            // So, just signaling the subject might not be enough if the view's layout
            // isn't guaranteed to be updated first.
            // This subject will trigger RefreshMugshotImageSizes in the view.
            _refreshMugshotSizesSubject.OnNext(Unit.Default);
        }).DisposeWith(_disposables);
        // ... (exception handlers for commands) ...
        ZoomInModsCommand.ThrownExceptions
            .Subscribe(ex => Debug.WriteLine($"Error ZoomInModsCommand: {ExceptionLogger.GetExceptionStack(ex)}")).DisposeWith(_disposables);
        ZoomOutModsCommand.ThrownExceptions
            .Subscribe(ex => Debug.WriteLine($"Error ZoomOutModsCommand: {ExceptionLogger.GetExceptionStack(ex)}")).DisposeWith(_disposables);
        ResetZoomModsCommand.ThrownExceptions
            .Subscribe(ex => Debug.WriteLine($"Error ResetZoomModsCommand: {ExceptionLogger.GetExceptionStack(ex)}"))
            .DisposeWith(_disposables);

        Observable.FromEventPattern<ImagePacker.PackingCompletedEventArgs>(
                _imagePacker, nameof(ImagePacker.PackingCompleted))
            .Throttle(TimeSpan.FromMilliseconds(100))
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(evt =>
            {
                // Complete the TaskCompletionSource if we're waiting for it
                if (_packingCompletionSource != null && !_packingCompletionSource.Task.IsCompleted)
                {
                    PackingResult result = evt.EventArgs.Result;
                    _packingCompletionSource.SetResult(result);
                }

                // Then trigger async generation as before
                TriggerAsyncMugshotGeneration();
            })
            .DisposeWith(_disposables);

        // --- Source Plugin Disambiguation Logic ---
        this.WhenAnyValue(x => x.SelectedModForMugshots)
            .Select(mod => mod != null && mod.CorrespondingModKeys.Count > 1 && mod.AmbiguousNpcFormKeys.Any())
            .ToPropertyEx(this, x => x.ShowSourcePluginControls)
            .DisposeWith(_disposables);

        // Lock 3D View visibility. CurrentModNpcMugshots is cleared/refilled in
        // place (never replaced), so re-derive the per-tile watch on each change.
        // Throttled on the UI thread: the refill adds tiles one at a time, and
        // rebuilding the watch per Add would be quadratic for large mods.
        Observable.FromEventPattern<System.Collections.Specialized.NotifyCollectionChangedEventHandler,
                    System.Collections.Specialized.NotifyCollectionChangedEventArgs>(
                h => CurrentModNpcMugshots.CollectionChanged += h,
                h => CurrentModNpcMugshots.CollectionChanged -= h)
            .Select(_ => Unit.Default)
            .Throttle(TimeSpan.FromMilliseconds(100), RxApp.MainThreadScheduler)
            .StartWith(Unit.Default)
            .Select(_ =>
            {
                var tiles = CurrentModNpcMugshots.ToList();
                if (tiles.Count < 2)
                {
                    return Observable.Return(false);
                }

                return Observable.CombineLatest(tiles.Select(m => m.WhenAnyValue(x => x.IsLiveTile)))
                    .Select(states => states.Count(s => s) > 1);
            })
            .Switch()
            .DistinctUntilChanged()
            .ObserveOn(RxApp.MainThreadScheduler)
            .ToPropertyEx(this, x => x.HasMultipleLiveTiles)
            .DisposeWith(_disposables);

        this.WhenAnyValue(x => x.SelectedModForMugshots)
            .Select(mod => mod != null && mod.CorrespondingModKeys.Count > 1
                ? new ObservableCollection<ModKey>(mod.CorrespondingModKeys.OrderBy(mk => mk.FileName.String))
                : new ObservableCollection<ModKey>())
            .ToPropertyEx(this, x => x.AvailableSourcePluginsForSelectedMod)
            .DisposeWith(_disposables);

        // When SelectedModForMugshots changes, reset the SelectedSourcePluginForDisambiguation
        this.WhenAnyValue(x => x.SelectedModForMugshots)
            .Subscribe(_ => SelectedSourcePluginForDisambiguation = null) // Reset dropdown selection
            .DisposeWith(_disposables);

        // Command for setting the global source plugin
        IObservable<bool> canSetGlobalSource = this.WhenAnyValue(
            x => x.SelectedModForMugshots,
            x => x.SelectedSourcePluginForDisambiguation,
            (mod, selectedPlugin) => mod != null && selectedPlugin.HasValue && !selectedPlugin.Value.IsNull &&
                                     mod.CorrespondingModKeys.Count > 1);

        SetGlobalSourcePluginCommand = ReactiveCommand.Create(() =>
        {
            if (SelectedModForMugshots != null && SelectedSourcePluginForDisambiguation.HasValue &&
                !SelectedSourcePluginForDisambiguation.Value.IsNull)
            {
                // SetSourcePluginForAllApplicableNpcs now returns a list of changed FormKeys
                List<FormKey> changedKeys =
                    SelectedModForMugshots.SetSourcePluginForAllApplicableNpcs(SelectedSourcePluginForDisambiguation
                        .Value);

                if (changedKeys.Any())
                {
                    // Manually update the CurrentSourcePlugin for displayed mugshots
                    // This ensures their context menu checkmarks are correct without a full panel reload.
                    foreach (ModsMenuMugshotViewModel mugshotVM in CurrentModNpcMugshots)
                    {
                        if (changedKeys.Contains(mugshotVM.NpcFormKey))
                        {
                            mugshotVM.CurrentSourcePlugin = SelectedSourcePluginForDisambiguation;
                        }
                    }

                    Debug.WriteLine(
                        $"ModsViewModel: Updated CurrentSourcePlugin for {changedKeys.Count} displayed mugshots after global source set.");
                }
            }
        }, canSetGlobalSource).DisposeWith(_disposables); // canSetGlobalSource is the WhenAnyValue observable

        SetGlobalSourcePluginCommand.ThrownExceptions.Subscribe(ex =>
        {
            ScrollableMessageBox.ShowError($"Error setting global source plugin: {ExceptionLogger.GetExceptionStack(ex)}");
        }).DisposeWith(_disposables);
        // --- END: Source Plugin Disambiguation Logic ---

        // --- Setup Filter Reaction ---
        // Throttle widens when mugshot autogeneration is enabled: intermediate
        // typed strings would otherwise trigger renders for partial matches
        // that the final filter result discards.
        this.WhenAnyValue(x => x.NameFilterText, x => x.PluginFilterText, x => x.NpcSearchText,
                x => x.SelectedNpcSearchType, x => x.ShowMugshotOnlyMods)
            .Throttle(_ => Observable.Timer(
                _settings.UsePortraitCreatorFallback
                    ? TimeSpan.FromMilliseconds(500)
                    : TimeSpan.FromMilliseconds(300),
                RxApp.MainThreadScheduler))
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(_ => ApplyFilters())
            .DisposeWith(_disposables);

        this.WhenAnyValue(x => x.NameFilterText, x => x.PluginFilterText, x => x.NpcSearchText,
                x => x.SelectedNpcSearchType)
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(_ =>
            {
                if (SelectedModForMugshots != null && !ModSettingsList.Contains(SelectedModForMugshots))
                {
                    SelectedModForMugshots = null;
                    DisposeAndClearMugshots();
                }
            })
            .DisposeWith(_disposables);

        // --- NEW: Persist Zoom Settings and Trigger Refresh ---
        this.WhenAnyValue(x => x.ModsViewZoomLevel)
            .Skip(1)
            .Throttle(TimeSpan.FromMilliseconds(100))
            .Subscribe(zoom =>
            {
                bool isFromPackerUpdate = !ModsViewIsZoomLocked && !ModsViewHasUserManuallyZoomed;
                Debug.WriteLine(
                    $"ModsViewModel: ModsViewZoomLevel RAW input {zoom:F2}. IsFromPacker: {isFromPackerUpdate}, IsLocked: {ModsViewIsZoomLocked}, ManualZoom: {ModsViewHasUserManuallyZoomed}");

                double previousVmZoomLevel = _settings.ModsViewZoomLevel;
                double newClampedZoom = Math.Max(_minZoomPercentage, Math.Min(_maxZoomPercentage, zoom));

                if (Math.Abs(_settings.ModsViewZoomLevel - newClampedZoom) > 0.001)
                {
                    _settings.ModsViewZoomLevel = newClampedZoom;
                    Debug.WriteLine($"ModsViewModel: Settings.ModsViewZoomLevel updated to {newClampedZoom:F2}.");
                }

                if (Math.Abs(newClampedZoom - zoom) > 0.001)
                {
                    Debug.WriteLine(
                        $"ModsViewModel: ZoomLevel IS being clamped from {zoom:F2} to {newClampedZoom:F2}. Updating property.");
                    ModsViewZoomLevel = newClampedZoom;
                    return;
                }

                if (ModsViewIsZoomLocked || ModsViewHasUserManuallyZoomed)
                {
                    Debug.WriteLine(
                        $"ModsViewModel: ZoomLevel processed. IsLocked or ManualZoom. Triggering refresh. Value: {newClampedZoom:F2}");
                    _refreshMugshotSizesSubject.OnNext(Unit.Default);
                }
                else
                {
                    Debug.WriteLine(
                        $"ModsViewModel: ZoomLevel processed. Unlocked & not manual. No VM-initiated refresh. Value: {newClampedZoom:F2}");
                }
            })
            .DisposeWith(_disposables);

        this.WhenAnyValue(x => x.ModsViewIsZoomLocked)
            .Skip(1)
            .Subscribe(isLocked =>
            {
                Debug.WriteLine($"ModsViewModel: ModsViewIsZoomLocked changed to {isLocked}.");
                _settings.ModsViewIsZoomLocked = isLocked;
                ModsViewHasUserManuallyZoomed = false;
                Debug.WriteLine("ModsViewModel: ModsViewIsZoomLocked changed - Triggering _refreshMugshotSizesSubject.");
                _refreshMugshotSizesSubject.OnNext(Unit.Default);
            })
            .DisposeWith(_disposables);

        // MODIFIED: When SelectedModForMugshots changes, reset manual zoom state if not locked.
        this.WhenAnyValue(x => x.SelectedModForMugshots)
            .Skip(1)
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(selectedMod =>
            {
                Debug.WriteLine(
                    $"ModsViewModel: SelectedModForMugshots changed to {selectedMod?.DisplayName ?? "null"}.");
                if (!ModsViewIsZoomLocked)
                {
                    Debug.WriteLine(
                        "ModsViewModel: SelectedModForMugshots changed - Zoom not locked, setting ModsViewHasUserManuallyZoomed = false");
                    ModsViewHasUserManuallyZoomed = false;
                }
                // ShowMugshotsAsync (called when this property changes, typically via command) will trigger _refreshMugshotSizesSubject
            })
            .DisposeWith(_disposables);

        // When SelectedModForMugshots changes (which happens when ShowMugshotsCommand is executed),
        // signal a scroll request for this newly selected mod.
        this.WhenAnyValue(x => x.SelectedModForMugshots)
            .Skip(1) // Skip initial null or first value
            .ObserveOn(RxApp
                .MainThreadScheduler) // Ensure subject is updated on UI thread if needed, though OnNext is thread-safe
            .Subscribe(modToScrollTo =>
            {
                if (modToScrollTo != null)
                {
                    Debug.WriteLine(
                        $"ModsViewModel: SelectedModForMugshots changed to {modToScrollTo.DisplayName}. Signaling scroll.");
                    _requestScrollToModSubject.OnNext(modToScrollTo);
                }
                else
                {
                    _requestScrollToModSubject.OnNext(null); // Clear scroll request if selection is cleared
                }

                // Reset manual zoom flag if not locked (existing logic)
                if (!ModsViewIsZoomLocked)
                {
                    ModsViewHasUserManuallyZoomed = false;
                }
            })
            .DisposeWith(_disposables);

        this.WhenAnyValue(x => x._lazySettingsVM.Value.SelectedPatchingMode)
            .ToProperty(this, x => x.CurrentPatchingMode, out _currentPatchingMode);

        // --- NEW: Initialize Batch Action Commands ---
        BatchIncludeOutfitsCommand = ReactiveCommand.Create(() =>
        {
            const string message = "Modifying NPC outfits on an existing save can lead to NPCs unequipping their outifts entirely. Are you sure you want to enable outfit modification?";

            if (!_settings.SuppressPopupWarnings && !ScrollableMessageBox.Confirm(message, "Confirm Outfit Forwarding"))
            {
                return;
            }

            foreach (ModSettingViewModel modSetting in _allModSettingsInternal)
            {
                modSetting.IsPerformingBatchAction = true;
                modSetting.IncludeOutfits = true;
                modSetting.IsPerformingBatchAction = false;
            }
        }).DisposeWith(_disposables);

        BatchExcludeOutfitsCommand = ReactiveCommand.Create(() =>
        {
            foreach (ModSettingViewModel modSetting in _allModSettingsInternal)
            {
                modSetting.IsPerformingBatchAction = true;
                modSetting.IncludeOutfits = false;
                modSetting.IsPerformingBatchAction = false;
            }
        }).DisposeWith(_disposables);

        BatchEnableInjectedRecordsCommand = ReactiveCommand.Create(() =>
        {
            const string message = "Searching for injected records makes patching take longer, and most appearance mods don't need it. Are you sure you want to enable this for all mods?";

            if (!_settings.SuppressPopupWarnings && !ScrollableMessageBox.Confirm(message, "Confirm Injected Record Search"))
            {
                return;
            }

            foreach (ModSettingViewModel modSetting in _allModSettingsInternal)
            {
                if (modSetting.MergeInDependencyRecords)
                {
                    modSetting.IsPerformingBatchAction = true;
                    modSetting.HandleInjectedRecords = true;
                    modSetting.IsPerformingBatchAction = false;
                }
            }
        }).DisposeWith(_disposables);

        BatchDisableInjectedRecordsCommand = ReactiveCommand.Create(() =>
        {
            foreach (ModSettingViewModel modSetting in _allModSettingsInternal)
            {
                modSetting.IsPerformingBatchAction = true;
                modSetting.HandleInjectedRecords = false;
                modSetting.IsPerformingBatchAction = false;
            }
        }).DisposeWith(_disposables);

        BatchEnableMergeInCommand = ReactiveCommand.Create(() =>
        {
            foreach (ModSettingViewModel modSetting in _allModSettingsInternal)
            {
                if (!modSetting.HasAlteredMergeLogic)
                {
                    modSetting.MergeInDependencyRecords = true;
                }
            }
        }).DisposeWith(_disposables);

        BatchForceEnableMergeInCommand = ReactiveCommand.Create(() =>
        {
            const string message = "WARNING: Forcing 'Merge Dependencies' ON for all mods is not recommended.\n\n" +
                                   "This feature is intended for mods you plan to disable after patching. Merging in large mods that remain in your load order can cause patcher freezes and is unnecessary.\n\n" +
                                   "Are you sure you want to enable this for all mods, including those automatically flagged as non-appearance mods?";

            if (ScrollableMessageBox.Confirm(message, "Confirm Force Enable Merge-in"))
            {
                foreach (ModSettingViewModel modSetting in _allModSettingsInternal)
                {
                    modSetting.MergeInDependencyRecords = true;
                }
            }
        }).DisposeWith(_disposables);

        BatchDisableMergeInCommand = ReactiveCommand.Create(() =>
        {
            foreach (ModSettingViewModel modSetting in _allModSettingsInternal)
            {
                modSetting.MergeInDependencyRecords = false;
            }
        }).DisposeWith(_disposables);

        BatchEnableCopyAssetsCommand = ReactiveCommand.Create(() =>
        {
            foreach (ModSettingViewModel modSetting in _allModSettingsInternal)
            {
                modSetting.IsPerformingBatchAction = true;
                modSetting.CopyAssets = true;
                modSetting.IsPerformingBatchAction = false;
            }
        }).DisposeWith(_disposables);

        BatchDisableCopyAssetsCommand = ReactiveCommand.Create(() =>
        {
            const string message =
                "Disabling asset copying for ALL mods means only FaceGen files (.nif/.dds) will be transferred for every NPC.\n\n" +
                "It becomes your responsibility to ensure that all other required assets (meshes, textures for armor, hair, eyes, etc.) are still available, though you can disable or hide the source mod plugins.\n\n" +
                "Are you sure you want to disable asset copying for all mods?";

            if (ScrollableMessageBox.Confirm(message, "Confirm Disable All Asset Copying"))
            {
                foreach (ModSettingViewModel modSetting in _allModSettingsInternal)
                {
                    modSetting.IsPerformingBatchAction = true;
                    modSetting.CopyAssets = false;
                    modSetting.IsPerformingBatchAction = false;
                }
            }
        }).DisposeWith(_disposables);

        BatchIncludeOutfitsCommand.ThrownExceptions.Subscribe(ex => ScrollableMessageBox.ShowError($"Error including outfits: {ExceptionLogger.GetExceptionStack(ex)}")).DisposeWith(_disposables);
        BatchExcludeOutfitsCommand.ThrownExceptions.Subscribe(ex => ScrollableMessageBox.ShowError($"Error excluding outfits: {ExceptionLogger.GetExceptionStack(ex)}")).DisposeWith(_disposables);
        BatchEnableInjectedRecordsCommand.ThrownExceptions.Subscribe(ex => ScrollableMessageBox.ShowError($"Error enabling injected record handling: {ExceptionLogger.GetExceptionStack(ex)}")).DisposeWith(_disposables);
        BatchDisableInjectedRecordsCommand.ThrownExceptions.Subscribe(ex => ScrollableMessageBox.ShowError($"Error disabling injected record handling: {ExceptionLogger.GetExceptionStack(ex)}")).DisposeWith(_disposables);
        BatchEnableMergeInCommand.ThrownExceptions.Subscribe(ex => ScrollableMessageBox.ShowError($"Error enabling merge-in: {ExceptionLogger.GetExceptionStack(ex)}")).DisposeWith(_disposables);
        BatchForceEnableMergeInCommand.ThrownExceptions.Subscribe(ex => ScrollableMessageBox.ShowError($"Error force-enabling merge-in: {ExceptionLogger.GetExceptionStack(ex)}")).DisposeWith(_disposables);
        BatchDisableMergeInCommand.ThrownExceptions.Subscribe(ex => ScrollableMessageBox.ShowError($"Error disabling merge-in: {ExceptionLogger.GetExceptionStack(ex)}")).DisposeWith(_disposables);
        BatchEnableCopyAssetsCommand.ThrownExceptions.Subscribe(ex => ScrollableMessageBox.ShowError($"Error enabling asset copying: {ExceptionLogger.GetExceptionStack(ex)}")).DisposeWith(_disposables);
        BatchDisableCopyAssetsCommand.ThrownExceptions.Subscribe(ex => ScrollableMessageBox.ShowError($"Error disabling asset copying: {ExceptionLogger.GetExceptionStack(ex)}")).DisposeWith(_disposables);
        ApplyCotRKeywordCommand = ReactiveCommand.Create(ApplyCotRKeyword).DisposeWith(_disposables);
        ApplyCotRKeywordCommand.ThrownExceptions
            .Subscribe(ex => ScrollableMessageBox.ShowError($"Error applying CotR keyword: {ExceptionLogger.GetExceptionStack(ex)}"))
            .DisposeWith(_disposables);

        WriteRsvExclusionCommand = ReactiveCommand.Create(WriteRsvExclusion).DisposeWith(_disposables);
        WriteRsvExclusionCommand.ThrownExceptions
            .Subscribe(ex => ScrollableMessageBox.ShowError($"Error writing RSV exclusion: {ExceptionLogger.GetExceptionStack(ex)}"))
            .DisposeWith(_disposables);

        ApplyFilters(); // Apply initial filter
    }

    private void TriggerAsyncMugshotGeneration()
    {
        // Always runs on the UI thread (the PackingCompleted subscription is
        // ObserveOn(MainThreadScheduler)), so the per-load batch state below is
        // accessed single-threaded — no lock needed except the Interlocked
        // counter the worker tasks decrement.
        MugshotGenerationBatch? batch = _mugshotGenerationBatch;
        if (batch == null || batch.Token.IsCancellationRequested)
        {
            return;
        }

        if (CurrentModNpcMugshots == null || CurrentModNpcMugshots.Count == 0)
        {
            return;
        }

        // Collect placeholder tiles not already kicked for THIS load. The packer
        // raises PackingCompleted more than once per load (initial pack, then
        // again whenever it re-runs — e.g. the vertical scrollbar appearing as a
        // large mod's tiles fill changes the viewport width), and the large-mod
        // population path adds tiles in batches after the first pack. The Kicked
        // set makes each tile fire exactly once while still letting these later
        // calls pick up newly-added tiles.
        var newTiles = new List<ModsMenuMugshotViewModel>();
        foreach (ModsMenuMugshotViewModel vm in CurrentModNpcMugshots)
        {
            // Live tiles render themselves — no image generation applies.
            if (vm.IsLiveTile)
            {
                continue;
            }

            if (!vm.HasMugshot && batch.Kicked.Add(vm))
            {
                newTiles.Add(vm);
            }
        }
        if (newTiles.Count == 0)
        {
            // Nothing new to generate. If nothing is in flight either (e.g. a
            // mod whose tiles are all already curated/cached), the load is done
            // — clear the flag ShowMugshotsAsync set so the Cancel button hides.
            if (Volatile.Read(ref batch.ActiveCount) == 0)
            {
                IsLoadingMugshots = false;
            }

            return;
        }

        Debug.WriteLine($"Mods Menu: kicking bounded generation for {newTiles.Count} new tile(s).");

        // ActiveCount drives IsLoadingMugshots (and thus the Cancel button's
        // visibility): it stays up until every kicked tile completes, across all
        // the repeated trigger calls above — previously the button vanished as
        // soon as population finished, while generation was still running.
        Interlocked.Add(ref batch.ActiveCount, newTiles.Count);
        IsLoadingMugshots = true;

        foreach (ModsMenuMugshotViewModel mugshotVM in newTiles)
        {
            ModsMenuMugshotViewModel vmCapture = mugshotVM;
            // Per-tile worker. Bound the fan-out via the load's shared gate:
            // each tile blocks on WaitAsync before LoadRealImageAsync sets
            // IsLoading=true, so only MaxParallelPortraitRenders tiles spin /
            // run their pipeline at once even though hundreds are queued. Token
            // is NOT passed to Task.Run so the body always runs and the finally
            // decrements the counter even when cancelled before acquiring.
            _ = Task.Run(async () =>
            {
                bool acquired = false;
                try
                {
                    await batch.Gate.WaitAsync(batch.Token);
                    acquired = true;
                    await vmCapture.LoadRealImageAsync();
                }
                catch (OperationCanceledException) { /* load superseded */ }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Mugshot generation failed: {ExceptionLogger.GetExceptionStack(ex)}");
                }
                finally
                {
                    if (acquired)
                    {
                        batch.Gate.Release();
                    }

                    OnTileGenerationComplete(batch);
                }
            });
        }
    }

    /// <summary>Decrements the batch's in-flight counter; when it reaches zero
    /// the whole load's generation is done. Clears <see cref="IsLoadingMugshots"/>
    /// (hiding the Cancel button) and fires one final packer pass so the
    /// freshly-generated mugshots — displayed at their placeholder's size until
    /// now (see ModsMenuMugshotViewModel.SetImageSource) — adopt their correct packed
    /// size. Guards on the batch's own token so a superseded load (new mod
    /// selected) doesn't clobber the current one's loading state.</summary>
    private void OnTileGenerationComplete(MugshotGenerationBatch batch)
    {
        if (Interlocked.Decrement(ref batch.ActiveCount) != 0)
        {
            return;
        }

        Application.Current.Dispatcher.InvokeAsync(() =>
        {
            if (batch.Token.IsCancellationRequested)
            {
                return;
            }
            // Another trigger may have queued more tiles between our decrement
            // and this dispatch (staggered large-mod population); if so, leave
            // the loading state up — that batch will clear it when it finishes.
            if (Volatile.Read(ref batch.ActiveCount) != 0)
            {
                return;
            }

            IsLoadingMugshots = false;
            _refreshMugshotSizesSubject.OnNext(Unit.Default);
        });
    }

    /// <summary>Per-load generation state, recreated by ShowMugshotsAsync. Lets
    /// in-flight worker tasks from a superseded load operate on their own
    /// counter/gate/kicked-set instead of corrupting the new load's.</summary>
    private sealed class MugshotGenerationBatch
    {
        public required SemaphoreSlim Gate { get; init; }
        public required CancellationToken Token { get; init; }
        public readonly HashSet<ModsMenuMugshotViewModel> Kicked = new();
        public int ActiveCount;
    }

    /// <summary>
    /// Adds a new ModSettingViewModel (typically created by Unlink operation) to the internal list
    /// and refreshes dependent UI.
    /// </summary>
    public async Task AddAndRefreshModSettingAsync(ModSettingViewModel newVm)
    {
        if (newVm == null || _allModSettingsInternal.Any(vm =>
                vm.DisplayName.Equals(newVm.DisplayName, StringComparison.OrdinalIgnoreCase)))
        {
            Debug.WriteLine(
                $"ModsViewModel: Not adding VM '{newVm?.DisplayName}' either because it's null or a VM with that DisplayName already exists.");
            // Optionally, if it exists, consider merging properties, but for unlink, it should be a new entry.
            return;
        }

        _allModSettingsInternal.Add(newVm);
        // Re-sort the internal list by DisplayName
        SortVMsInPlace();

        // Recalculate its mugshot validity (it might be a new mugshot-only entry)
        RecalculateMugshotValidity(newVm);

        // Refresh the filtered list in the UI
        ApplyFilters();

        // Asynchronously refresh its NPC lists if it might have mod data (though unlink usually makes it mugshot-only)
        // For a new mugshot-only entry, RefreshNpcLists won't find much, but it's harmless.

        (Dictionary<string, HashSet<string>> allFaceGenLooseFiles, Dictionary<string, HashSet<string>> allFaceGenBsaFiles) faceGenCache = await CacheFaceGenPathsOnLoadAsync(new[] { newVm }, null);

        var modFolderPaths = newVm.CorrespondingFolderPaths.ToHashSet();
        HashSet<ISkyrimModGetter> plugins =
            _pluginProvider.LoadPlugins(newVm.CorrespondingModKeys, modFolderPaths, out HashSet<string>? loadedPaths);
        await Task.Run(() => newVm.RefreshNpcLists(faceGenCache.allFaceGenLooseFiles, faceGenCache.allFaceGenBsaFiles, plugins, _settings.LocalizationLanguage));
        newVm.ScanForWigs(plugins);
        _pluginProvider.UnloadPlugins(loadedPaths);

        await ScanForBaseGameAssetPathsAsync(newVm);
    }

    /// <summary>
    /// Scans a mod's loose folders and its own BSAs for asset files that sit at base game /
    /// Creation Club asset paths (excluding FaceGen, which is inherently per-NPC), and stores
    /// the result on the VM (<see cref="ModSettingViewModel.HasBaseGameAssetPaths"/> /
    /// <see cref="ModSettingViewModel.BaseGameAssetPathCount"/>, persisted via the model). The result
    /// only controls whether the "Overwrite Base Game Assets" checkbox is shown in the Mods
    /// menu — the patcher's skip decision is a live path test that never depends on this scan,
    /// so a stale result can't cause wrong copying. Deliberately NOT run on every launch (it
    /// enumerates the mod's whole folder tree): it runs on import, on refresh, and once via the
    /// 2.2.2 migration.
    /// </summary>
    public Task ScanForBaseGameAssetPathsAsync(ModSettingViewModel? vm)
    {
        if (vm == null)
        {
            return Task.CompletedTask;
        }

        return ScanBaseGameAssetsAsync(vm);
    }

    private async Task ScanBaseGameAssetsAsync(ModSettingViewModel vm)
    {
        ModScanEntry entry = vm.ToScanEntry();
        await _scanService.ScanForBaseGameAssetPathsAsync(entry);
        vm.ApplyScanEntry(entry);
    }

    /// <summary>
    /// Sorts the main mod settings list alphabetically (except for base game and CC content) in-place
    /// </summary>
    public void SortVMsInPlace()
    {
        List<ModSettingViewModel> sorted = ModScanService.SortReservedFirst(_allModSettingsInternal, vm => vm.DisplayName);
        _allModSettingsInternal.Clear();
        _allModSettingsInternal.AddRange(sorted);
    }

    /// <summary>
    /// Requests the NpcSelectionBarViewModel to refresh its current NPC's appearance sources.
    /// </summary>
    public void RequestNpcSelectionBarRefreshView()
    {
        // This relies on NpcSelectionBarViewModel being accessible, e.g., if injected or via a message bus.
        // Assuming _npcSelectionBar is the injected instance.
        _npcSelectionBar?.RefreshCurrentNpcAppearanceSources();
    }

    /// <summary>A mod's Templated NPCs override changed — the NPC list's red template-conflict
    /// marks depend on it.</summary>
    public void RequestTemplateIndicatorRecalculation()
    {
        _npcSelectionBar?.RecalculateAllAppModTemplateIndicators();
    }

    /// <summary>
    /// Forces the right-hand mugshot panel to rebuild its per-mugshot VMs for
    /// the currently-selected mod. Each rebuilt VM re-walks
    /// <see cref="Settings.MugshotSourcePriority"/> at load time, so callers
    /// use this to make priority changes made on another tab visible on return.
    /// </summary>
    public void RefreshCurrentModMugshots()
    {
        if (SelectedModForMugshots != null)
        {
            ShowMugshotsCommand.Execute(SelectedModForMugshots).Subscribe().DisposeWith(_disposables);
        }
    }

    // In ModsViewModel.cs

    // Disposes every mugshot tile before clearing the collection. Each
    // ModsMenuMugshotViewModel holds a frozen BitmapImage and a subscription to the
    // SingleInstance NpcConsistencyProvider, so a bare Clear() orphans the tiles
    // while the singleton keeps them rooted -- leaking the bitmaps. Route every
    // clear of CurrentModNpcMugshots through here so no site can bypass disposal.
    private void DisposeAndClearMugshots()
    {
        CurrentModNpcMugshots.ForEach(vm => vm.Dispose());
        CurrentModNpcMugshots.Clear();
    }

    private Task ShowMugshotsAsync(ModSettingViewModel selectedModSetting)
    {
        _mugshotLoadingCts?.Cancel();
        _mugshotLoadingCts?.Dispose(); // workers capture the token/batch, not the source
        _mugshotLoadingCts = new CancellationTokenSource();
        CancellationToken token = _mugshotLoadingCts.Token;

        if (selectedModSetting == null)
        {
            SelectedModForMugshots = null;
            DisposeAndClearMugshots();
            return Task.CompletedTask;
        }

        IsLoadingMugshots = true;
        SelectedModForMugshots = selectedModSetting;
        DisposeAndClearMugshots();

        // Fresh generation batch for this load. Sized to MaxParallelPortraitRenders
        // (the renderer's effective ceiling). Worker tasks capture this instance, so
        // a superseded load's stragglers can't corrupt the new load's counter/gate.
        int maxParallel = Math.Max(1, _settings.MaxParallelPortraitRenders);
        _mugshotGenerationBatch = new MugshotGenerationBatch
        {
            Gate = new SemaphoreSlim(maxParallel, maxParallel),
            Token = token,
        };

        if (!ModsViewIsZoomLocked)
        {
            ModsViewHasUserManuallyZoomed = false;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                // --- REVISED Phase 1: Cancellable Data Gathering ---
                var mugshotData = new List<(string ImagePath, FormKey NpcFormKey, string NpcDisplayName)>();

                // 1. Pre-scan and cache all existing mugshot file paths for this mod into a lookup dictionary.
                //    Mods view shows mugshots from any source the user has on disk for this mod:
                //    user-configured MugShotFolderPaths (curated), plus the per-mod AutoGen and
                //    FaceFinder cache folders. NPC2's main mugshot index only tracks curated paths;
                //    the fallback folders are scanned here independently so this view can still
                //    surface generated images without polluting the user's persisted MugShotFolderPaths.
                var existingMugshots = new Dictionary<FormKey, string>();
                IEnumerable<string> candidateFolders = (selectedModSetting.MugShotFolderPaths ?? Enumerable.Empty<string>())
                    .Concat(new[]
                    {
                    BatchMugshotGenerator.GetAutoGenModFolder(_settings, selectedModSetting.DisplayName),
                    BatchMugshotGenerator.GetFaceFinderModFolder(_settings, selectedModSetting.DisplayName),
                    });

                var validFolders = candidateFolders
                    .Where(p => !string.IsNullOrWhiteSpace(p))
                    .Select(p => p.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Where(Directory.Exists)
                    .ToList();

                if (validFolders.Any())
                {
                    IEnumerable<string> imageFiles = validFolders
                        .SelectMany(folder => Directory.EnumerateFiles(folder, "*.*", SearchOption.AllDirectories))
                        .Where(f => ModScanService.MugshotNameRegex.IsMatch(Path.GetFileName(f)));

                    foreach (string? imagePath in imageFiles)
                    {
                        if (token.IsCancellationRequested)
                        {
                            break;
                        }

                        if (ModScanService.TryParseMugshotFormKey(imagePath, out FormKey npcFormKey) && !existingMugshots.ContainsKey(npcFormKey))
                        {
                            existingMugshots[npcFormKey] = imagePath;
                        }
                    }
                }
                if (token.IsCancellationRequested)
                {
                    return;
                }

                // 2. Iterate through ALL NPCs that belong to this mod.
                foreach ((FormKey npcFormKey, string? npcDisplayName) in selectedModSetting.NpcFormKeysToDisplayName)
                {
                    if (token.IsCancellationRequested)
                    {
                        break;
                    }

                    // 3. For each NPC, use its real image path if it exists in our lookup, otherwise use the placeholder.
                    //    This ensures every NPC gets an entry.
                    if (existingMugshots.TryGetValue(npcFormKey, out string? imagePath))
                    {
                        mugshotData.Add((imagePath, npcFormKey, npcDisplayName));
                    }
                    else
                    {
                        mugshotData.Add((FullPlaceholderPath, npcFormKey, npcDisplayName));
                    }
                }

                if (token.IsCancellationRequested || !mugshotData.Any())
                {
                    await Application.Current.Dispatcher.InvokeAsync(() => IsLoadingMugshots = false, System.Windows.Threading.DispatcherPriority.Normal, token);
                    return;
                }

                // --- Phase 2: UI Population with Correct Sizing ---
                int maxToFit = _settings.MaxMugshotsToFit;

                // Sort all data once by name before processing
                var sortedMugshotData = mugshotData.OrderBy(d => d.NpcDisplayName).ToList();

                if (sortedMugshotData.Count <= maxToFit)
                {
                    // ALGORITHM 1: Small Mod - Load all at once, then resize.
                    var vms = sortedMugshotData
                        .Select(data => CreateMugshotVmFromData(selectedModSetting, data.ImagePath, data.NpcFormKey, data.NpcDisplayName, token))
                        .ToList();

                    await Application.Current.Dispatcher.InvokeAsync(() =>
                    {
                        if (token.IsCancellationRequested)
                        {
                            return;
                        }

                        foreach (ModsMenuMugshotViewModel? vm in vms)
                        {
                            CurrentModNpcMugshots.Add(vm);
                        }

                        _refreshMugshotSizesSubject.OnNext(Unit.Default); // Resize the entire batch
                    }, System.Windows.Threading.DispatcherPriority.Normal, token);
                }
                else
                {
                    // ALGORITHM 2: Large Mod - Two-phase loading to prevent layout issues.

                    // 2a: Sizing Phase
                    var firstChunkData = sortedMugshotData.Take(maxToFit).ToList();
                    var firstChunkVMs = firstChunkData.Select(data => CreateMugshotVmFromData(selectedModSetting, data.ImagePath, data.NpcFormKey, data.NpcDisplayName, token)).ToList();

                    _packingCompletionSource = new TaskCompletionSource<PackingResult>();

                    // Add the first batch to the UI and trigger the resize calculation
                    await Application.Current.Dispatcher.InvokeAsync(() =>
                    {
                        if (token.IsCancellationRequested)
                        {
                            return;
                        }

                        foreach (ModsMenuMugshotViewModel? vm in firstChunkVMs)
                        {
                            CurrentModNpcMugshots.Add(vm);
                        }

                        _refreshMugshotSizesSubject.OnNext(Unit.Default);
                    }, System.Windows.Threading.DispatcherPriority.Normal, token);

                    // Asynchronously wait for the UI to report back with the definitive calculated size
                    PackingResult result = await _packingCompletionSource.Task;
                    if (token.IsCancellationRequested)
                    {
                        return;
                    }

                    // 2b: Population Phase
                    IEnumerable<(string ImagePath, FormKey NpcFormKey, string NpcDisplayName)> remainingData = sortedMugshotData.Skip(maxToFit);
                    const int batchSize = 100;
                    var batchVms = new List<ModsMenuMugshotViewModel>(batchSize);

                    foreach ((string ImagePath, FormKey NpcFormKey, string NpcDisplayName) data in remainingData)
                    {
                        if (token.IsCancellationRequested)
                        {
                            break;
                        }

                        ModsMenuMugshotViewModel vm = CreateMugshotVmFromData(selectedModSetting, data.ImagePath, data.NpcFormKey, data.NpcDisplayName, token);

                        // CRITICAL: Apply the definitive size BEFORE adding to the UI
                        if (result.DefinitiveWidth > 0 && result.DefinitiveHeight > 0)
                        {
                            vm.ImageWidth = result.DefinitiveWidth;
                            vm.ImageHeight = result.DefinitiveHeight;
                        }

                        batchVms.Add(vm);

                        if (batchVms.Count >= batchSize)
                        {
                            await Application.Current.Dispatcher.InvokeAsync(() =>
                            {
                                if (!token.IsCancellationRequested)
                                {
                                    foreach (ModsMenuMugshotViewModel item in batchVms)
                                    {
                                        CurrentModNpcMugshots.Add(item);
                                    }
                                }
                            }, System.Windows.Threading.DispatcherPriority.Normal, token);
                            batchVms.Clear();
                            await Task.Yield(); // Allow UI to remain responsive
                        }
                    }

                    // Add the final batch
                    if (batchVms.Any() && !token.IsCancellationRequested)
                    {
                        await Application.Current.Dispatcher.InvokeAsync(() =>
                        {
                            foreach (ModsMenuMugshotViewModel item in batchVms)
                            {
                                CurrentModNpcMugshots.Add(item);
                            }
                        }, System.Windows.Threading.DispatcherPriority.Normal, token);
                    }
                }
            }
            catch (TaskCanceledException) { /* Suppress cancellation error */ }
            catch (Exception ex)
            {
                // Population failed, so TriggerAsyncMugshotGeneration won't run to
                // clear the flag — clear it here so the Cancel button doesn't hang.
                await Application.Current.Dispatcher.InvokeAsync(() =>
                {
                    IsLoadingMugshots = false;
                    ScrollableMessageBox.ShowWarning($"Failed to load mugshot data for {selectedModSetting.DisplayName}:\n{ExceptionLogger.GetExceptionStack(ex)}", "Mugshot Load Error");
                });
            }
            // NOTE: no finally clearing IsLoadingMugshots here. On the success path
            // generation outlives population — OnTileGenerationComplete clears the
            // flag (and runs the final repack) once the last tile finishes.
        }, token);

        return Task.CompletedTask;
    }

    // Helper method used by both algorithms
    private ModsMenuMugshotViewModel CreateMugshotVmFromData(ModSettingViewModel modSetting, string imagePath, FormKey npcFormKey, string npcDisplayName, CancellationToken token)
    {
        bool isAmbiguous = modSetting.AmbiguousNpcFormKeys.Contains(npcFormKey);
        List<ModKey> availableModKeys = modSetting.AvailablePluginsForNpcs.TryGetValue(npcFormKey, out List<ModKey>? keys) ? keys : new List<ModKey>();
        ModKey? currentSource = modSetting.NpcPluginDisambiguation.TryGetValue(npcFormKey, out ModKey source) ? (ModKey?)source : availableModKeys.FirstOrDefault();

        ModsMenuMugshotViewModel vm = _mugshotFactory(
            imagePath,
            npcFormKey,
            npcDisplayName,
            this,
            isAmbiguous,
            availableModKeys,
            currentSource,
            modSetting,
            token
        );

        return vm;
    }

    // --- NEW or MODIFIED IF NEEDED: Dispose method for cleaning up subscriptions ---
    public void Dispose() // If ModsViewModel needs to be disposable
    {
        _disposables.Dispose();
        DisposeAndClearMugshots();
        _mugshotLoadingCts?.Cancel();
        _mugshotLoadingCts?.Dispose();
        _requestScrollToModSubject.Dispose(); // Dispose the subject
    }

    // *** NEW: Method to handle navigation triggered by ModsMenuMugshotViewModel ***
    // In ModsViewModel.cs
    public void NavigateToNpc(FormKey npcFormKey)
    {
        _lazyMainWindowVm.Value.IsNpcsTabSelected = true;

        // Use a slightly longer initial delay to ensure tab switch UI operations can start
        RxApp.MainThreadScheduler.Schedule(TimeSpan.FromMilliseconds(100), () =>
        {
            NpcsMenuSelectionViewModel? npcToSelect = _npcSelectionBar.AllNpcs.FirstOrDefault(npc => npc.NpcFormKey == npcFormKey);
            if (npcToSelect != null)
            {
                Debug.WriteLine(
                    $"ModsViewModel.NavigateToNpc: Found NPC {npcToSelect.DisplayName}. Initiating navigation sequence.");
                _npcSelectionBar.IsProgrammaticNavigationInProgress = true; // Set flag BEFORE clearing filters

                // Clear filters. This will reactively trigger _npcSelectionBar.ApplyFilter.
                // ApplyFilter will see IsProgrammaticNavigationInProgress = true and will NOT auto-select.
                _npcSelectionBar.SearchText1 = "";
                _npcSelectionBar.SearchText2 = "";
                _npcSelectionBar.SearchText3 = "";

                // Schedule the explicit selection and scroll signal to occur *after*
                // the filter clearing has triggered ApplyFilter and ApplyFilter has updated FilteredNpcs.
                // The WhenAnyValue for filters in NpcSelectionBarViewModel is throttled by 300ms.
                // So, we schedule this for slightly after that throttle period.
                RxApp.MainThreadScheduler.Schedule(TimeSpan.FromMilliseconds(350), () =>
                {
                    Debug.WriteLine(
                        $"ModsViewModel.NavigateToNpc: Attempting to explicitly select {npcToSelect.DisplayName}.");

                    // It's possible FilteredNpcs doesn't contain npcToSelect if ApplyFilter somehow
                    // didn't include it (e.g., if ApplyFilter was triggered by something else very quickly).
                    // A safeguard: if target not in list, ApplyFilter again (though this should be rare with blank filters).
                    if (!_npcSelectionBar.FilteredNpcs.Contains(npcToSelect))
                    {
                        Debug.WriteLine(
                            $"ModsViewModel.NavigateToNpc: Target {npcToSelect.DisplayName} not in FilteredNpcs. Re-applying filter.");
                        // This ApplyFilter will also see IsProgrammaticNavigationInProgress = true.
                        // EnsureNpcVisible also undoes the template-tree options (hidden / collapsed).
                        _npcSelectionBar.EnsureNpcVisible(npcToSelect);
                        // Give this ApplyFilter a moment if it was needed.
                        RxApp.MainThreadScheduler.Schedule(TimeSpan.FromMilliseconds(50), SelectAndSignal);
                    }
                    else
                    {
                        SelectAndSignal();
                    }

                    void SelectAndSignal()
                    {
                        _npcSelectionBar.SelectedNpc = npcToSelect; // Explicitly set the selection
                        Debug.WriteLine(
                            $"ModsViewModel.NavigateToNpc: _npcSelectionBar.SelectedNpc explicitly set to {npcToSelect.DisplayName}.");

                        // Schedule the scroll signal with a small delay for the selection to bind in the UI
                        RxApp.MainThreadScheduler.Schedule(TimeSpan.FromMilliseconds(5), () =>
                        {
                            if (_npcSelectionBar.SelectedNpc == npcToSelect) // Final check
                            {
                                Debug.WriteLine(
                                    $"ModsViewModel.NavigateToNpc: Signaling scroll for {npcToSelect.DisplayName}.");
                                _npcSelectionBar.SignalScrollToNpc(npcToSelect);
                            }
                            else
                            {
                                Debug.WriteLine(
                                    $"ModsViewModel.NavigateToNpc: ERROR - SelectedNpc is now '{_npcSelectionBar.SelectedNpc?.DisplayName ?? "null"}' " +
                                    $"but expected '{npcToSelect.DisplayName}' before signaling scroll. Scroll aborted.");
                            }

                            // Reset the flag AFTER all operations related to this navigation are complete.
                            _npcSelectionBar.IsProgrammaticNavigationInProgress = false;
                            Debug.WriteLine(
                                $"ModsViewModel.NavigateToNpc: IsProgrammaticNavigationInProgress set to false for {npcToSelect.DisplayName}.");
                        });
                    }
                });
            }
            else
            {
                ScrollableMessageBox.ShowWarning(
                    $"Could not find NPC with FormKey {npcFormKey} in the main NPC list.", "NPC Not Found");
                // Ensure flag is reset even if NPC not found.
                if (_npcSelectionBar != null)
                {
                    _npcSelectionBar.IsProgrammaticNavigationInProgress = false;
                }
            }
        });
    }

    // RecalculateMugshotValidity now sets ModSettingViewModel.HasValidMugshots
    // based on whether *actual* mugshots can be found for its defined NPCs.
    public void RecalculateMugshotValidity(ModSettingViewModel modSetting)
    {
        modSetting.HasValidMugshots =
            CheckMugshotValidity(modSetting.MugShotFolderPaths); // Pass the ModSettingViewModel itself
        // If this was the selected mod, refresh the right panel
        if (SelectedModForMugshots == modSetting)
        {
            // Re-run ShowMugshotsAsync to reflect potential change from real to placeholder or vice-versa
            ShowMugshotsCommand.Execute(modSetting).Subscribe().DisposeWith(_disposables);
        }
    }

    private bool CheckMugshotValidity(IEnumerable<string>? mugshotFolderPaths)
    {
        if (mugshotFolderPaths is null)
        {
            return false;
        }

        foreach (string raw in mugshotFolderPaths)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            string path = raw.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (!Directory.Exists(path))
            {
                continue;
            }

            try
            {
                // Valid if ANY file matches 8-hex + image extension AND sits in a plugin-like folder
                bool anyValid = Directory.EnumerateFiles(path, "*.*", SearchOption.AllDirectories)
                    .Any(f =>
                    {
                        string fileName = Path.GetFileName(f);
                        if (!ModScanService.MugshotNameRegex.IsMatch(fileName))
                        {
                            return false;
                        }

                        string parent = new FileInfo(f).Directory?.Name ?? string.Empty;

                        // Prefer strict plugin-like names; keep your old lenient check as fallback
                        return parent.EndsWith(".esp", StringComparison.OrdinalIgnoreCase)
                               || parent.EndsWith(".esm", StringComparison.OrdinalIgnoreCase)
                               || parent.EndsWith(".esl", StringComparison.OrdinalIgnoreCase)
                               || parent.Contains('.'); // fallback to previous behavior
                    });

                if (anyValid)
                {
                    return true; // short-circuit: any folder passing makes the whole set valid
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error checking mugshot validity for path {path}: {ExceptionLogger.GetExceptionStack(ex)}");
                // keep scanning other folders
            }
        }

        return false;
    }

    public async Task PopulateModSettingsAsync(SplashScreenViewModel? splashReporter)
    {
        IsLoadingNpcData = true;
        var warnings = new List<string>();
        try
        {
            ModScanResult result = await _scanService.PopulateAsync(
                splashReporter == null ? null : new SplashModScanReporter(splashReporter));
            warnings.AddRange(result.Warnings);
            foreach (ModSettingViewModel oldVm in _allModSettingsInternal)
            {
                oldVm.Dispose();
            }

            _allModSettingsInternal.Clear();
            _allModSettingsInternal.AddRange(result.Entries.Select(entry => ModSettingViewModel.FromScanEntry(_modSettingFromModelFactory, entry, this)));
        }
        catch (Exception ex)
        {
            StartupLogger.Log($"Mod population error: {ExceptionLogger.GetExceptionStack(ex)}", "ERROR");
            if (_allModSettingsInternal.Count == 0)
            {
                _allModSettingsInternal.AddRange(_settings.ModSettings.Select(model => _modSettingFromModelFactory(model, this)));
            }

            throw;
        }
        finally
        {
            try
            {
                splashReporter?.UpdateStep("Finalizing mod settings...");
                await FinalizeAndApplySettingsOnUI(warnings);
            }
            catch (Exception ex)
            {
                StartupLogger.Log($"FinalizeAndApplySettingsOnUI failed: {ExceptionLogger.GetExceptionStack(ex)}", "ERROR");
            }

            splashReporter?.UpdateStep("Mod settings populated.");
        }
    }

    public async Task<(bool Success, string FailureReason)> RefreshSingleModSettingAsync(ModSettingViewModel vmToRefresh)
    {
        if (vmToRefresh == null)
        {
            return (false, "VM is null");
        }

        // Clear this mod's analysis logs up front rather than after the analysis: both of the paths
        // below that DROP the mod (own patch output, and nothing appearance-like left) return before
        // RefreshNpcLists runs, so cleanup placed at the end would never fire for exactly the mods
        // whose logs most need to go. LoadingErrors is covered too because its writers append —
        // without this, a re-run stacks a fresh stack trace on top of the last one indefinitely.
        AnalysisLogCleaner.ClearForMod(vmToRefresh.DisplayName);

        // If this entry's folder is this app's own patch output (identified by the NPC_Token.json marker),
        // it must not be treated as an appearance mod, even though the output plugin contains NPC + FaceGen
        // data by content. Evict it here so a Refresh drops an entry that was adopted before the marker
        // existed; the content-based classification below would otherwise always keep it. Auto-generated
        // entries (Base Game / Creation Club) carry no folder paths and are unaffected.
        if (!vmToRefresh.IsAutoGenerated && ModScanService.FolderPathsContainOwnOutputToken(vmToRefresh.CorrespondingFolderPaths))
        {
            foreach (string path in vmToRefresh.CorrespondingFolderPaths)
            {
                if (!string.IsNullOrWhiteSpace(path))
                {
                    _settings.CachedNonAppearanceMods.TryAdd(path, ModScanService.OwnOutputFailureReason);
                }
            }
            Debug.WriteLine($"[Refresh:{vmToRefresh.DisplayName}] REMOVING mod: folder is this app's own output (NPC_Token.json present).");
            RemoveModSetting(vmToRefresh);
            return (false, ModScanService.OwnOutputFailureReason);
        }

        // The appearance classification is keyed by ModKey against the current load order; drop any cached
        // verdicts so a refresh after an environment change re-evaluates against the live state.
        _scanService.ResetCaches();

        string dbgTag = $"[Refresh:{vmToRefresh.DisplayName}]";
        Debug.WriteLine($"{dbgTag} === Refresh start ===");
        Debug.WriteLine($"{dbgTag} Folder paths ({vmToRefresh.CorrespondingFolderPaths.Count}): {string.Join(" | ", vmToRefresh.CorrespondingFolderPaths)}");
        Debug.WriteLine($"{dbgTag} Mugshot paths ({vmToRefresh.MugShotFolderPaths.Count}): {string.Join(" | ", vmToRefresh.MugShotFolderPaths)}");
        Debug.WriteLine($"{dbgTag} ModKeys before update ({vmToRefresh.CorrespondingModKeys.Count}): {string.Join(", ", vmToRefresh.CorrespondingModKeys.Select(k => k.FileName))}");
        Debug.WriteLine($"{dbgTag} ResourceOnlyModKeys before update ({vmToRefresh.ResourceOnlyModKeys.Count}): {string.Join(", ", vmToRefresh.ResourceOnlyModKeys.Select(k => k.FileName))}");

        // 1. Generate caches for the specific mod being refreshed.
        (Dictionary<string, HashSet<string>> allFaceGenLooseFiles, Dictionary<string, HashSet<string>> allFaceGenBsaFiles) faceGenCache = await CacheFaceGenPathsOnLoadAsync(new[] { vmToRefresh }, null); // No splash screen
        // The type check below has always asked "did the loose cache find anything?", and the loose cache used
        // to hold every mesh/texture the folders ship. The targeted cache holds FaceGen only, so the original
        // question gets its own early-exiting probe, over the same folders the cache was built from (master
        // discovery below may still add folders).
        bool hasLooseMeshesOrTextures = FaceGenDiscovery.UseLegacyImplementation
            ? faceGenCache.allFaceGenLooseFiles.Any()
            : FaceGenDiscovery.AnyLooseMeshOrTexture(vmToRefresh.CorrespondingFolderPaths.ToList());
        int faceGenLooseCount = faceGenCache.allFaceGenLooseFiles.Sum(kvp => kvp.Value.Count);
        int faceGenBsaCount = faceGenCache.allFaceGenBsaFiles.TryGetValue(vmToRefresh.DisplayName, out HashSet<string>? bsaSet) ? bsaSet.Count : 0;
        Debug.WriteLine($"{dbgTag} FaceGen cache: loose={faceGenLooseCount}, bsa={faceGenBsaCount}");

        // 2. Update the mod keys based on current folder contents
        vmToRefresh.UpdateCorrespondingModKeys();
        Debug.WriteLine($"{dbgTag} ModKeys after update ({vmToRefresh.CorrespondingModKeys.Count}): {string.Join(", ", vmToRefresh.CorrespondingModKeys.Select(k => k.FileName))}");
        Debug.WriteLine($"{dbgTag} ResourceOnlyModKeys after update ({vmToRefresh.ResourceOnlyModKeys.Count}): {string.Join(", ", vmToRefresh.ResourceOnlyModKeys.Select(k => k.FileName))}");

        // Find and add any missing masters before proceeding with analysis.
        if (!string.IsNullOrWhiteSpace(_settings.ModsFolder) && Directory.Exists(_settings.ModsFolder))
        {
            var allModDirectories = Directory.EnumerateDirectories(_settings.ModsFolder).ToList();
            var warnings = new ConcurrentBag<InitializationWarning>(); // Warnings will be logged to debug output.
            FindAndAddMissingMasters(vmToRefresh, allModDirectories, warnings);
            if (warnings.Any())
            {
                Debug.WriteLine(
                    $"Warnings during master discovery for '{vmToRefresh.DisplayName}':\n{string.Join("\n", warnings)}");
            }
        }

        // 3. Load the necessary plugins for this mod
        var modFolderPathsForVm = vmToRefresh.CorrespondingFolderPaths.ToHashSet(StringComparer.OrdinalIgnoreCase);
        HashSet<ISkyrimModGetter> plugins = _pluginProvider.LoadPlugins(vmToRefresh.CorrespondingModKeys, modFolderPathsForVm, out HashSet<string>? loadedPluginPaths);
        Debug.WriteLine($"{dbgTag} Loaded {plugins.Count} plugin(s): {string.Join(", ", plugins.Select(p => $"{p.ModKey.FileName}(npcs={p.Npcs.Count})"))}");
        Debug.WriteLine($"{dbgTag} Loaded plugin paths: {string.Join(" | ", loadedPluginPaths)}");

        try
        {
            var originalContainedNpcs = vmToRefresh.NpcFormKeysToDisplayName.Keys.ToHashSet();

            // 4a. Re-evaluate the mod's fundamental type (Appearance vs. Non-Appearance)

            // Step 1: Check if plugins provide appearance data
            bool hasAppearancePlugins = false;
            if (vmToRefresh.CorrespondingModKeys.Any())
            {
                hasAppearancePlugins =
                    await _scanService.ContainsAppearancePluginsAsync(vmToRefresh.CorrespondingModKeys, modFolderPathsForVm);
            }

            // Step 2: Check if FaceGen files exist
            bool hasFaceGen = hasLooseMeshesOrTextures ||
                              (faceGenCache.allFaceGenBsaFiles.TryGetValue(vmToRefresh.DisplayName, out HashSet<string>? bsaFiles) &&
                               bsaFiles.Any());
            Debug.WriteLine($"{dbgTag} Type checks: hasAppearancePlugins={hasAppearancePlugins}, hasFaceGen={hasFaceGen}");

            // Step 3: Branching Logic
            if (hasAppearancePlugins)
            {
                // It is a valid plugin-based appearance mod
                vmToRefresh.IsFaceGenOnlyEntry = false;
                Debug.WriteLine($"{dbgTag} Classified as: plugin-based appearance mod");
            }
            else if (hasFaceGen)
            {
                // It has no valid appearance plugins, but has FaceGen. Treat as FaceGen-Only.
                vmToRefresh.IsFaceGenOnlyEntry = true;
                Debug.WriteLine($"{dbgTag} Classified as: FaceGen-only entry");
            }
            else
            {
                // Neither valid plugins nor FaceGen. It's no longer an appearance mod.
                string failureReason = "No FaceGen files found";
                Debug.WriteLine($"{dbgTag} REMOVING mod: no appearance plugins and no FaceGen. Reason='{failureReason}'");

                // Cache the folder paths as non-appearance so they aren't automatically re-scanned next launch.
                foreach (string path in vmToRefresh.CorrespondingFolderPaths)
                {
                    if (!string.IsNullOrWhiteSpace(path))
                    {
                        _settings.CachedNonAppearanceMods.TryAdd(path, failureReason);
                    }
                }

                // Remove the VM from the list and exit.
                RemoveModSetting(vmToRefresh);
                return (false, failureReason); // Return failure and the specific reason
            }

            if (vmToRefresh.IsFaceGenOnlyEntry)
            {
                FaceGenScanResult scanResult = FaceGenScanner.CreateFaceGenScanResultFromCache(vmToRefresh.CorrespondingFolderPaths,
                    vmToRefresh.DisplayName, faceGenCache.allFaceGenLooseFiles, faceGenCache.allFaceGenBsaFiles);

                vmToRefresh.FaceGenOnlyNpcFormKeys.Clear();
                foreach ((string? pluginName, HashSet<string>? npcIds) in scanResult.FaceGenFiles)
                {
                    foreach (string? id in npcIds.Where(id => id.Length == 8))
                    {
                        if (FormKey.TryFactory($"{id.Substring(2, 6)}:{pluginName}", out FormKey formKey))
                        {
                            vmToRefresh.FaceGenOnlyNpcFormKeys.Add(formKey);
                        }
                    }
                }
            }

            // 4b. Re-run the core analysis functions
            vmToRefresh.RefreshNpcLists(faceGenCache.allFaceGenLooseFiles, faceGenCache.allFaceGenBsaFiles, plugins,
                _settings.LocalizationLanguage);
            Debug.WriteLine($"{dbgTag} After RefreshNpcLists: NpcFormKeys.Count={vmToRefresh.NpcFormKeys.Count}, FaceGenOnlyNpcFormKeys.Count={vmToRefresh.FaceGenOnlyNpcFormKeys.Count}, AvailablePluginsForNpcs.Count={vmToRefresh.AvailablePluginsForNpcs.Count}");

            var analysisTasks = new List<Task>
            {
                Task.Run(() => vmToRefresh.CheckMergeInSuitability(null)),
                vmToRefresh.FindPluginsWithOverrides(_pluginProvider),
                ScanForBaseGameAssetPathsAsync(vmToRefresh)
            };

            if (!vmToRefresh.IsFaceGenOnlyEntry)
            {
                analysisTasks.Add(vmToRefresh.CheckForInjectedRecords(null, _settings.LocalizationLanguage));
            }

            await Task.WhenAll(analysisTasks);

            var environmentEditorIdMap = _environmentStateProvider.LoadOrder.PriorityOrder.Npc().WinningOverrides()
                .Where(npc => !string.IsNullOrWhiteSpace(npc.EditorID))
                .GroupBy(npc => npc.EditorID!, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key,
                    g => g.Select(npc => npc.FormKey).ToHashSet(),
                    StringComparer.OrdinalIgnoreCase);

            var modEditorIdMap = plugins.SelectMany(x => x.Npcs)
                .Where(npc => !string.IsNullOrWhiteSpace(npc.EditorID))
                .GroupBy(npc => npc.EditorID!, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key,
                    g => g.Select(npc => npc.FormKey).ToHashSet(),
                    StringComparer.OrdinalIgnoreCase);

            List<(FormKey TargetNpc, FormKey SourceNpc, string ModDisplayName, string SourceNpcDisplayName)> guests = await vmToRefresh.GetReplacerImportsAsync(environmentEditorIdMap, modEditorIdMap);
            foreach ((FormKey target, FormKey source, string? modDisplayName, string? npcDisplayName) in guests)
            {
                // An NPC pointed at itself is not a share (see ModScanService.AddGuestAppearanceToSettings);
                // skip before the template flag, which would otherwise hide a real NPC from
                // the NPC list on behalf of a share that doesn't exist.
                if (target.Equals(source))
                {
                    continue;
                }

                _settings.CachedSkyPatcherTemplates.Add(source);
                _scanService.AddGuestAppearanceToSettings(target, source, modDisplayName, npcDisplayName);
            }

            // Reconcile persisted shares now that the NPC lists are rebuilt: a donor NPC
            // deleted from this mod (records + FaceGen + ini) must also drop off any target
            // NPCs it was shared onto, or it lingers as a dead placeholder tile. Raw plugin
            // records are included so a donor that was merely rejected during analysis is
            // not mistaken for deleted; donors the ini scan above just re-registered are
            // exempt because they may resolve via the load order rather than this mod's own
            // plugins. Skipped when nothing is provably live (e.g. plugins failed to load),
            // where sweeping would act on absence of evidence.
            var liveDonorKeys = plugins.SelectMany(p => p.Npcs).Select(n => n.FormKey)
                .Concat(vmToRefresh.NpcFormKeysToDisplayName.Keys)
                .ToHashSet();
            var freshDonorKeys = guests.Select(g => g.SourceNpc).ToHashSet();
            var freshImportPairs = guests.Select(g => (g.TargetNpc, g.SourceNpc)).ToHashSet();
            if (liveDonorKeys.Count > 0 || freshDonorKeys.Count > 0)
            {
                _npcSelectionBar.PruneStaleGuestAppearances(vmToRefresh.DisplayName, liveDonorKeys, freshDonorKeys,
                    freshImportPairs);
            }

            // Mirror the analysis-time cache so a subsequent CleanupCorrespondingFolders
            // call recognises SkyPatcher-targeted foundations as NPC sources to exclude.
            // Widened lookup catches foundations on disk but not in the user's LO.
            vmToRefresh.ReplacerTargetModKeys =
                await vmToRefresh.GetReplacerTargetModKeysAsync(environmentEditorIdMap, modEditorIdMap);

            // Prune dependency folders that FindAndAddMissingMasters would not re-add now that
            // NpcFormKeys reflects the post-Refresh state (so plugins whose NPCs this mod patches
            // are correctly classified as NPC source plugins and excluded). This is the same
            // post-analysis cleanup the initial scan runs via CleanupNewlyCreatedCorrespondingFoldersAsync.
            var cleanupWarnings = new ConcurrentBag<InitializationWarning>();
            var foldersBeforeCleanup = vmToRefresh.CorrespondingFolderPaths.ToList();
            CleanupCorrespondingFolders(vmToRefresh, cleanupWarnings);
            var droppedFolders = foldersBeforeCleanup
                .Except(vmToRefresh.CorrespondingFolderPaths, StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (droppedFolders.Any())
            {
                Debug.WriteLine($"{dbgTag} CleanupCorrespondingFolders dropped {droppedFolders.Count} folder(s): {string.Join(", ", droppedFolders.Select(Path.GetFileName))}");
            }
            if (cleanupWarnings.Any())
            {
                Debug.WriteLine($"{dbgTag} CleanupCorrespondingFolders warnings: {string.Join(" | ", cleanupWarnings)}");
            }

            // 5. Update UI-dependent properties
            RecalculateMugshotValidity(vmToRefresh);

            // 6. Update NPC selection Bar
            var toUpdate = _npcSelectionBar.AllNpcs.Where(npc =>
                vmToRefresh.NpcFormKeysToDisplayName.Keys.Contains(npc.NpcFormKey)).ToList();
            foreach (NpcsMenuSelectionViewModel? npc in toUpdate)
            {
                if (!npc.AppearanceMods.Contains(vmToRefresh))
                {
                    npc.AppearanceMods.Add(vmToRefresh);
                }
            }

            var removedNpcs = originalContainedNpcs
                .Where(formKey => !vmToRefresh.NpcFormKeysToDisplayName.Keys.Contains(formKey)).ToList();
            var toRemove = _npcSelectionBar.AllNpcs.Where(npc =>
                removedNpcs.Contains(npc.NpcFormKey)).ToList();

            foreach (NpcsMenuSelectionViewModel? npc in toRemove)
            {
                if (npc.AppearanceMods.Contains(vmToRefresh))
                {
                    npc.AppearanceMods.Remove(vmToRefresh);
                }
            }

            // Unlinking AppearanceMods above only takes the tile away; an NPC this mod no longer
            // provides can still hold a SELECTION naming it, which then dangles exactly like a
            // selection of a deleted entry -- the NPC counts as chosen with nothing able to supply
            // its face at patch time. Swept to the same standard as the share prune above: only
            // NPCs with no trace left in the mod (not merely rejected by this pass's analysis,
            // which is not evidence of deletion), and nothing at all when nothing is provably live
            // -- e.g. plugins failed to load, where every NPC would look deleted.
            if (liveDonorKeys.Count > 0 || freshDonorKeys.Count > 0)
            {
                var goneForGood = removedNpcs.Where(formKey => !liveDonorKeys.Contains(formKey)).ToHashSet();
                int clearedSelections = _npcSelectionBar.ClearSelectionsFromMod(vmToRefresh.DisplayName, goneForGood);
                if (clearedSelections > 0)
                {
                    Debug.WriteLine($"{dbgTag} Cleared {clearedSelections} selection(s) for NPC(s) this mod no longer provides.");
                }
            }

            RequestNpcSelectionBarRefreshView();
            return (true, string.Empty); // Valid
        }
        catch (Exception ex)
        {
            ScrollableMessageBox.ShowError(
                $"Failed to refresh '{vmToRefresh.DisplayName}':\n{ExceptionLogger.GetExceptionStack(ex)}");
            return (true, string.Empty); // Treat as valid (don't delete) on exception
        }
        finally
        {
            // 6. Unload the plugins
            _pluginProvider.UnloadPlugins(loadedPluginPaths);
        }
    }


    public async Task<(bool Success, string FailureReason)> RescanSingleModFolderAsync(string modFolderPath)
    {
        if (string.IsNullOrWhiteSpace(modFolderPath) || !Directory.Exists(modFolderPath))
        {
            return (false, "Path does not exist");
        }

        string modFolderName = Path.GetFileName(modFolderPath);
        if (_allModSettingsInternal.Any(vm => vm.DisplayName.Equals(modFolderName, StringComparison.OrdinalIgnoreCase)))
        {
            ScrollableMessageBox.ShowWarning($"An appearance mod named '{modFolderName}' already exists. Cannot re-import from cached list.", "Mod Already Exists");
            return (false, "Mod already exists in the list");
        }

        List<ModKey> modKeysInFolder = _aux.GetModKeysInDirectory(modFolderPath, new List<string>(), false);
        ModSettingViewModel newVm = _modSettingFromModFolderFactory(modFolderPath, modKeysInFolder, this);
        newVm.IsNewlyCreated = true;

        _allModSettingsInternal.Add(newVm);
        SortVMsInPlace();

        // Capture the result and reason from the refresh logic
        (bool isValid, string? failureReason) = await RefreshSingleModSettingAsync(newVm);

        // RefreshSingleModSettingAsync handles the removal of the VM if it's invalid.

        ApplyFilters();

        // Return the tuple
        return (isValid, failureReason);
    }

    // This NEW helper method contains the logic to resolve and save guest appearances.

    private async Task FinalizeAndApplySettingsOnUI(List<string> warnings)
    {
        StartupLogger.Log($"Applying {_allModSettingsInternal.Count} mod settings to UI ({warnings.Count} warning(s))");
        await Application.Current.Dispatcher.InvokeAsync(() =>
        {
            foreach (ModSettingViewModel vm in _allModSettingsInternal)
            {
                RecalculateMugshotValidity(vm);
            }

            IsLoadingNpcData = false;
            ApplyFilters();

            if (warnings.Any())
            {
                ScrollableMessageBox.ShowWarning(string.Join("\n", warnings), "Mod Settings Population Warning");
            }
        });
    }

    private Task<(Dictionary<string, HashSet<string>> allFaceGenLooseFiles, Dictionary<string, HashSet<string>> allFaceGenBsaFiles)>
        CacheFaceGenPathsOnLoadAsync(IEnumerable<ModSettingViewModel>? vmsToProcess, SplashScreenViewModel? splashReporter) =>
        _scanService.CacheFaceGenPathsOnLoadAsync(vmsToProcess?.Select(vm => vm.ToScanEntry()).ToList(),
            splashReporter == null ? null : new SplashModScanReporter(splashReporter));

    private void FindAndAddMissingMasters(ModSettingViewModel vm, IReadOnlyCollection<string> allModDirectories,
        ConcurrentBag<InitializationWarning> warnings, bool excludeNpcSourcePlugins = true)
    {
        ModScanEntry entry = vm.ToScanEntry();
        _scanService.FindAndAddMissingMasters(entry, allModDirectories, warnings, excludeNpcSourcePlugins);
        vm.ApplyScanEntry(entry);
    }

    public void CleanupCorrespondingFolders(ModSettingViewModel vm, ConcurrentBag<InitializationWarning>? warnings = null)
    {
        ModScanEntry entry = vm.ToScanEntry();
        _scanService.CleanupCorrespondingFolders(entry, warnings);
        vm.ApplyScanEntry(entry);
    }


    /// <summary>
    /// Ctrl+Shift+C — blanks all three filter boxes. See
    /// <see cref="ISearchFilterHost.ClearSearchFilters"/> for what is deliberately left alone;
    /// here that is <see cref="SelectedNpcSearchType"/> (the field the NPC box searches, which
    /// filters nothing on its own once the box is empty) and <see cref="ShowMugshotOnlyMods"/>
    /// (a display toggle). The setters feed the throttled pipeline in the constructor, so this
    /// coalesces into one <see cref="ApplyFilters"/> pass.
    /// </summary>
    public void ClearSearchFilters()
    {
        NameFilterText = string.Empty;
        PluginFilterText = string.Empty;
        NpcSearchText = string.Empty;
    }

    // Filtering Logic (Left Panel)
    public void ApplyFilters()
    {
        // If data is actively being loaded, the underlying collection is unstable.
        // Clear the public list and exit. The loading process will call this method again when complete.
        if (IsLoadingNpcData)
        {
            ModSettingsList.Clear();
            return;
        }

        IEnumerable<ModSettingViewModel> filtered = _allModSettingsInternal;

        if (!ShowMugshotOnlyMods)
        {
            filtered = filtered.Where(vm => !vm.IsMugshotOnlyEntry);
        }

        if (!string.IsNullOrWhiteSpace(NameFilterText))
        {
            filtered = filtered.Where(vm =>
                vm.DisplayName.Contains(NameFilterText, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(PluginFilterText))
        {
            filtered = filtered.Where(vm => vm.CorrespondingModKeys.Any(key =>
                key.FileName.String.Contains(PluginFilterText, StringComparison.OrdinalIgnoreCase) ||
                key.ToString().Contains(PluginFilterText, StringComparison.OrdinalIgnoreCase)
            ));
        }

        // *** Apply NPC Filter ***
        if (!IsLoadingNpcData && !string.IsNullOrWhiteSpace(NpcSearchText))
        {
            string searchTextLower = NpcSearchText.Trim().ToLowerInvariant(); // Use invariant culture lowercase

            switch (SelectedNpcSearchType)
            {
                case ModNpcSearchType.Name:
                    filtered = filtered.Where(vm =>
                        vm.NpcNames.Any(name =>
                            name.Contains(searchTextLower, StringComparison.OrdinalIgnoreCase)) ||
                        vm.NpcFormKeysToDisplayName.Values.Any(dName =>
                            dName.Contains(searchTextLower,
                                StringComparison.OrdinalIgnoreCase))); // Also check dictionary values
                    break;
                case ModNpcSearchType.EditorID:
                    filtered = filtered.Where(vm =>
                        vm.NpcEditorIDs.Any(
                            eid => eid.Contains(searchTextLower, StringComparison.OrdinalIgnoreCase)));
                    break;
                case ModNpcSearchType.FormKey:
                    // Compare string representations of FormKeys
                    filtered = filtered.Where(vm => vm.NpcFormKeys.Any(fk =>
                        fk.ToString().Contains(searchTextLower, StringComparison.OrdinalIgnoreCase)));
                    break;
            }
        }
        // *** End NPC Filter ***

        ModSettingViewModel? previouslySelectedMod = SelectedModForMugshots; // Preserve selection if possible

        ModSettingsList.Clear();
        var filteredList = filtered.ToList(); // Materialize the list
        foreach (ModSettingViewModel? vm in filteredList)
        {
            ModSettingsList.Add(vm);
        }

        // Check if the previously selected item for mugshots is still in the filtered list
        if (previouslySelectedMod != null && !filteredList.Contains(previouslySelectedMod))
        {
            // It was filtered out, clear the right panel
            SelectedModForMugshots = null;
            DisposeAndClearMugshots();
        }


        System.Diagnostics.Debug.WriteLine(
            $"ApplyFilters: Displaying {ModSettingsList.Count} of {_allModSettingsInternal.Count} items.");
    }


    /// <summary>Whether the user manually designated any antler head part IN
    /// <paramref name="modName"/> (see
    /// <see cref="Settings.ModHasManualAntlerDesignation"/>). Lets a per-mod VM
    /// show its Antler Handling dropdown even when the scan detected no antlers.</summary>
    public bool HasManualAntlerHeadParts(string? modName) =>
        _settings.ModHasManualAntlerDesignation(modName);

    /// <summary>Recomputes the HasAntlers flag of the mod named
    /// <paramref name="modName"/> (so its Antler Handling dropdown appears/hides
    /// after a manual head-part designation in the 3D preview).</summary>
    public void RefreshModSettingAntlerState(string? modName)
    {
        if (string.IsNullOrEmpty(modName))
        {
            return;
        }

        _allModSettingsInternal.FirstOrDefault(m => m.DisplayName == modName)?.RecomputeHasAntlers();
    }

    /// <summary>Whether the user manually designated any wig armature IN
    /// <paramref name="modName"/> (see
    /// <see cref="Settings.ModHasManualWigDesignation"/>). Lets a per-mod VM
    /// show its Wig Handling dropdown even when the scan detected no wigs.</summary>
    public bool HasManualWigDesignations(string? modName) =>
        _settings.ModHasManualWigDesignation(modName);

    /// <summary>Recomputes the HasWigs flag of the mod named
    /// <paramref name="modName"/> (so its Wig Handling dropdown appears/hides
    /// after a manual wig designation in the 3D preview).</summary>
    public void RefreshModSettingWigState(string? modName)
    {
        if (string.IsNullOrEmpty(modName))
        {
            return;
        }

        _allModSettingsInternal.FirstOrDefault(m => m.DisplayName == modName)?.RecomputeHasWigs();
    }

    public void SaveModSettingsToModel() =>
        _scanService.SaveToSettings(_allModSettingsInternal.Select(vm => vm.SaveToModel()).ToList());

    /// <summary>
    /// NPC selections + shares that would be discarded by removing the entry named
    /// <paramref name="displayName"/> (see <see cref="RemoveModSetting"/>). Exposed for the delete
    /// confirmation, which lives on ModSettingViewModel and has no direct route to the selection bar.
    /// </summary>
    public (int Selections, int Shares) CountNpcStateForMod(string displayName) =>
        _npcSelectionBar.CountNpcStateFromMod(displayName);

    /// <summary>
    /// Removes the specified ModSettingViewModel from the internal list and refreshes the filtered view.
    /// Also clears the NPC state that referenced it: shares it sourced onto other NPCs, and every
    /// selection naming it.
    /// </summary>
    /// <param name="modSettingToRemove">The ModSettingViewModel to remove.</param>
    /// <returns>True if the item was successfully found and removed; otherwise, false.</returns>
    public bool RemoveModSetting(ModSettingViewModel modSettingToRemove)
    {
        if (modSettingToRemove == null)
        {
            return false;
        }

        bool removed = _allModSettingsInternal.Remove(modSettingToRemove);
        if (removed)
        {
            Debug.WriteLine($"ModsViewModel: Removed ModSetting '{modSettingToRemove.DisplayName}' from internal list.");
            // If the removed mod was selected for mugshots, clear the selection
            if (SelectedModForMugshots == modSettingToRemove)
            {
                SelectedModForMugshots = null;
                DisposeAndClearMugshots();
            }

            // Also prune the now-stale reference from each NPC's per-NPC
            // AppearanceMods snapshot. CreateMugShotViewModelsAsync's SOURCE 1
            // iterates that snapshot, so without this cleanup the NPCs view
            // would re-surface a placeholder tile (no AssociatedModSetting,
            // no ImagePath) for every NPC the removed mod used to provide.
            foreach (NpcsMenuSelectionViewModel npc in _npcSelectionBar.AllNpcs)
            {
                if (npc.AppearanceMods.Contains(modSettingToRemove))
                {
                    npc.AppearanceMods.Remove(modSettingToRemove);
                }
            }

            // Persisted shares reference this entry by DisplayName; with the entry gone they
            // are permanently dead placeholder tiles, so sweep them all (and any SkyPatcher
            // template flags nothing references anymore) along with it.
            _npcSelectionBar.PruneStaleGuestAppearances(modSettingToRemove.DisplayName,
                new HashSet<FormKey>(), new HashSet<FormKey>());

            // Selections name the mod by DisplayName as well, so any NPC still pointing at this
            // entry (its own face, or a share the sweep above just removed) has to be deselected --
            // otherwise the NPC keeps counting as "chosen" with nothing able to supply its
            // appearance. Callers that RENAME rather than retire the mod (the mugshot-merge path in
            // NpcsMenuMugshotViewModel) re-point their selections BEFORE calling in, so they are unaffected.
            _npcSelectionBar.ClearSelectionsFromMod(modSettingToRemove.DisplayName);

            ApplyFilters(); // Refresh the ModSettingsList (left panel)

            // Dispose the removed VM so its subscriptions to the SingleInstance SettingsViewModel (and the
            // other singletons it observes) are severed. An undisposed ModSettingViewModel stays rooted for
            // the life of the app -- the leak class fixed in 2312cb6, which covered the population /
            // prune / consolidation / blank-slate paths but left this one out. It matters more now
            // that RefreshSingleModSettingAsync drops rejected entries (own-output token, no
            // appearance data) through here, so it runs on every refresh, not just a manual delete.
            //
            // Deferred to the next scheduler tick rather than disposed inline: ModSettingViewModel.Delete
            // and ModSettingViewModel.RefreshAsync both call this from INSIDE one of the VM's own
            // ReactiveCommands, and those commands live in the composite being disposed -- tearing
            // one down while its execution pipeline is still unwinding faults the command (and its
            // ThrownExceptions channel is disposed too, so the fault escalates to the default
            // handler). The membership re-check keeps a re-added instance from being disposed out
            // from under the list.
            ModSettingViewModel vmToDispose = modSettingToRemove;
            RxApp.MainThreadScheduler.Schedule(() =>
            {
                if (!_allModSettingsInternal.Contains(vmToDispose))
                {
                    vmToDispose.Dispose();
                }
            });
        }
        else
        {
            Debug.WriteLine(
                $"ModsViewModel: ModSetting '{modSettingToRemove.DisplayName}' not found in internal list for removal.");
        }

        return removed;
    }

    /// <summary>
    /// Tries to find an existing ModSettingViewModel matching the plugin key.
    /// It searches based on the CorrespondingModKey property of the ModSettingViewModel.
    /// </summary>
    /// <param name="appearancePluginKey">The ModKey of the appearance plugin to search for.</param>
    /// <param name="foundVms">Output: The found ModSettingViewModel instances if a match exists; otherwise, empty list.</param>
    /// <returns>True if a matching ModSettingViewModel was found based on the CorrespondingModKey, false otherwise.</returns>
    public bool TryGetModSettingForPlugin(ModKey appearancePluginKey, out List<ModSettingViewModel> foundVms)
    {
        // Initialize output parameters
        foundVms = new();

        // Check if the input ModKey is valid (not null or default)
        if (appearancePluginKey.IsNull)
        {
            Debug.WriteLine($"TryGetModSettingForPlugin: Received an invalid (IsNull) ModKey.");
            // Keep foundVm as null and modDisplayName as the default set above.
            return false; // Cannot find a match for an invalid key.
        }

        // Search the internal list of all loaded/created mod settings.
        // Find the first VM where *any* of its CorrespondingModKeys matches the input key.
        foundVms = _allModSettingsInternal.Where(vm =>
            vm.CorrespondingModKeys.Any(key => key.Equals(appearancePluginKey))).ToList();

        if (foundVms.Count > 1)
        {
            foundVms = foundVms.Where(x => !x.IsFaceGenOnlyEntry).ToList();
        }

        return foundVms.Any();
    }

    /// <summary>
    /// Called after a Mod Folder Path or Mugshot Folder Path is potentially changed on a ModSettingViewModel.
    /// Checks if this change links it to another complementary VM (one with only mugshots, one with only mods)
    /// and performs an automatic merge if conditions are met.
    /// </summary>
    /// <param name="modifiedVm">The VM that the user directly modified.</param>
    /// <param name="addedOrSetPath">The specific path that was added or set.</param>
    /// <param name="pathType">Indicates whether a ModFolder or MugshotFolder was changed.</param>
    /// <param name="hadMugshotPathBefore">Did modifiedVm have a mugshot path BEFORE this change?</param>
    /// <param name="hadModPathsBefore">Did modifiedVm have mod paths BEFORE this change?</param>
    public async Task CheckForAndPerformMergeAsync(ModSettingViewModel modifiedVm, string addedOrSetPath, PathType pathType,
        bool hadMugshotPathBefore, bool hadModPathsBefore)
    {
        if (modifiedVm == null || string.IsNullOrEmpty(addedOrSetPath))
        {
            return;
        }

        ModSettingViewModel? sourceVm = null; // The potential VM to merge *from*

        // Find a potential source VM that contains the path added/set to the modified VM
        foreach (ModSettingViewModel vm in _allModSettingsInternal)
        {
            if (vm == modifiedVm)
            {
                continue; // Don't compare to self
            }

            bool pathMatches = false;
            if (pathType == PathType.ModFolder &&
                vm.CorrespondingFolderPaths.Contains(addedOrSetPath, StringComparer.OrdinalIgnoreCase))
            {
                pathMatches = true;
            }
            else if (pathType == PathType.MugshotFolder &&
                     vm.MugShotFolderPaths.Contains(addedOrSetPath, StringComparer.OrdinalIgnoreCase))
            {
                pathMatches = true;
            }

            if (pathMatches)
            {
                sourceVm = vm;
                break; // Found a potential source containing the path
            }
        }

        if (sourceVm == null)
        {
            return; // No other VM contains this specific path
        }

        // Now check if the merge conditions based on initial states are met
        bool mergeConditionsMet = false;
        ModSettingViewModel winner = modifiedVm; // Assume the modified VM is the winner initially
        ModSettingViewModel loser = sourceVm;

        if (pathType == PathType.ModFolder)
        {
            // User added a Mod Folder path to 'modifiedVm'
            // Conditions:
            // 1. 'modifiedVm' previously ONLY had mugshots (hadMugshotPathBefore=true, hadModPathsBefore=false)
            // 2. 'sourceVm' previously ONLY had this specific mod path and NO mugshots
            bool sourceHadOnlyThisModPath = sourceVm.CorrespondingFolderPaths.Count == 1 &&
                                            sourceVm.CorrespondingFolderPaths.Contains(addedOrSetPath,
                                                StringComparer.OrdinalIgnoreCase);
            bool sourceHadNoMugshots = !sourceVm.MugShotFolderPaths.Any();

            if (hadMugshotPathBefore && !hadModPathsBefore && sourceHadOnlyThisModPath && sourceHadNoMugshots)
            {
                mergeConditionsMet = true;
                // Winner = modifiedVm, Loser = sourceVm (Correctly initialized)
            }
        }
        else // pathType == PathType.MugshotFolder
        {
            // User set the Mugshot Folder path on 'modifiedVm'
            // Conditions:
            // 1. 'modifiedVm' previously ONLY had mod paths (hadMugshotPathBefore=false, hadModPathsBefore=true)
            // 2. 'sourceVm' previously had this specific mugshot path and NO mod paths
            bool sourceHadOnlyThisMugshot =
                sourceVm.MugShotFolderPaths.Contains(addedOrSetPath, StringComparer.OrdinalIgnoreCase) &&
                !sourceVm.HasModPathsAssigned; // Check current state is okay
            bool sourceHadNoModPaths = !sourceVm.HasModPathsAssigned; // Redundant check, but clear

            if (!hadMugshotPathBefore && hadModPathsBefore && sourceHadOnlyThisMugshot)
            {
                mergeConditionsMet = true;
                // Winner = modifiedVm, Loser = sourceVm (Correctly initialized)
            }
        }


        // Perform the merge if conditions are met
        if (mergeConditionsMet)
        {
            Debug.WriteLine($"Merge Condition Met: Merging '{loser.DisplayName}' into '{winner.DisplayName}'");

            // --- Perform Merge Actions ---
            // 1. Transfer necessary data (loser -> winner)
            // Mugshot Path (only if winner doesn't have one)
            if (!winner.HasMugshotPathAssigned && loser.HasMugshotPathAssigned)
            {
                foreach (string path in loser.MugShotFolderPaths)
                {
                    winner.MugShotFolderPaths.Add(path);
                }
            }

            // Mod Folder Paths (add paths from loser not already in winner)
            foreach (string path in loser.CorrespondingFolderPaths)
            {
                if (!winner.CorrespondingFolderPaths.Contains(path, StringComparer.OrdinalIgnoreCase))
                {
                    winner.CorrespondingFolderPaths.Add(path);
                }
            }

            // Carry the loser's folder locks across with the folders themselves — the winner now owns
            // those paths, and an unlocked copy would be dropped by its next Refresh.
            foreach (string? lockedPath in loser.LockedFolderPaths.ToList())
            {
                winner.SetFolderLocked(lockedPath, true);
            }

            // Merge Corresponding Mod Keys (add keys from loser not already in winner)
            foreach (ModKey key in loser.CorrespondingModKeys)
            {
                if (!winner.CorrespondingModKeys.Contains(key))
                {
                    winner.CorrespondingModKeys.Add(key);
                }
            }

            // Merge NpcPluginDisambiguation: Loser's choices might be relevant if winner didn't have them
            foreach (KeyValuePair<FormKey, ModKey> disambiguationEntry in loser.NpcPluginDisambiguation)
            {
                if (!winner.NpcPluginDisambiguation.ContainsKey(disambiguationEntry.Key))
                {
                    // Only add if the plugin is now part of the winner's CorrespondingModKeys
                    if (winner.CorrespondingModKeys.Contains(disambiguationEntry.Value))
                    {
                        winner.NpcPluginDisambiguation[disambiguationEntry.Key] = disambiguationEntry.Value;
                    }
                }
            }

            // IsMugshotOnlyEntry should remain based on the WINNER's original status
            // Although, if a merge happens, it's unlikely the winner was mugshot-only. Let's set it to false.
            winner.IsMugshotOnlyEntry = false;

            // Refresh NPC lists for the winner as its sources may have changed/**/

            (Dictionary<string, HashSet<string>> allFaceGenLooseFiles, Dictionary<string, HashSet<string>> allFaceGenBsaFiles) faceGenCache = await CacheFaceGenPathsOnLoadAsync(new[] { winner }, null);

            var winnerFolderPaths = winner.CorrespondingFolderPaths.ToHashSet();
            HashSet<ISkyrimModGetter> plugins = _pluginProvider.LoadPlugins(winner.CorrespondingModKeys,
                winnerFolderPaths, out HashSet<string>? loadedWinnerPaths);
            Task.Run(() => winner.RefreshNpcLists(faceGenCache.allFaceGenLooseFiles, faceGenCache.allFaceGenBsaFiles, plugins, _settings.LocalizationLanguage));
            _pluginProvider.UnloadPlugins(loadedWinnerPaths);

            // 2. Update NPC Selections (_model.SelectedAppearanceMods via _consistencyProvider)
            string loserName = loser.DisplayName;
            string winnerName = winner.DisplayName;
            var selectionsToUpdate = _settings.SelectedAppearanceMods
                .Where(kvp => kvp.Value.ModName.Equals(loserName, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (selectionsToUpdate.Any())
            {
                Debug.WriteLine(
                    $"Updating {selectionsToUpdate.Count} NPC selections from '{loserName}' to '{winnerName}'.");
                foreach (KeyValuePair<FormKey, (string ModName, FormKey NpcFormKey)> selection in selectionsToUpdate)
                {
                    FormKey targetNpcKey = selection.Key;
                    FormKey originalSourceNpcKey = selection.Value.NpcFormKey;

                    // Call SetSelectedMod with the new winner mod name, but the original source NPC key.
                    _consistencyProvider.SetSelectedMod(targetNpcKey, winnerName, originalSourceNpcKey);
                }
            }

            // 3. Update the stale data cache within the NPC view model's list
            foreach (NpcsMenuSelectionViewModel npcVM in _npcSelectionBar.AllNpcs)
            {
                ModSettingViewModel? modToRemove = npcVM.AppearanceMods.FirstOrDefault(m => m == loser);
                if (modToRemove != null)
                {
                    npcVM.AppearanceMods.Remove(modToRemove);
                    if (!npcVM.AppearanceMods.Contains(winner))
                    {
                        npcVM.AppearanceMods.Add(winner);
                    }
                }
            }

            // 4. Remove Loser VM
            bool removed = _allModSettingsInternal.Remove(loser);
            // References were redirected to the winner above, so the loser is now
            // discarded -- dispose it to detach its singleton subscriptions.
            loser.Dispose();
            Debug.WriteLine($"Removed loser VM '{loserName}': {removed}");

            // 5. Refresh UI
            ApplyFilters(); // Refreshes the Mods view
            _npcSelectionBar.RefreshCurrentNpcAppearanceSources();
        }
    }

    public async Task RefreshAllModSettingsAsync(SplashScreenViewModel? splashReporter)
    {
        bool createdSplashReporter = false;
        if (splashReporter == null)
        {
            splashReporter = SplashScreenViewModel.InitializeAndShow(App.ProgramVersion, keepTopMost: false);
            createdSplashReporter = true;
        }

        try
        {
            splashReporter.UpdateStep("Backing up current settings...");
            await Task.Delay(100); // give UI time to update

            // a) Backup selections from the consistency provider
            var selectionBackup =
                new Dictionary<FormKey, (string ModName, FormKey NpcFormKey)>(_settings.SelectedAppearanceMods);

            // b) Backup specific mod settings
            var settingsBackup = _allModSettingsInternal.ToDictionary(
                vm => vm.DisplayName,
                vm => new ModSettingsBackup(
                    new List<string>(vm.MugShotFolderPaths),
                    new List<string>(vm.CorrespondingFolderPaths),
                    new List<string>(vm.LockedFolderPaths),
                    vm.MergeInDependencyRecords,
                    vm.HasAlteredMergeLogic,
                    vm.IncludeOutfits,
                    vm.HandleInjectedRecords,
                    vm.HasAlteredHandleInjectedRecordsLogic,
                    vm.OverrideRecordOverrideHandlingMode
                )
            );

            if (ShouldRescanNonAppearanceMods)
            {
                splashReporter.UpdateStep("Clearing non-appearance mod cache...");
                await Task.Delay(100);
                _settings.CachedNonAppearanceMods.Clear();
                _settings.CachedMissingMasterMods.Clear(); // Keyed on the above; orphans have nothing to describe.
                ShouldRescanNonAppearanceMods = false; // Reset after use
            }
            else
            {
                PruneMissingNonAppearanceMods();
            }

            splashReporter.UpdateStep("Clearing existing mod data...");
            await Task.Delay(100);

            // Wipe the analysis logs wholesale rather than per mod: this rebuild discards every VM
            // and re-derives the list from disk, so a mod that was renamed or removed is never
            // visited again and its per-mod files would survive as phantom entries in the
            // Settings > Rejected NPCs tree. Runs before the repopulation below writes new ones.
            //
            // Safe only because every mod is re-analysed on the way back: LastKnownState is
            // persisted on the model, and _settings.ModSettings.Clear() below drops it, so the
            // rebuilt VMs all miss the AnalyzeModSettingsAsync cache and rewrite their logs. If
            // this path ever starts preserving the snapshots, cache-hit mods would skip
            // RefreshNpcLists and this wipe would silently delete logs nothing regenerates.
            AnalysisLogCleaner.ClearAll();

            // c) Clear internal lists to generate a blank slate
            _consistencyProvider.ClearAllSelections();
            // Dispose before clearing: this reset clears the list before the
            // repopulation below, so InitializePopulation's disposal won't see these.
            foreach (ModSettingViewModel oldVm in _allModSettingsInternal)
            {
                oldVm.Dispose();
            }
            _allModSettingsInternal.Clear();
            ModSettingsList.Clear();
            SelectedModForMugshots = null;
            DisposeAndClearMugshots();
            _settings.ModSettings.Clear(); // Clear from the persistent model

            // d) Repopulate all mods from scratch
            await PopulateModSettingsAsync(splashReporter);

            splashReporter.UpdateStep("Restoring user settings...");
            await Task.Delay(100);

            // Prepare to find and remove redundant mugshot-only entries
            var redundantMugshotOnlyVmsToRemove = new HashSet<ModSettingViewModel>();
            var mugshotOnlyVmLookup = _allModSettingsInternal
                .Where(vm => vm.IsMugshotOnlyEntry)
                .ToDictionary(vm => vm.DisplayName, StringComparer.OrdinalIgnoreCase);

            // e) Restore settings for each mod that still exists
            foreach (ModSettingViewModel vm in _allModSettingsInternal)
            {
                if (settingsBackup.TryGetValue(vm.DisplayName, out ModSettingsBackup? backup))
                {
                    try
                    {
                        // Suppress confirmation pop-ups during restoration
                        vm.IsPerformingBatchAction = true;

                        // Restore mugshot folders and check for redundancy
                        foreach (string path in backup.MugShotFolderPaths)
                        {
                            if (!vm.MugShotFolderPaths.Contains(path, StringComparer.OrdinalIgnoreCase))
                            {
                                vm.MugShotFolderPaths.Add(path);
                                string folderName = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar,
                                    Path.AltDirectorySeparatorChar));
                                if (!string.IsNullOrEmpty(folderName) &&
                                    mugshotOnlyVmLookup.TryGetValue(folderName, out ModSettingViewModel? redundantVm))
                                {
                                    redundantMugshotOnlyVmsToRemove.Add(redundantVm);
                                }
                            }
                        }

                        // Restore locked folders. This rebuild re-derived CorrespondingFolderPaths from
                        // disk, so any folder the master-chain detector can't see (the silent resource
                        // dependencies locking exists for) is missing from the fresh VM; put them back
                        // where they sat relative to their surviving neighbours.
                        RestoreLockedFoldersAfterFullRebuild(vm, backup);

                        // Restore settings
                        vm.OverrideRecordOverrideHandlingMode = backup.OverrideRecordOverrideHandlingMode;
                        vm.IncludeOutfits = backup.IncludeOutfits;

                        // Only restore merge/injected settings if they were manually altered by the user before
                        if (backup.HasAlteredMergeLogic)
                        {
                            vm.MergeInDependencyRecords = backup.MergeInDependencyRecords;
                            vm.HasAlteredMergeLogic = true;
                        }

                        if (backup.HasAlteredHandleInjectedRecordsLogic)
                        {
                            vm.HandleInjectedRecords = backup.HandleInjectedRecords;
                            vm.HasAlteredHandleInjectedRecordsLogic = true;
                        }
                    }
                    finally
                    {
                        // Ensure the flag is always reset
                        vm.IsPerformingBatchAction = false;
                    }
                }
            }

            // Remove the identified redundant VMs from the master list
            if (redundantMugshotOnlyVmsToRemove.Any())
            {
                _allModSettingsInternal.RemoveAll(redundantMugshotOnlyVmsToRemove.Contains);
                foreach (ModSettingViewModel redundantVm in redundantMugshotOnlyVmsToRemove)
                {
                    redundantVm.Dispose(); // redundant mugshot-only VM; discarded
                }
                ApplyFilters(); // Refresh the UI list to reflect the removals
            }

            splashReporter.UpdateStep("Restoring NPC selections...");
            await Task.Delay(100);

            // Restore the backed-up NPC appearance selections
            _consistencyProvider.RestoreSelections(selectionBackup);

            // Rebuild the main NPC list based on the newly refreshed mod data
            splashReporter.UpdateStep("Rebuilding NPC list...");
            await _npcSelectionBar.InitializeAsync(splashReporter);

            // The logs were wiped and rewritten above, so anything the Settings panels already
            // parsed is describing mods and folders from before this refresh.
            NotifyAnalysisLogsRewritten();

            splashReporter.UpdateStep("Refresh complete.");
            await Task.Delay(500); // let user see the final message
        }
        catch (Exception ex)
        {
            ScrollableMessageBox.ShowError($"An unexpected error occurred during the refresh process:\n\n{ExceptionLogger.GetExceptionStack(ex)}");
        }
        finally
        {
            if (createdSplashReporter)
            {
                await splashReporter.CloseSplashScreenAsync();
            }
        }
    }

    /// <summary>
    /// Re-applies a pre-Refresh-All lock set to a freshly rebuilt VM.
    ///
    /// <para>Unlike the single-mod path, there is no live "before" list to anchor against — the VM was
    /// thrown away and rebuilt from disk — so the ordered folder snapshot taken in
    /// <see cref="RefreshAllModSettingsAsync"/> serves as the anchor list instead. Auto-generated
    /// entries are skipped: their folder lists are synthesised, not user-curated.</para>
    /// </summary>
    private void RestoreLockedFoldersAfterFullRebuild(ModSettingViewModel vm, ModSettingsBackup backup)
    {
        if (vm.IsAutoGenerated || backup.LockedFolderPaths.Count == 0)
        {
            return;
        }

        foreach (string lockedPath in backup.LockedFolderPaths)
        {
            vm.SetFolderLocked(lockedPath, true);
        }

        // Reconcile against the VM's own lock list, not the backup: SetFolderLocked drops locks that
        // land on the rebuilt VM's primary folder, and that folder must not be repositioned.
        if (vm.LockedFolderPaths.Count == 0)
        {
            return;
        }

        List<string> reconciled = LockedFolderOrdering.Reconcile(
            vm.CorrespondingFolderPaths, backup.CorrespondingFolderPaths, vm.LockedFolderPaths);

        if (reconciled.SequenceEqual(vm.CorrespondingFolderPaths, StringComparer.OrdinalIgnoreCase))
        {
            return;
        }

        vm.CorrespondingFolderPaths.Clear();
        foreach (string path in reconciled)
        {
            vm.CorrespondingFolderPaths.Add(path);
        }

        vm.UpdateCorrespondingModKeys();
        StartupLogger.Log($"[RefreshAll] '{vm.DisplayName}' restored {vm.LockedFolderPaths.Count} locked folder(s); final order=[{string.Join(", ", reconciled.Select(Path.GetFileName))}]");
    }

    /// <summary>
    /// Drops cached non-appearance entries whose mod folder is gone from disk.
    ///
    /// <para>Deliberately narrower than clearing the whole cache: that dictionary is the skip list
    /// in <see cref="ScanForModsInModFolderAsync"/>, so emptying it turns every Refresh All into a
    /// full cold re-scan of every non-appearance folder — which is what the "rescan non-appearance
    /// mods" checkbox exists to opt into. A path that no longer exists, though, can never be
    /// re-derived by any future scan, so it is pure stale UI in Settings &gt; Mod Import Settings
    /// and costs nothing to drop.</para>
    /// </summary>
    private void PruneMissingNonAppearanceMods()
    {
        // Directory.Exists is false for null/blank, so junk keys are pruned by the same test.
        var missing = _settings.CachedNonAppearanceMods.Keys
            .Where(path => !Directory.Exists(path))
            .ToList();

        foreach (string? path in missing)
        {
            _settings.CachedNonAppearanceMods.Remove(path);
            _settings.CachedMissingMasterMods.Remove(path); // Keyed on the above; keep the subset invariant.
        }

        if (missing.Any())
        {
            Debug.WriteLine($"[RefreshAll] Pruned {missing.Count} non-appearance cache entries whose folder no longer exists.");
        }
    }

    /// <summary>
    /// Re-syncs the Settings tab after the analysis logs and caches have been rebuilt. Both panels
    /// snapshot their data (the Rejected NPCs tree parses the folder once; the non-appearance list
    /// is a projection built at load), so without this a refresh leaves them showing the previous
    /// scan's mods. Guarded on IsValueCreated so this never forces SettingsViewModel into existence.
    ///
    /// <para>Called from the two user-driven refreshes — Refresh All here, and a single mod's
    /// Refresh in ModSettingViewModel — but deliberately NOT from RefreshSingleModSettingAsync itself,
    /// which also runs per-mod inside the UpdateHandler recovery loop and once per newly added
    /// mod, where a reload per call would be pure churn.</para>
    /// </summary>
    public void NotifyAnalysisLogsRewritten()
    {
        if (!_lazySettingsVM.IsValueCreated)
        {
            return;
        }

        try
        {
            SettingsViewModel settingsVm = _lazySettingsVM.Value;
            settingsVm.RefreshNonAppearanceMods();
            settingsVm.RejectedNpcs.Invalidate();
        }
        catch (Exception ex)
        {
            // Cosmetic resync — never let it fail the refresh the user actually asked for.
            Debug.WriteLine($"Could not refresh Settings panels after mod analysis: {ExceptionLogger.GetExceptionStack(ex)}");
        }
    }

    /// <summary>
    /// Navigates to the Mods tab and brings <paramref name="modSetting"/> into
    /// view with its mugshots loaded. The Mod Issues tab uses this for its
    /// "Show in Mods tab" affordance; mirrors <see cref="NavigateToNpc"/>.
    /// </summary>
    public void NavigateToMod(ModSettingViewModel modSetting)
    {
        _lazyMainWindowVm.Value.IsModsTabSelected = true;

        // Give the tab switch a moment to render before selecting + scrolling,
        // matching NavigateToNpc's scheduling approach.
        RxApp.MainThreadScheduler.Schedule(TimeSpan.FromMilliseconds(100), () =>
        {
            if (!ModSettingsList.Contains(modSetting))
            {
                // Filtered out — clear the search filters so it can be shown.
                ClearSearchFilters();
                ApplyFilters();
            }

            ShowMugshotsCommand.Execute(modSetting).Subscribe().DisposeWith(_disposables);
            SignalScrollToMod(modSetting);
        });
    }

    public void SignalScrollToMod(ModSettingViewModel? modSetting)
    {
        if (modSetting != null)
        {
            Debug.WriteLine($"ModsViewModel: Explicit signal to scroll to ModSetting {modSetting.DisplayName}");
            _requestScrollToModSubject.OnNext(modSetting);
        }
        else
        {
            _requestScrollToModSubject.OnNext(null);
        }
    }

    /// <summary>
    /// Called by ModSettingViewModel when multiple NPC source plugins might have changed (e.g., by global set).
    /// </summary>
    public void NotifyMultipleNpcSourcesChanged(ModSettingViewModel modSetting)
    {
        Debug.WriteLine(
            $"ModsViewModel: Notified that multiple NPC sources may have changed in ModSetting '{modSetting.DisplayName}'.");
        if (SelectedModForMugshots == modSetting)
        {
            ShowMugshotsCommand.Execute(modSetting).Subscribe().DisposeWith(_disposables);
        }
    }

    // For passing plugin provider to sub-view-models (seems faster than doing it via AutoFac)
    public PluginProvider GetPluginProvider()
    {
        return _pluginProvider;
    }

    public bool UpdateTemplates(FormKey npcFormKey, ModSettingViewModel modSettingVM)
    {
        int maxCycleCount = 50; // this should be way overkill
        List<(FormKey formKey, string displayName)> templateChain = new();
        List<string> errorMessages = new();

        Dictionary<ModKey, ISkyrimModGetter> plugins = new();
        foreach (ModKey modKey in modSettingVM.CorrespondingModKeys)
        {
            if (_pluginProvider.TryGetPlugin(modKey, modSettingVM.CorrespondingFolderPaths.ToHashSet(),
                    out ISkyrimModGetter? plugin) && plugin != null)
            {
                plugins.Add(modKey, plugin);
            }
        }

        // --- Early-out: check the session cache before doing the expensive chain walk ---
        // If onboarding already determined this NPC's chain ends in a Leveled NPC, skip the full traversal.
        INpcGetter? earlyNpcGetter = null;
        // Try to resolve from the mod's own plugins first
        foreach (ISkyrimModGetter plugin in plugins.Values)
        {
            earlyNpcGetter = plugin.Npcs.FirstOrDefault(n => n.FormKey == npcFormKey);
            if (earlyNpcGetter != null)
            {
                break;
            }
        }
        // Fall back to link cache
        if (earlyNpcGetter == null)
        {
            _environmentStateProvider.LinkCache.TryResolve<INpcGetter>(npcFormKey, out earlyNpcGetter);
        }

        if (earlyNpcGetter != null &&
            Auxilliary.IsValidTemplatedNpc(earlyNpcGetter) &&
            _aux.TemplateChainTerminatesInLeveledNpc(earlyNpcGetter, plugins.Values))
        {
            ScrollableMessageBox.ShowWarning(
                "This NPC appearance uses a template whose template chain ends with a Leveled NPC. " +
                "Therefore, you cannot select a unique appearance for it.");
            return false;
        }

        int cycleCount = 0;
        ISkyrimModGetter? sourcePlugin = null;
        INpcGetter? currentNpcGetter = null;
        List<FormKey> fromLinkCacheOnly = new(); // don't try to set the appearance mod for these NPCs
        while (cycleCount < maxCycleCount)
        {
            List<ModKey>? availablePlugins = modSettingVM.AvailablePluginsForNpcs.TryGetValue(npcFormKey);
            // note: availablePlugins might be null if the given template doesn't come with FaceGen, causing the modSetting to reject it as an appearance mod.
            // Fall back to the link cache in this case
            if (availablePlugins != null && availablePlugins.Any())
            {
                if (availablePlugins != null && availablePlugins.Count == 1)
                {
                    if (plugins.TryGetValue(availablePlugins.First(), out ISkyrimModGetter? plugin))
                    {
                        sourcePlugin = plugin;
                    }
                    else
                    {
                        errorMessages.Add(
                            $"Could not find plugin {availablePlugins.First()} for {npcFormKey} within {modSettingVM.DisplayName}.");
                        break;
                    }
                }
                else if (modSettingVM.NpcPluginDisambiguation.TryGetValue(npcFormKey, out ModKey disambiguation))
                {
                    if (plugins.TryGetValue(disambiguation, out ISkyrimModGetter? plugin))
                    {
                        sourcePlugin = plugin;
                    }
                    else
                    {
                        errorMessages.Add(
                            $"Could not find plugin {disambiguation} for {npcFormKey} within {modSettingVM.DisplayName}.");
                        break;
                    }
                }
                else
                {
                    errorMessages.Add(
                        $"Could not determine source plugin for {npcFormKey} within plugin {modSettingVM.DisplayName}: [{string.Join(", ", availablePlugins)}])");
                    break;
                }
            }
            else if (_environmentStateProvider.LinkCache.TryResolve<ILeveledNpcGetter>(npcFormKey,
                         out ILeveledNpcGetter? leveledNpcGetter))
            {
                (FormKey FormKey, string) newEntry = (leveledNpcGetter.FormKey, Auxilliary.GetLogString(leveledNpcGetter, _settings.LocalizationLanguage, true));
                templateChain.Add(newEntry);

                ScrollableMessageBox.ShowWarning("This NPC appearance uses a template whose template chain ends with a Leveled NPC. Therefore, you cannot select a unique appearance for it."
                                                 + Environment.NewLine + $"Template Chain: {string.Join(" -> ", templateChain.Select(x => x.displayName))}");
                return false;
            }
            else if (_environmentStateProvider.LinkCache.TryResolve<INpcGetter>(npcFormKey, out currentNpcGetter) && currentNpcGetter != null)
            {
                fromLinkCacheOnly.Add(currentNpcGetter.FormKey);
                sourcePlugin = null;
            }
            else
            {
                errorMessages.Add(
                   $"Could not find any available plugins for {npcFormKey} within {modSettingVM.DisplayName}");
                break;
            }

            if (sourcePlugin != null || currentNpcGetter != null)
            {
                if (sourcePlugin != null)
                {
                    currentNpcGetter = sourcePlugin.Npcs.Where(x => x.FormKey.Equals(npcFormKey)).FirstOrDefault();
                }

                if (currentNpcGetter is null)
                {
                    errorMessages.Add(
                        $"Could not find {npcFormKey} in {sourcePlugin.ModKey.FileName} even though analysis indicates it should be there");
                    break;
                }

                (FormKey FormKey, string) newEntry = (currentNpcGetter.FormKey, Auxilliary.GetLogString(currentNpcGetter, _settings.LocalizationLanguage, true));
                templateChain.Add(newEntry);

                if (Auxilliary.HasTraitsFlag(currentNpcGetter))
                {
                    if (currentNpcGetter.Template is null || currentNpcGetter.Template.IsNull)
                    {
                        errorMessages.Add(
                            $"The appearance template for {Auxilliary.GetLogString(currentNpcGetter, _settings.LocalizationLanguage)} in {sourcePlugin.ModKey.FileName} is blank despite it having a Traits template flag");
                        break;
                    }
                    else
                    {
                        npcFormKey = currentNpcGetter.Template.FormKey; // repeat for the next template
                    }
                }
                else
                {
                    break; // template chain stops here
                }
            }
        }

        if (templateChain.Any())
        {
            StringBuilder message = new();
            message.AppendLine(
                "This NPC inherits appearance from a template, which means that it needs to come from the same mod as the template.");
            message.AppendLine($"Template Chain: {string.Join(" -> ", templateChain.Select(x => x.displayName))}");
            message.AppendLine();
            if (errorMessages.Any())
            {
                message.AppendLine("Note: the following error(s) occured when analyzing the template chain:");
                message.AppendLine(string.Join(Environment.NewLine, errorMessages));
            }

            message.AppendLine();
            message.AppendLine("Would you like to apply this mod selection for all NPCs in the chain?");

            if (ScrollableMessageBox.Confirm(message.ToString(), "Update template chain?"))
            {
                int index = 0;
                foreach ((FormKey formKey, string displayName) entry in templateChain)
                {
                    index++;
                    if (index == 1)
                    {
                        continue;
                    } // the current mugshot has already been set by the caller

                    if (fromLinkCacheOnly.Contains(entry.formKey))
                    {
                        continue;
                    } // don't set the appearance for templates without FaceGen.

                    _consistencyProvider.SetSelectedMod(entry.formKey, modSettingVM.DisplayName, entry.formKey);
                }
            }
        }

        return true;
    }

    public CancellationToken GetCurrentMugshotLoadToken()
    {
        return _mugshotLoadingCts?.Token ?? CancellationToken.None;
    }

    private void ApplyCotRKeyword()
    {
        string baseDirectory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Resources");
        string[] pluginListFiles = Directory.GetFiles(baseDirectory, "CotR_Plugins*.txt");

        if (!pluginListFiles.Any())
        {
            ScrollableMessageBox.ShowError($"No CotR_Plugins*.txt files found in:\n{baseDirectory}");
            return;
        }

        const string confirmMessage =
            "This will apply the Charmers of the Reach keyword to all mods containing a plugin listed in CotR_Plugins.txt.\n\n" +
            "NPC Plugin Chooser 2 ships with a default CotR_Plugins.txt file containing many of the popular CotR-based replacer mods (in the Resources folder). " +
            "However, it may be out of date or missing some of the less popular ones.\n\n" +
            "You can edit this file in NotePad or add the keyword manually to any Mods that aren't in the default list using the Set Keywords button.\n\n" +
            "You can also create additional files (e.g., CotR_Plugins_Custom.txt) to add more plugins without modifying the original file, making your changes update-safe.\n\n" +
            "Do you want to proceed?";

        if (!ScrollableMessageBox.Confirm(confirmMessage, "Apply CotR Keyword"))
        {
            return;
        }

        var cotRPluginFileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string filePath in pluginListFiles)
        {
            foreach (string line in File.ReadLines(filePath))
            {
                string trimmed = line.Trim();
                if (!string.IsNullOrEmpty(trimmed))
                {
                    cotRPluginFileNames.Add(trimmed);
                }
            }
        }

        if (!cotRPluginFileNames.Any())
        {
            ScrollableMessageBox.ShowWarning("CotR_Plugins*.txt files are empty or contain no valid entries.");
            return;
        }

        string? keyword = CotRKeyword?.Trim();
        if (string.IsNullOrEmpty(keyword))
        {
            ScrollableMessageBox.ShowError("CotR Keyword cannot be empty.");
            return;
        }

        var taggedModNames = new List<string>();
        foreach (ModSettingViewModel modSetting in _allModSettingsInternal)
        {
            bool hasMatch = modSetting.CorrespondingModKeys
                .Any(modKey => cotRPluginFileNames.Contains(modKey.FileName.String));

            if (hasMatch)
            {
                if (!modSetting.Keywords.Contains(keyword, StringComparer.OrdinalIgnoreCase))
                {
                    modSetting.Keywords.Add(keyword);
                    taggedModNames.Add(modSetting.DisplayName);
                }
            }
        }

        if (taggedModNames.Any())
        {
            string message = $"Applied '{keyword}' keyword to {taggedModNames.Count} mod setting(s):\n\n" +
                          string.Join("\n", taggedModNames.OrderBy(n => n));
            ScrollableMessageBox.Show(message, "CotR Keyword Applied");
        }
        else
        {
            ScrollableMessageBox.Show(
                "No new mod settings were tagged. All matching mods may already have the keyword.",
                "CotR Keyword Applied");
        }
    }

    private void WriteRsvExclusion()
    {
        string? keyword = CotRKeyword?.Trim();
        if (string.IsNullOrEmpty(keyword))
        {
            ScrollableMessageBox.ShowError("CotR Keyword cannot be empty.");
            return;
        }

        const string rsvIgnoreKeyword = "RSVignore";
        int matchCount = 0;

        foreach (ModSettingViewModel modSetting in _allModSettingsInternal)
        {
            if (modSetting.Keywords.Contains(keyword, StringComparer.OrdinalIgnoreCase))
            {
                if (!modSetting.Keywords.Contains(rsvIgnoreKeyword, StringComparer.OrdinalIgnoreCase))
                {
                    modSetting.Keywords.Add(rsvIgnoreKeyword);
                    matchCount++;
                }
            }
        }

        ScrollableMessageBox.Show($"Added '{rsvIgnoreKeyword}' keyword to {matchCount} mod setting(s) that had the '{keyword}' keyword.");
    }

    public string GetStatusReport()
    {
        StringBuilder sb = new();
        sb.AppendLine("Installed Appearance Mods:");
        foreach (ModSettingViewModel mod in _allModSettingsInternal)
        {
            sb.AppendLine($"{mod.DisplayName}" +
                          (mod.IsFaceGenOnlyEntry ? " (FaceGen-Only)" : string.Empty) +
                          (mod.IsMugshotOnlyEntry ? " (Mugshots-Only)" : string.Empty));
            if (!mod.IsFaceGenOnlyEntry && !mod.IsMugshotOnlyEntry)
            {
                sb.AppendLine($"\t{mod.NpcFormKeys.Count} NPCs in plugin(s).");
            }

            sb.AppendLine($"\tMerge-in: {mod.MergeInDependencyRecords}");
            sb.AppendLine($"\tInjected Record Handling: {mod.HandleInjectedRecords}");
            sb.AppendLine($"\tInclude Outfits: {mod.IncludeOutfits}");
        }

        return sb.ToString();
    }
}
