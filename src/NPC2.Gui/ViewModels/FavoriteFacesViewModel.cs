using System.Collections.ObjectModel;
using System.Reactive;
using System.Reactive.Concurrency;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Skyrim;
using Noggog;
using NPC2.Core.Models;
using NPC2.Core.Services;
using NPC2.Core.Services.Ui;
using NPC2.Gui.Services;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;

namespace NPC2.Gui.ViewModels;

public class FavoriteFacesViewModel : ReactiveObject, IActivatableViewModel, IDialogViewModel, IDisposable, ISearchFilterHost
{
    public delegate FavoriteFacesViewModel Factory(FavoriteFacesMode mode, NpcsMenuSelectionViewModel? targetNpcForApply);

    public enum FavoriteFacesMode
    {
        Share, // Launched from global "Favs" button
        Apply // Launched from NPC context menu to apply a favorite
    }

    // Dependencies
    private readonly Settings _settings;
    private readonly EnvironmentStateProvider _environmentStateProvider;
    private readonly NpcConsistencyProvider _consistencyProvider;
    private readonly NpcSelectionBarViewModel _npcsViewModel;
    private readonly ModsViewModel _modsViewModel;
    private readonly Lazy<MainWindowViewModel> _lazyMainWindowVm;
    private readonly NpcsMenuSelectionViewModel? _targetNpcForApply;
    private readonly FavoriteMugshotFactory _favoriteMugshotFactory;
    private readonly IDialogService _dialogs;
    private readonly IWindowService _windows;
    private readonly CompositeDisposable _disposables = new();
    private CancellationTokenSource? _imageLoadCts;

    public ViewModelActivator Activator { get; } = new();
    public FavoriteFacesMode Mode { get; }
    public bool IsShareMode => Mode == FavoriteFacesMode.Share;
    public bool IsApplyMode => Mode == FavoriteFacesMode.Apply;

    // UI Properties
    public ObservableCollection<SummaryMugshotViewModel> FavoriteMugshots { get; } = new();
    public ObservableCollection<SummaryMugshotViewModel> FilteredFavoriteMugshots { get; } = new();
    [Reactive] public SummaryMugshotViewModel? SelectedMugshot { get; set; }
    [Reactive] public NpcsMenuSelectionViewModel? CurrentTargetNpc { get; private set; }

    // --- Filter Properties (mirrors the NPCs menu's multi-field filter) ---
    private const string AllFavoritesGroup = "All Favorites";

    [Reactive] public FavoriteFaceSearchType SearchType1 { get; set; } = FavoriteFaceSearchType.Name;
    [Reactive] public FavoriteFaceSearchType SearchType2 { get; set; } = FavoriteFaceSearchType.Mod;
    [Reactive] public FavoriteFaceSearchType SearchType3 { get; set; } = FavoriteFaceSearchType.Group;

    [Reactive] public string SearchText1 { get; set; } = string.Empty;
    [Reactive] public string SearchText2 { get; set; } = string.Empty;
    [Reactive] public string SearchText3 { get; set; } = string.Empty;

    // Per-row Is / Is Not — inverts that row's predicate before it joins the AND/OR set.
    [Reactive] public FilterInversionType SearchInversion1 { get; set; } = FilterInversionType.Is;
    [Reactive] public FilterInversionType SearchInversion2 { get; set; } = FilterInversionType.Is;
    [Reactive] public FilterInversionType SearchInversion3 { get; set; } = FilterInversionType.Is;

    [Reactive] public GenderFilterType SelectedGenderFilter1 { get; set; } = GenderFilterType.Any;
    [Reactive] public GenderFilterType SelectedGenderFilter2 { get; set; } = GenderFilterType.Any;
    [Reactive] public GenderFilterType SelectedGenderFilter3 { get; set; } = GenderFilterType.Any;

    [Reactive] public UniquenessFilterType SelectedUniquenessFilter1 { get; set; } = UniquenessFilterType.Any;
    [Reactive] public UniquenessFilterType SelectedUniquenessFilter2 { get; set; } = UniquenessFilterType.Any;
    [Reactive] public UniquenessFilterType SelectedUniquenessFilter3 { get; set; } = UniquenessFilterType.Any;

    [Reactive] public string? SelectedGroupFilter1 { get; set; }
    [Reactive] public string? SelectedGroupFilter2 { get; set; }
    [Reactive] public string? SelectedGroupFilter3 { get; set; }

    [Reactive] public SearchLogic CurrentSearchLogic { get; set; } = SearchLogic.AND;

    // Per-row input-control visibility (mirrors NpcsView: the row's text box
    // collapses and the matching combo shows when the selected type needs a picker).
    [ObservableAsProperty] public bool IsGenderSearch1 { get; }
    [ObservableAsProperty] public bool IsGenderSearch2 { get; }
    [ObservableAsProperty] public bool IsGenderSearch3 { get; }
    [ObservableAsProperty] public bool IsUniquenessSearch1 { get; }
    [ObservableAsProperty] public bool IsUniquenessSearch2 { get; }
    [ObservableAsProperty] public bool IsUniquenessSearch3 { get; }
    [ObservableAsProperty] public bool IsGroupSearch1 { get; }
    [ObservableAsProperty] public bool IsGroupSearch2 { get; }
    [ObservableAsProperty] public bool IsGroupSearch3 { get; }
    [ObservableAsProperty] public bool IsRaceSearch1 { get; }
    [ObservableAsProperty] public bool IsRaceSearch2 { get; }
    [ObservableAsProperty] public bool IsRaceSearch3 { get; }
    [ObservableAsProperty] public bool IsTextSearch1 { get; }
    [ObservableAsProperty] public bool IsTextSearch2 { get; }
    [ObservableAsProperty] public bool IsTextSearch3 { get; }

    // Distinct race Names + EditorIDs for the Race filter's editable combo, read from
    // Settings.CachedFilterRaces (the NPCs menu populates that cache during init).
    public ObservableCollection<string> AvailableRaces { get; } = new();

    private static bool IsTextType(FavoriteFaceSearchType type) =>
        type is not (FavoriteFaceSearchType.Gender or FavoriteFaceSearchType.Uniqueness or FavoriteFaceSearchType.Group or FavoriteFaceSearchType.Race);

    public ReactiveCommand<Unit, Unit> ClearFiltersCommand { get; }

    // --- Favorite Groups (a separate namespace from NPC groups; members are
    // favorite faces, keyed by their (source NpcFormKey, ModName) pair) ---
    [Reactive] public string SelectedFavoriteGroupName { get; set; } = string.Empty;
    public ObservableCollection<string> AvailableFavoriteGroups { get; } = new();
    public ReactiveCommand<Unit, Unit> AddCurrentFavoriteToGroupCommand { get; }
    public ReactiveCommand<Unit, Unit> RemoveCurrentFavoriteFromGroupCommand { get; }
    public ReactiveCommand<Unit, Unit> AddAllVisibleFavoritesToGroupCommand { get; }
    public ReactiveCommand<Unit, Unit> RemoveAllVisibleFavoritesFromGroupCommand { get; }

    // --- Batch actions (whole-mod favorite add/remove) ---
    public ReactiveCommand<Unit, Unit> AddAllFavoritesFromModCommand { get; }
    public ReactiveCommand<Unit, Unit> RemoveAllFavoritesFromModCommand { get; }

    // Lazily-built source-NPC lookup used to resolve Gender/Uniqueness for a
    // favorite from the main menu's NPC view models (same semantics as the NPCs
    // menu). AllNpcs is stable for the window's lifetime, so building it once is safe.
    private Dictionary<FormKey, NpcsMenuSelectionViewModel>? _sourceNpcMap;

    // Zoom Control Properties
    [Reactive] public double ZoomLevel { get; set; }
    [Reactive] public bool IsZoomLocked { get; set; }
    private readonly Subject<Unit> _refreshImageSizesSubject = new Subject<Unit>();
    public IObservable<Unit> RefreshImageSizesObservable => _refreshImageSizesSubject.AsObservable();
    [Reactive] public bool HasUserManuallyZoomed { get; set; }
    private const double MinZoomPercentage = 1.0;
    private const double MaxZoomPercentage = 1000.0;
    private const double ZoomStepPercentage = 2.5;
    public int MaxMugshotsToFit => _settings.MaxMugshotsToFit;

    // Commands
    public ReactiveCommand<Unit, Unit> ApplyCommand { get; }
    public ReactiveCommand<Unit, Unit> MakeAvailableCommand { get; }
    public ReactiveCommand<Unit, Unit> ShareWithNpcCommand { get; }
    public ReactiveCommand<Unit, Unit> RemoveFromFavoritesCommand { get; }
    public ReactiveCommand<Unit, Unit> CancelCommand { get; } // For Apply mode
    public ReactiveCommand<Unit, Unit> CloseCommand { get; } // For Share mode
    public ReactiveCommand<Unit, Unit> ZoomInCommand { get; }
    public ReactiveCommand<Unit, Unit> ZoomOutCommand { get; }
    public ReactiveCommand<Unit, Unit> ResetZoomCommand { get; }

    public delegate SummaryMugshotViewModel FavoriteMugshotFactory(
        string imagePath,
        FormKey targetNpcFormKey,
        FormKey sourceNpcFormKey,
        string npcDisplayName,
        string modDisplayName,
        string sourceNpcDisplayName,
        bool isGuest, bool isAmbiguous, bool hasIssue, string issueText, bool hasNoData, string noDataText, bool hasMugshot,
        ModSettingViewModel? associatedModSetting
    );

    public event Action? RequestClose;

    public bool Confirmed { get; private set; }

    public FavoriteFacesViewModel(
        Settings settings,
        EnvironmentStateProvider environmentStateProvider,
        NpcConsistencyProvider consistencyProvider,
        NpcSelectionBarViewModel npcsViewModel,
        ModsViewModel modsViewModel,
        Lazy<MainWindowViewModel> lazyMainWindowVm,
        FavoriteFacesMode mode,
        NpcsMenuSelectionViewModel? targetNpcForApply,
        FavoriteMugshotFactory favoriteMugshotFactory,
        IDialogService dialogs,
        IWindowService windows)
    {
        _dialogs = dialogs;
        _windows = windows;
        _settings = settings;
        _environmentStateProvider = environmentStateProvider;
        _consistencyProvider = consistencyProvider;
        _npcsViewModel = npcsViewModel;
        _modsViewModel = modsViewModel;
        _lazyMainWindowVm = lazyMainWindowVm;
        _favoriteMugshotFactory = favoriteMugshotFactory;
        Mode = mode;
        _targetNpcForApply = targetNpcForApply;

        if (Mode == FavoriteFacesMode.Apply)
        {
            CurrentTargetNpc = _targetNpcForApply;
        }
        else // Share Mode
        {
            _npcsViewModel.WhenAnyValue(x => x.SelectedNpc)
                .BindTo(this, x => x.CurrentTargetNpc)
                .DisposeWith(_disposables);
        }

        IObservable<bool> canExecuteWithSelection = this.WhenAnyValue(x => x.SelectedMugshot)
            .Select(mugshot => mugshot != null);

        ApplyCommand = ReactiveCommand.CreateFromTask(ApplyFavoriteAsync, canExecuteWithSelection).DisposeWith(_disposables);
        MakeAvailableCommand = ReactiveCommand.CreateFromTask(MakeFavoriteAvailableAsync, canExecuteWithSelection)
            .DisposeWith(_disposables);
        ShareWithNpcCommand = ReactiveCommand.CreateFromTask(ShareFavoriteWithNpcAsync, canExecuteWithSelection)
            .DisposeWith(_disposables);
        RemoveFromFavoritesCommand = ReactiveCommand.Create(RemoveSelectedFavorite, canExecuteWithSelection)
            .DisposeWith(_disposables);
        CancelCommand = ReactiveCommand.Create(() => RequestClose?.Invoke()).DisposeWith(_disposables);
        CloseCommand = ReactiveCommand.Create(() => RequestClose?.Invoke()).DisposeWith(_disposables);

        // --- Favorite Group commands ---
        IObservable<bool> canActOnCurrentFavorite = this.WhenAnyValue(
            x => x.SelectedMugshot,
            x => x.SelectedFavoriteGroupName,
            (mugshot, groupName) => mugshot != null && !string.IsNullOrWhiteSpace(groupName));
        IObservable<bool> canActOnVisibleFavorites = this.WhenAnyValue(
            x => x.FilteredFavoriteMugshots.Count,
            x => x.SelectedFavoriteGroupName,
            (count, groupName) => count > 0 && !string.IsNullOrWhiteSpace(groupName));

        AddCurrentFavoriteToGroupCommand =
            ReactiveCommand.Create(AddCurrentFavoriteToGroup, canActOnCurrentFavorite).DisposeWith(_disposables);
        RemoveCurrentFavoriteFromGroupCommand =
            ReactiveCommand.Create(RemoveCurrentFavoriteFromGroup, canActOnCurrentFavorite).DisposeWith(_disposables);
        AddAllVisibleFavoritesToGroupCommand =
            ReactiveCommand.CreateFromTask(AddAllVisibleFavoritesToGroupAsync, canActOnVisibleFavorites).DisposeWith(_disposables);
        RemoveAllVisibleFavoritesFromGroupCommand =
            ReactiveCommand.CreateFromTask(RemoveAllVisibleFavoritesFromGroupAsync, canActOnVisibleFavorites).DisposeWith(_disposables);

        // --- Batch action commands (always available: they pick their own mod) ---
        AddAllFavoritesFromModCommand =
            ReactiveCommand.CreateFromTask(() => RunBatchModFavoriteActionAsync(FavoriteBatchAction.Add)).DisposeWith(_disposables);
        RemoveAllFavoritesFromModCommand =
            ReactiveCommand.CreateFromTask(() => RunBatchModFavoriteActionAsync(FavoriteBatchAction.Remove)).DisposeWith(_disposables);

        // Clear Filters Command — the "Clear" button beside the AND/OR radios. Shares its
        // body with the Ctrl+Shift+C hotkey so the two can never drift apart.
        ClearFiltersCommand = ReactiveCommand.Create(ClearSearchFilters).DisposeWith(_disposables);

        // Zoom setup
        ZoomLevel = Math.Max(MinZoomPercentage, Math.Min(MaxZoomPercentage, _settings.NpcsViewZoomLevel));
        IsZoomLocked = _settings.NpcsViewIsZoomLocked;

        ZoomInCommand = ReactiveCommand.Create(() =>
        {
            HasUserManuallyZoomed = true;
            ZoomLevel = Math.Min(MaxZoomPercentage, ZoomLevel + ZoomStepPercentage);
        }).DisposeWith(_disposables);
        ZoomOutCommand = ReactiveCommand.Create(() =>
        {
            HasUserManuallyZoomed = true;
            ZoomLevel = Math.Max(MinZoomPercentage, ZoomLevel - ZoomStepPercentage);
        }).DisposeWith(_disposables);
        ResetZoomCommand = ReactiveCommand.Create(() =>
        {
            IsZoomLocked = false;
            HasUserManuallyZoomed = false;
            _refreshImageSizesSubject.OnNext(Unit.Default);
        }).DisposeWith(_disposables);

        this.WhenAnyValue(x => x.ZoomLevel).Skip(1).Throttle(TimeSpan.FromMilliseconds(100))
            .Subscribe(zoom =>
            {
                if (IsZoomLocked || HasUserManuallyZoomed)
                {
                    _refreshImageSizesSubject.OnNext(Unit.Default);
                }
            }).DisposeWith(_disposables);

        // Per-row input-control visibility (which picker/textbox to show).
        this.WhenAnyValue(x => x.SearchType1).Select(t => t == FavoriteFaceSearchType.Gender)
            .ToPropertyEx(this, x => x.IsGenderSearch1).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.SearchType2).Select(t => t == FavoriteFaceSearchType.Gender)
            .ToPropertyEx(this, x => x.IsGenderSearch2).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.SearchType3).Select(t => t == FavoriteFaceSearchType.Gender)
            .ToPropertyEx(this, x => x.IsGenderSearch3).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.SearchType1).Select(t => t == FavoriteFaceSearchType.Uniqueness)
            .ToPropertyEx(this, x => x.IsUniquenessSearch1).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.SearchType2).Select(t => t == FavoriteFaceSearchType.Uniqueness)
            .ToPropertyEx(this, x => x.IsUniquenessSearch2).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.SearchType3).Select(t => t == FavoriteFaceSearchType.Uniqueness)
            .ToPropertyEx(this, x => x.IsUniquenessSearch3).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.SearchType1).Select(t => t == FavoriteFaceSearchType.Group)
            .ToPropertyEx(this, x => x.IsGroupSearch1).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.SearchType2).Select(t => t == FavoriteFaceSearchType.Group)
            .ToPropertyEx(this, x => x.IsGroupSearch2).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.SearchType3).Select(t => t == FavoriteFaceSearchType.Group)
            .ToPropertyEx(this, x => x.IsGroupSearch3).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.SearchType1).Select(t => t == FavoriteFaceSearchType.Race)
            .ToPropertyEx(this, x => x.IsRaceSearch1).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.SearchType2).Select(t => t == FavoriteFaceSearchType.Race)
            .ToPropertyEx(this, x => x.IsRaceSearch2).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.SearchType3).Select(t => t == FavoriteFaceSearchType.Race)
            .ToPropertyEx(this, x => x.IsRaceSearch3).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.SearchType1).Select(IsTextType)
            .ToPropertyEx(this, x => x.IsTextSearch1).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.SearchType2).Select(IsTextType)
            .ToPropertyEx(this, x => x.IsTextSearch2).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.SearchType3).Select(IsTextType)
            .ToPropertyEx(this, x => x.IsTextSearch3).DisposeWith(_disposables);

        // Seed the Race combo from the shared cache the NPCs menu builds during init.
        foreach (string race in _settings.CachedFilterRaces)
        {
            AvailableRaces.Add(race);
        }

        // When a row's type changes, clear inputs that no longer apply so a hidden
        // filter can't silently keep narrowing results (mirrors NpcsView).
        this.WhenAnyValue(x => x.SearchType1).ObserveOn(RxApp.MainThreadScheduler).Subscribe(type =>
        {
            if (type is FavoriteFaceSearchType.Group or FavoriteFaceSearchType.Gender or FavoriteFaceSearchType.Uniqueness)
            {
                SearchText1 = string.Empty;
            }

            if (type != FavoriteFaceSearchType.Group)
            {
                SelectedGroupFilter1 = null;
            }
        }).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.SearchType2).ObserveOn(RxApp.MainThreadScheduler).Subscribe(type =>
        {
            if (type is FavoriteFaceSearchType.Group or FavoriteFaceSearchType.Gender or FavoriteFaceSearchType.Uniqueness)
            {
                SearchText2 = string.Empty;
            }

            if (type != FavoriteFaceSearchType.Group)
            {
                SelectedGroupFilter2 = null;
            }
        }).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.SearchType3).ObserveOn(RxApp.MainThreadScheduler).Subscribe(type =>
        {
            if (type is FavoriteFaceSearchType.Group or FavoriteFaceSearchType.Gender or FavoriteFaceSearchType.Uniqueness)
            {
                SearchText3 = string.Empty;
            }

            if (type != FavoriteFaceSearchType.Group)
            {
                SelectedGroupFilter3 = null;
            }
        }).DisposeWith(_disposables);

        // Normalize deserialized group sets to case-insensitive membership (JSON
        // round-trips a HashSet with the default comparer), then seed the combos.
        foreach (FavoriteFaceGroupAssignment assignment in _settings.FavoriteFacesGroupAssignments)
        {
            if (!Equals(assignment.Groups.Comparer, StringComparer.OrdinalIgnoreCase))
            {
                assignment.Groups = new HashSet<string>(assignment.Groups, StringComparer.OrdinalIgnoreCase);
            }
        }
        UpdateAvailableFavoriteGroups();

        // Filter subscription — recompute the filtered set when any row (or the
        // AND/OR logic) changes. Each row bundles its 6 inputs into one Unit stream.
        IObservable<Unit> filter1Changes = this.WhenAnyValue(
            x => x.SearchText1, x => x.SearchType1, x => x.SearchInversion1, x => x.SelectedGenderFilter1, x => x.SelectedUniquenessFilter1, x => x.SelectedGroupFilter1,
            (_, _, _, _, _, _) => Unit.Default);
        IObservable<Unit> filter2Changes = this.WhenAnyValue(
            x => x.SearchText2, x => x.SearchType2, x => x.SearchInversion2, x => x.SelectedGenderFilter2, x => x.SelectedUniquenessFilter2, x => x.SelectedGroupFilter2,
            (_, _, _, _, _, _) => Unit.Default);
        IObservable<Unit> filter3Changes = this.WhenAnyValue(
            x => x.SearchText3, x => x.SearchType3, x => x.SearchInversion3, x => x.SelectedGenderFilter3, x => x.SelectedUniquenessFilter3, x => x.SelectedGroupFilter3,
            (_, _, _, _, _, _) => Unit.Default);
        IObservable<Unit> logicChanges = this.WhenAnyValue(x => x.CurrentSearchLogic).Select(_ => Unit.Default);

        Observable.Merge(filter1Changes, filter2Changes, filter3Changes, logicChanges)
            .Throttle(TimeSpan.FromMilliseconds(150))
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(_ => ApplyFilters())
            .DisposeWith(_disposables);

        // Also refresh filters when the source collection changes
        FavoriteMugshots.CollectionChanged += (s, e) => ApplyFilters();

        this.WhenActivated((CompositeDisposable d) => { LoadFavoritesAsync().ConfigureAwait(false); });
    }

    /// <summary>
    /// Backs both the "Clear" button and the Ctrl+Shift+C hotkey: resets the filter *values*,
    /// leaving the chosen search-field types (and the AND/OR logic) in place. See
    /// <see cref="ISearchFilterHost.ClearSearchFilters"/>.
    ///
    /// Every value is reset regardless of which type its row is currently showing, since a
    /// stale value on a hidden control would come back into effect the moment the user
    /// reselects that type. Unlike the NPCs view, every type offered here has a neutral value
    /// (blank text, no group, Gender/Uniqueness "Any"), so no row ever has to give up its type.
    ///
    /// The setters feed the throttled pipeline in the constructor, so this coalesces into a
    /// single <see cref="ApplyFilters"/> pass.
    /// </summary>
    public void ClearSearchFilters()
    {
        SearchText1 = string.Empty;
        SearchText2 = string.Empty;
        SearchText3 = string.Empty;
        SelectedGroupFilter1 = null;
        SelectedGroupFilter2 = null;
        SelectedGroupFilter3 = null;
        SelectedGenderFilter1 = GenderFilterType.Any;
        SelectedGenderFilter2 = GenderFilterType.Any;
        SelectedGenderFilter3 = GenderFilterType.Any;
        SelectedUniquenessFilter1 = UniquenessFilterType.Any;
        SelectedUniquenessFilter2 = UniquenessFilterType.Any;
        SelectedUniquenessFilter3 = UniquenessFilterType.Any;
        SearchInversion1 = FilterInversionType.Is;
        SearchInversion2 = FilterInversionType.Is;
        SearchInversion3 = FilterInversionType.Is;
    }

    private void ApplyFilters()
    {
        var predicates = new List<Func<SummaryMugshotViewModel, bool>>();
        AddRowPredicate(SearchType1, SearchInversion1, SearchText1, SelectedGenderFilter1, SelectedUniquenessFilter1, SelectedGroupFilter1, predicates);
        AddRowPredicate(SearchType2, SearchInversion2, SearchText2, SelectedGenderFilter2, SelectedUniquenessFilter2, SelectedGroupFilter2, predicates);
        AddRowPredicate(SearchType3, SearchInversion3, SearchText3, SelectedGenderFilter3, SelectedUniquenessFilter3, SelectedGroupFilter3, predicates);

        IEnumerable<SummaryMugshotViewModel> results = FavoriteMugshots;
        if (predicates.Count > 0)
        {
            results = CurrentSearchLogic == SearchLogic.AND
                ? FavoriteMugshots.Where(m => predicates.All(p => p(m)))
                : FavoriteMugshots.Where(m => predicates.Any(p => p(m)));
        }

        var filtered = results.ToList();

        FilteredFavoriteMugshots.Clear();
        foreach (SummaryMugshotViewModel? item in filtered)
        {
            FilteredFavoriteMugshots.Add(item);
        }

        // Trigger image size refresh after filtering
        if (!IsZoomLocked && !HasUserManuallyZoomed)
        {
            _refreshImageSizesSubject.OnNext(Unit.Default);
        }
    }

    /// <summary>
    /// Builds one search row's criterion and adds it to <paramref name="predicates"/>,
    /// flipped when the row is set to "Is Not". A row that yields no criterion (empty
    /// text box, Group left on "All Favorites") stays inactive regardless of Is/Is Not —
    /// inverting "no filter" is still "no filter", not "match nothing". The Gender and
    /// Uniqueness "Any" options are real always-true criteria rather than absent ones,
    /// so "Is Not / Any" correctly matches nothing.
    /// </summary>
    private void AddRowPredicate(
        FavoriteFaceSearchType type, FilterInversionType inversion, string? searchText,
        GenderFilterType genderFilter, UniquenessFilterType uniquenessFilter, string? groupFilter,
        List<Func<SummaryMugshotViewModel, bool>> predicates)
    {
        Func<SummaryMugshotViewModel, bool>? criterion;
        switch (type)
        {
            case FavoriteFaceSearchType.Gender:
                criterion = m => CheckGender(m, genderFilter);
                break;
            case FavoriteFaceSearchType.Uniqueness:
                criterion = m => CheckUniqueness(m, uniquenessFilter);
                break;
            case FavoriteFaceSearchType.Group:
                criterion = BuildGroupPredicate(groupFilter);
                break;
            case FavoriteFaceSearchType.Race:
                criterion = BuildRacePredicate(searchText);
                break;
            default:
                criterion = BuildTextPredicate(type, searchText);
                break;
        }

        if (criterion == null)
        {
            return;
        }

        Func<SummaryMugshotViewModel, bool> match = criterion;
        predicates.Add(inversion == FilterInversionType.IsNot ? m => !match(m) : match);
    }

    private Func<SummaryMugshotViewModel, bool>? BuildTextPredicate(FavoriteFaceSearchType type, string? searchText)
    {
        if (string.IsNullOrWhiteSpace(searchText))
        {
            return null;
        }

        string text = searchText.Trim();
        switch (type)
        {
            case FavoriteFaceSearchType.Name:
                return m =>
                    (m.NpcDisplayName?.Contains(text, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    (m.SourceNpcDisplayName?.Contains(text, StringComparison.OrdinalIgnoreCase) ?? false);
            case FavoriteFaceSearchType.EditorID:
                return m => EditorIdMatches(m, text);
            case FavoriteFaceSearchType.FormKey:
                return m =>
                    m.TargetNpcFormKey.ToString().Contains(text, StringComparison.OrdinalIgnoreCase) ||
                    m.SourceNpcFormKey.ToString().Contains(text, StringComparison.OrdinalIgnoreCase);
            case FavoriteFaceSearchType.Mod:
                return m => m.ModDisplayName?.Contains(text, StringComparison.OrdinalIgnoreCase) ?? false;
            default:
                return null;
        }
    }

    private bool EditorIdMatches(SummaryMugshotViewModel mugshot, string searchText)
    {
        // Target == Source for a favorite, but resolve both for robustness.
        if (_environmentStateProvider.RequiredLinkCache.TryResolve<INpcGetter>(mugshot.TargetNpcFormKey, out INpcGetter? targetGetter)
            && targetGetter.EditorID != null
            && targetGetter.EditorID.Contains(searchText, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        if (_environmentStateProvider.RequiredLinkCache.TryResolve<INpcGetter>(mugshot.SourceNpcFormKey, out INpcGetter? sourceGetter)
            && sourceGetter.EditorID != null
            && sourceGetter.EditorID.Contains(searchText, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        return false;
    }

    private bool CheckGender(SummaryMugshotViewModel mugshot, GenderFilterType filterType)
    {
        if (filterType == GenderFilterType.Any)
        {
            return true;
        }
        // Source NPC not resolvable (e.g. mugshot-only, not in load order) => unknown
        // gender, so it drops out of a concrete filter (matches the NPCs menu).
        NpcsMenuSelectionViewModel? sourceNpc = GetSourceNpc(mugshot.SourceNpcFormKey);
        return filterType switch
        {
            GenderFilterType.Male => sourceNpc?.NpcData?.Gender == Gender.Male,
            GenderFilterType.Female => sourceNpc?.NpcData?.Gender == Gender.Female,
            _ => true
        };
    }

    private bool CheckUniqueness(SummaryMugshotViewModel mugshot, UniquenessFilterType filterType)
    {
        if (filterType == UniquenessFilterType.Any)
        {
            return true;
        }

        NpcsMenuSelectionViewModel? sourceNpc = GetSourceNpc(mugshot.SourceNpcFormKey);
        return filterType switch
        {
            UniquenessFilterType.Unique => sourceNpc?.IsUnique ?? false,
            UniquenessFilterType.Generic => sourceNpc != null && !sourceNpc.IsUnique,
            _ => true
        };
    }

    private Func<SummaryMugshotViewModel, bool>? BuildGroupPredicate(string? selectedGroup)
    {
        if (string.IsNullOrWhiteSpace(selectedGroup) || selectedGroup == AllFavoritesGroup)
        {
            return null;
        }
        return mugshot =>
        {
            HashSet<string>? groups = GetFavoriteGroups(mugshot.TargetNpcFormKey, mugshot.ModDisplayName);
            return groups != null && groups.Contains(selectedGroup);
        };
    }

    private NpcsMenuSelectionViewModel? GetSourceNpc(FormKey sourceNpcFormKey)
    {
        _sourceNpcMap ??= _npcsViewModel.AllNpcs
            .GroupBy(n => n.NpcFormKey)
            .ToDictionary(g => g.Key, g => g.First());
        return _sourceNpcMap.TryGetValue(sourceNpcFormKey, out NpcsMenuSelectionViewModel? vm) ? vm : null;
    }

    // Matches a favorite by its source NPC's race Name or EditorID. A trailing '~'
    // means exact match (e.g. "NordRace~" excludes "NordRaceVampire"). Mirrors the
    // NPCs menu's Race filter (Auxilliary.ParseRaceSearchTerm / RaceMatches).
    private Func<SummaryMugshotViewModel, bool>? BuildRacePredicate(string? searchText)
    {
        if (string.IsNullOrWhiteSpace(searchText))
        {
            return null;
        }

        (string? term, bool exact) = Auxilliary.ParseRaceSearchTerm(searchText);
        if (string.IsNullOrEmpty(term))
        {
            return null;
        }

        var raceInfoCache = new Dictionary<FormKey, (string? Name, string? EditorId)>();
        return mugshot =>
        {
            FormKey? raceKey = GetSourceNpc(mugshot.SourceNpcFormKey)?.NpcData?.RaceFormKey;
            if (raceKey == null || raceKey.Value.IsNull)
            {
                return false;
            }

            (string? Name, string? EditorId) info = GetRaceInfo(raceKey.Value, raceInfoCache);
            return Auxilliary.RaceMatches(info.Name, info.EditorId, term, exact);
        };
    }

    private (string? Name, string? EditorId) GetRaceInfo(
        FormKey raceKey, Dictionary<FormKey, (string? Name, string? EditorId)> cache)
    {
        if (cache.TryGetValue(raceKey, out (string? Name, string? EditorId) cached))
        {
            return cached;
        }

        (string? Name, string? EditorId) result = (null, null);
        if (_environmentStateProvider.RequiredLinkCache.TryResolve<IRaceGetter>(raceKey, out IRaceGetter? race))
        {
            result = (race.Name?.String, race.EditorID);
        }

        cache[raceKey] = result;
        return result;
    }

    // --- Favorite group storage helpers (keyed per favorite: source NPC + mod) ---
    private FavoriteFaceGroupAssignment? FindFavoriteGroupRecord(FormKey npcFormKey, string modName) =>
        _settings.FavoriteFacesGroupAssignments.FirstOrDefault(a =>
            a.NpcFormKey.Equals(npcFormKey) && string.Equals(a.ModName, modName, StringComparison.Ordinal));

    private HashSet<string>? GetFavoriteGroups(FormKey npcFormKey, string modName) =>
        FindFavoriteGroupRecord(npcFormKey, modName)?.Groups;

    private HashSet<string> GetOrCreateFavoriteGroups(FormKey npcFormKey, string modName)
    {
        FavoriteFaceGroupAssignment? record = FindFavoriteGroupRecord(npcFormKey, modName);
        if (record == null)
        {
            record = new FavoriteFaceGroupAssignment
            {
                NpcFormKey = npcFormKey,
                ModName = modName,
                Groups = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            };
            _settings.FavoriteFacesGroupAssignments.Add(record);
        }
        return record.Groups;
    }

    // --- Favorite group commands ---
    private void AddCurrentFavoriteToGroup()
    {
        if (SelectedMugshot == null || string.IsNullOrWhiteSpace(SelectedFavoriteGroupName))
        {
            return;
        }

        string groupName = SelectedFavoriteGroupName.Trim();
        HashSet<string> groups = GetOrCreateFavoriteGroups(SelectedMugshot.TargetNpcFormKey, SelectedMugshot.ModDisplayName);
        if (groups.Add(groupName))
        {
            UpdateAvailableFavoriteGroups();
            ApplyFilters();
        }
    }

    private void RemoveCurrentFavoriteFromGroup()
    {
        if (SelectedMugshot == null || string.IsNullOrWhiteSpace(SelectedFavoriteGroupName))
        {
            return;
        }

        string groupName = SelectedFavoriteGroupName.Trim();
        FavoriteFaceGroupAssignment? record = FindFavoriteGroupRecord(SelectedMugshot.TargetNpcFormKey, SelectedMugshot.ModDisplayName);
        if (record != null && record.Groups.Remove(groupName))
        {
            if (record.Groups.Count == 0)
            {
                _settings.FavoriteFacesGroupAssignments.Remove(record);
            }

            UpdateAvailableFavoriteGroups();
            ApplyFilters();
        }
    }

    private async Task AddAllVisibleFavoritesToGroupAsync()
    {
        if (FilteredFavoriteMugshots.Count == 0 || string.IsNullOrWhiteSpace(SelectedFavoriteGroupName))
        {
            return;
        }

        string groupName = SelectedFavoriteGroupName.Trim();
        if (!await _dialogs.ConfirmAsync(
                $"Add all {FilteredFavoriteMugshots.Count} currently visible favorite(s) to the group '{groupName}'?",
                "Confirm Add Visible Favorites"))
        {
            return;
        }

        bool changed = false;
        foreach (SummaryMugshotViewModel mugshot in FilteredFavoriteMugshots)
        {
            HashSet<string> groups = GetOrCreateFavoriteGroups(mugshot.TargetNpcFormKey, mugshot.ModDisplayName);
            if (groups.Add(groupName))
            {
                changed = true;
            }
        }
        if (changed)
        {
            UpdateAvailableFavoriteGroups();
        }

        ApplyFilters();
    }

    private async Task RemoveAllVisibleFavoritesFromGroupAsync()
    {
        if (FilteredFavoriteMugshots.Count == 0 || string.IsNullOrWhiteSpace(SelectedFavoriteGroupName))
        {
            return;
        }

        string groupName = SelectedFavoriteGroupName.Trim();
        if (!await _dialogs.ConfirmAsync(
                $"Remove all {FilteredFavoriteMugshots.Count} currently visible favorite(s) from the group '{groupName}'?",
                "Confirm Remove Visible Favorites"))
        {
            return;
        }

        bool changed = false;
        // Snapshot first: removing now-empty records mutates the settings list.
        foreach (SummaryMugshotViewModel? mugshot in FilteredFavoriteMugshots.ToList())
        {
            FavoriteFaceGroupAssignment? record = FindFavoriteGroupRecord(mugshot.TargetNpcFormKey, mugshot.ModDisplayName);
            if (record != null && record.Groups.Remove(groupName))
            {
                changed = true;
                if (record.Groups.Count == 0)
                {
                    _settings.FavoriteFacesGroupAssignments.Remove(record);
                }
            }
        }
        if (changed)
        {
            UpdateAvailableFavoriteGroups();
        }

        ApplyFilters();
    }

    private void UpdateAvailableFavoriteGroups()
    {
        var distinctGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (FavoriteFaceGroupAssignment assignment in _settings.FavoriteFacesGroupAssignments)
        {
            foreach (string groupName in assignment.Groups)
            {
                if (!string.IsNullOrWhiteSpace(groupName))
                {
                    distinctGroups.Add(groupName.Trim());
                }
            }
        }

        var sortedGroups = distinctGroups.OrderBy(g => g).ToList();
        string? currentSelection = SelectedFavoriteGroupName;
        bool selectionStillExists = false;
        AvailableFavoriteGroups.Clear();
        AvailableFavoriteGroups.Add(AllFavoritesGroup);
        foreach (string? group in sortedGroups)
        {
            AvailableFavoriteGroups.Add(group);
            if (group.Equals(currentSelection, StringComparison.OrdinalIgnoreCase))
            {
                selectionStillExists = true;
            }
        }

        SelectedFavoriteGroupName = selectionStillExists ? currentSelection! : string.Empty;
    }

    // --- Batch actions: favorite (or un-favorite) every appearance a mod provides ---

    /// <summary>
    /// Prompts for a mod, then adds or removes all of its appearances in one step. The picker is
    /// rebuilt on every invocation so its per-mod counts reflect the favorites as they stand now.
    /// </summary>
    private async Task RunBatchModFavoriteActionAsync(FavoriteBatchAction action)
    {
        var selectorVm = new FavoriteBatchModSelectorViewModel(
            action, _modsViewModel.AllModSettings, _settings.FavoriteFaces);

        if (selectorVm.AvailableMods.Count == 0)
        {
            // An empty dropdown would leave the user with nothing to do and no explanation.
            await _dialogs.ShowWarningAsync(
                action == FavoriteBatchAction.Add
                    ? "No mods with appearances are available. Populate the Mods menu first."
                    : "You have no favorites to remove.",
                "Nothing To Do");
            selectorVm.Dispose();
            return;
        }

        await _windows.ShowDialogAsync(selectorVm);

        bool confirmed = selectorVm.Confirmed;
        FavoriteBatchModSelectorViewModel.ModOption? chosenMod = selectorVm.SelectedMod;
        selectorVm.Dispose();
        if (!confirmed || chosenMod == null)
        {
            return;
        }

        if (action == FavoriteBatchAction.Add)
        {
            await AddAllFavoritesFromModAsync(chosenMod.ModName);
        }
        else
        {
            await RemoveAllFavoritesFromModAsync(chosenMod.ModName);
        }
    }

    private async Task AddAllFavoritesFromModAsync(string modName)
    {
        ModSettingViewModel? modSetting = _modsViewModel.AllModSettings.FirstOrDefault(m =>
            m.DisplayName.Equals(modName, StringComparison.OrdinalIgnoreCase));
        if (modSetting == null)
        {
            return;
        }

        // Key each favorite off the mod's own DisplayName, exactly as the mugshot tiles'
        // favorite toggle does, so a batch-added entry is indistinguishable from a manual one.
        int added = 0;
        foreach (FormKey npcFormKey in modSetting.NpcFormKeysToDisplayName.Keys)
        {
            if (_settings.FavoriteFaces.Add((npcFormKey, modSetting.DisplayName)))
            {
                added++;
            }
        }

        if (added > 0)
        {
            ReloadAfterBatchChange();
        }

        int alreadyPresent = modSetting.NpcFormKeysToDisplayName.Count - added;
        await _dialogs.ShowMessageAsync(
            $"Added {added} appearance(s) from '{modSetting.DisplayName}' to your favorites." +
            (alreadyPresent > 0 ? $"{Environment.NewLine}{alreadyPresent} were already favorited." : string.Empty),
            "Favorites Updated");
    }

    private async Task RemoveAllFavoritesFromModAsync(string modName)
    {
        var toRemove = _settings.FavoriteFaces
            .Where(f => string.Equals(f.ModName, modName, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (toRemove.Count == 0)
        {
            await _dialogs.ShowWarningAsync($"You have no favorites from '{modName}'.", "Nothing To Remove");
            return;
        }

        if (!await _dialogs.ConfirmAsync(
                $"Remove all {toRemove.Count} favorite(s) from '{modName}'?",
                "Confirm Remove Favorites"))
        {
            return;
        }

        foreach ((FormKey NpcFormKey, string ModName) favorite in toRemove)
        {
            _settings.FavoriteFaces.Remove(favorite);
            // Drop group memberships alongside the favorite, as removing a single favorite
            // does, so no orphaned assignment lingers in settings.
            FavoriteFaceGroupAssignment? groupRecord = FindFavoriteGroupRecord(favorite.NpcFormKey, favorite.ModName);
            if (groupRecord != null)
            {
                _settings.FavoriteFacesGroupAssignments.Remove(groupRecord);
            }
        }

        UpdateAvailableFavoriteGroups();
        ReloadAfterBatchChange();
    }

    /// <summary>Rebuilds the mugshot list after a batch change, dropping the now-stale selection.</summary>
    private void ReloadAfterBatchChange()
    {
        SelectedMugshot = null;
        if (!IsZoomLocked)
        {
            HasUserManuallyZoomed = false;
        }

        _ = LoadFavoritesAsync();
    }

    private async Task LoadFavoritesAsync()
    {
        // Cancel any previous load and create a new token source for this load operation
        _imageLoadCts?.Cancel();
        _imageLoadCts = new CancellationTokenSource();
        CancellationToken token = _imageLoadCts.Token;

        await Task.Run(() =>
        {
            var npcViewModelMap = _npcsViewModel.AllNpcs.ToDictionary(npc => npc.NpcFormKey);
            string placeholderPath = ResourcePaths.Of("No Mugshot.png");
            var favorites = new List<SummaryMugshotViewModel>();

            foreach ((FormKey sourceNpcKey, string? modName) in _settings.FavoriteFaces.OrderBy(f => f.ModName)
                         .ThenBy(f => f.NpcFormKey.ToString()))
            {
                string sourceNpcName = npcViewModelMap.TryGetValue(sourceNpcKey, out NpcsMenuSelectionViewModel? sNpc)
                    ? sNpc.DisplayName
                    : sourceNpcKey.ToString();
                string imagePath = _npcsViewModel.GetMugshotPathForNpc(modName, sourceNpcKey) ?? placeholderPath;
                bool hasMugshot = !imagePath.Equals(placeholderPath, StringComparison.OrdinalIgnoreCase);

                ModSettingViewModel? modSetting = _modsViewModel.AllModSettings.FirstOrDefault(m =>
                    m.DisplayName.Equals(modName, StringComparison.OrdinalIgnoreCase));
                bool hasNoData = (modSetting == null ||
                                  (!modSetting.CorrespondingFolderPaths.Any() && !modSetting.IsAutoGenerated));

                SummaryMugshotViewModel favVM = _favoriteMugshotFactory(
                    imagePath, sourceNpcKey, sourceNpcKey, sourceNpcName, modName, sourceNpcName,
                    false, false, false, "", hasNoData, "",
                    hasMugshot, modSetting);

                favorites.Add(favVM);
            }
            if (token.IsCancellationRequested)
            {
                return;
            }

            // Switch to UI thread to update collection
            RxApp.MainThreadScheduler.Schedule(() =>
            {
                if (token.IsCancellationRequested)
                {
                    return;
                }

                FavoriteMugshots.Clear();
                foreach (SummaryMugshotViewModel fav in favorites)
                {
                    FavoriteMugshots.Add(fav);
                }

                // ApplyFilters will be triggered by CollectionChanged, but call it explicitly to ensure it runs
                ApplyFilters();
                _refreshImageSizesSubject.OnNext(Unit.Default);

                // Asynchronously load the actual image sources
                Task.Run(async () =>
                {
                    foreach (SummaryMugshotViewModel vm in FavoriteMugshots)
                    {
                        if (token.IsCancellationRequested)
                        {
                            break;
                        }

                        await vm.LoadRealImageAsync(token);
                    }
                }, token);
            });
        });
    }

    private async Task ApplyFavoriteAsync()
    {
        if (SelectedMugshot == null)
        {
            return;
        }

        if (CurrentTargetNpc == null)
        {
            await _dialogs.ShowWarningAsync("Please select an NPC in the main window to apply this face to.", "No NPC Selected");
            return;
        }
        _npcsViewModel.AddGuestAppearance(CurrentTargetNpc.NpcFormKey, SelectedMugshot.ModDisplayName,
            SelectedMugshot.TargetNpcFormKey, SelectedMugshot.SourceNpcDisplayName);
        _consistencyProvider.SetSelectedMod(CurrentTargetNpc.NpcFormKey, SelectedMugshot.ModDisplayName,
            SelectedMugshot.TargetNpcFormKey);

        if (IsApplyMode)
        {
            Confirmed = true;
            RequestClose?.Invoke();
        }
    }

    private async Task MakeFavoriteAvailableAsync()
    {
        if (SelectedMugshot == null)
        {
            return;
        }

        if (CurrentTargetNpc == null)
        {
            await _dialogs.ShowWarningAsync("Please select an NPC in the main window to make this face available to.", "No NPC Selected");
            return;
        }

        // An NPC can't be shared with itself, and it doesn't need to be: this face is already
        // one of its own appearance options. Say so rather than silently doing nothing (the
        // guard in AddGuestAppearance would otherwise drop the request without feedback).
        if (CurrentTargetNpc.NpcFormKey.Equals(SelectedMugshot.TargetNpcFormKey))
        {
            await _dialogs.ShowWarningAsync(
                $"This face already belongs to {CurrentTargetNpc.DisplayName}, so it is already available for that NPC.",
                "Same NPC");
            return;
        }

        _npcsViewModel.AddGuestAppearance(CurrentTargetNpc.NpcFormKey, SelectedMugshot.ModDisplayName,
            SelectedMugshot.TargetNpcFormKey, SelectedMugshot.SourceNpcDisplayName);

        if (IsApplyMode)
        {
            Confirmed = true;
            RequestClose?.Invoke();
        }
    }

    private async Task ShareFavoriteWithNpcAsync()
    {
        if (SelectedMugshot == null)
        {
            return;
        }

        // The face's own source NPC is excluded from the picker: sharing an NPC with itself
        // produces an entry that can never be unshared (see NpcSelectionBarViewModel.AddGuestAppearance).
        var selectorVm = new NpcShareTargetSelectorViewModel(_npcsViewModel.AllNpcs, SelectedMugshot.TargetNpcFormKey);
        await _windows.ShowDialogAsync(selectorVm);

        ShareReturn result = selectorVm.ReturnStatus;

        if ((result == ShareReturn.ShareAndSelect || result == ShareReturn.Share) && selectorVm.SelectedNpc != null)
        {
            FormKey targetNpcKey = selectorVm.SelectedNpc.NpcFormKey;
            _npcsViewModel.AddGuestAppearance(targetNpcKey, SelectedMugshot.ModDisplayName,
                SelectedMugshot.TargetNpcFormKey, SelectedMugshot.SourceNpcDisplayName);
            if (result == ShareReturn.ShareAndSelect)
            {
                _consistencyProvider.SetSelectedMod(targetNpcKey, SelectedMugshot.ModDisplayName,
                    SelectedMugshot.TargetNpcFormKey);
            }
        }
    }

    private void RemoveSelectedFavorite()
    {
        if (SelectedMugshot == null)
        {
            return;
        }

        // Create the tuple that represents the favorite in the settings
        (FormKey TargetNpcFormKey, string ModDisplayName) favoriteTuple = (SelectedMugshot.TargetNpcFormKey, SelectedMugshot.ModDisplayName);

        // Remove the favorite from the persistent settings
        _settings.FavoriteFaces.Remove(favoriteTuple);

        // Drop any group memberships for this favorite so no orphaned assignment
        // lingers in settings, and refresh the group combos if the removal emptied
        // a group entirely.
        FavoriteFaceGroupAssignment? groupRecord = FindFavoriteGroupRecord(favoriteTuple.Item1, favoriteTuple.Item2);
        if (groupRecord != null)
        {
            _settings.FavoriteFacesGroupAssignments.Remove(groupRecord);
            UpdateAvailableFavoriteGroups();
        }

        // Remove the favorite from the collection currently displayed in the UI
        FavoriteMugshots.Remove(SelectedMugshot);

        // Clear the selection
        SelectedMugshot = null;

        // If zoom isn't locked, trigger a refresh to repack the remaining images.
        if (!IsZoomLocked)
        {
            HasUserManuallyZoomed = false;
            _refreshImageSizesSubject.OnNext(Unit.Default);
        }
    }

    public void Dispose()
    {
        GC.SuppressFinalize(this);
        _imageLoadCts?.Cancel(); // Cancel any running image loads when the window closes
        _disposables.Dispose();
    }
}
