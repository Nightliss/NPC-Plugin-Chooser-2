using System.Collections.Specialized;
using System.Reactive;
using System.Reactive.Disposables;
using System.Reactive.Disposables.Fluent;
using System.Reactive.Linq;
using NPC2.Core.Models;
using NPC2.Core.Services;
using NPC2.Core.Services.Ui;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;

namespace NPC2.Gui.ViewModels;

public class MainWindowViewModel : ReactiveObject, IDisposable
{
    private readonly NpcSelectionBarViewModel _npcsViewModel;
    private readonly ModsViewModel _modsViewModel;
    private readonly ModIssuesViewModel _modIssuesViewModel;
    private readonly SummaryViewModel _summaryViewModel;
    private readonly SettingsViewModel _settingsViewModel;
    private readonly RunViewModel _runViewModel;
    private readonly ValidateViewModel _validateViewModel;

    private readonly EnvironmentStateProvider _environmentStateProvider;
    private readonly Settings _settings;

    private readonly CompositeDisposable _disposables = new();

    // Per-tab flags marking that the mugshot-source priority changed since
    // that view last loaded. Set when the user reorders the Settings priority
    // list; consumed (and cleared) when the user returns to NPCs/Mods/Summary
    // so the new ordering is applied without requiring a manual reselect.
    private bool _npcsNeedsMugshotPriorityRefresh;
    private bool _modsNeedsMugshotPriorityRefresh;
    private bool _summaryNeedsMugshotPriorityRefresh;

    [Reactive] public ReactiveObject? CurrentViewModel { get; private set; }

    [Reactive] public bool IsNpcsTabSelected { get; set; } // Default tab
    [Reactive] public bool IsModsTabSelected { get; set; }
    [Reactive] public bool IsModIssuesTabSelected { get; set; }
    [Reactive] public bool IsSummaryTabSelected { get; set; }
    [Reactive] public bool IsSettingsTabSelected { get; set; }
    [Reactive] public bool IsRunTabSelected { get; set; }
    [Reactive] public bool IsValidateTabSelected { get; set; }
    [Reactive] public bool AreOtherTabsEnabled { get; private set; }
    [Reactive] public bool IsLoadingFolders { get; set; } = false;
    [Reactive] public string TabStyle { get; set; } = "Box";

    public ReactiveCommand<Unit, bool?> ShowMeshSurveyCommand { get; }

    public MainWindowViewModel(
        NpcSelectionBarViewModel npcsViewModel,
        ModsViewModel modsViewModel,
        ModIssuesViewModel modIssuesViewModel,
        SummaryViewModel summaryViewModel,
        SettingsViewModel settingsViewModel,
        RunViewModel runViewModel,
        ValidateViewModel validateViewModel,
        EnvironmentStateProvider environmentStateProvider,
        Settings settings,
        IWindowService windows,
        Func<MeshSurveyViewModel> meshSurveyFactory)
    {
        ShowMeshSurveyCommand = ReactiveCommand.CreateFromTask(() => windows.ShowDialogAsync(meshSurveyFactory()))
            .DisposeWith(_disposables);

        _npcsViewModel = npcsViewModel;
        _modsViewModel = modsViewModel;
        _modIssuesViewModel = modIssuesViewModel;
        _summaryViewModel = summaryViewModel;
        _settingsViewModel = settingsViewModel;
        _runViewModel = runViewModel;
        _validateViewModel = validateViewModel;
        _environmentStateProvider = environmentStateProvider;
        _settings = settings;

        AreOtherTabsEnabled = false;

        TabStyle = _settingsViewModel.SelectedTabStyle;
        _settingsViewModel.WhenAnyValue(x => x.SelectedTabStyle)
            .Subscribe(style => TabStyle = style)
            .DisposeWith(_disposables);

        Observable.CombineLatest(
                _environmentStateProvider.WhenAnyValue(x => x.Status),
                _settingsViewModel.WhenAnyValue(x => x.ModsFolder),
                this.WhenAnyValue(x => x.IsLoadingFolders),
                (status, _, isLoading) =>
                    status == EnvironmentStateProvider.EnvironmentStatus.Valid &&
                    !string.IsNullOrWhiteSpace(_settings.ModsFolder) &&
                    UserRoots.DirectoryExists(_settings.ModsFolder) &&
                    !isLoading
            )
            .Skip(1)
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(conditionsMet =>
            {
                AreOtherTabsEnabled = conditionsMet;
                if (!conditionsMet && CurrentViewModel != _settingsViewModel)
                {
                    CurrentViewModel = _settingsViewModel;
                    IsSettingsTabSelected = true;
                    IsNpcsTabSelected = false;
                    IsModsTabSelected = false;
                    IsModIssuesTabSelected = false;
                    IsRunTabSelected = false;
                    IsValidateTabSelected = false;
                }
            }).DisposeWith(_disposables);

        // Flags are consumed on tab activation below; CollectionChanged fires on Move, so a drag-reorder counts.
        Observable.FromEventPattern<NotifyCollectionChangedEventHandler, NotifyCollectionChangedEventArgs>(
                h => _settingsViewModel.MugshotSourcePriority.CollectionChanged += h,
                h => _settingsViewModel.MugshotSourcePriority.CollectionChanged -= h)
            .Subscribe(_ =>
            {
                _npcsNeedsMugshotPriorityRefresh = true;
                _modsNeedsMugshotPriorityRefresh = true;
                _summaryNeedsMugshotPriorityRefresh = true;
            }).DisposeWith(_disposables);

        this.WhenAnyValue(x => x.IsNpcsTabSelected)
            .Where(isSelected => isSelected && AreOtherTabsEnabled)
            .Subscribe(_ =>
            {
                if (CurrentViewModel != _npcsViewModel)
                {
                    CurrentViewModel = _npcsViewModel;
                }

                if (_npcsNeedsMugshotPriorityRefresh)
                {
                    _npcsNeedsMugshotPriorityRefresh = false;
                    _npcsViewModel.RefreshCurrentNpcAppearanceSources();
                }
            }).DisposeWith(_disposables);

        this.WhenAnyValue(x => x.IsModsTabSelected)
            .Where(isSelected => isSelected && AreOtherTabsEnabled)
            .Subscribe(_ =>
            {
                if (CurrentViewModel != _modsViewModel)
                {
                    CurrentViewModel = _modsViewModel;
                }

                if (_modsNeedsMugshotPriorityRefresh)
                {
                    _modsNeedsMugshotPriorityRefresh = false;
                    _modsViewModel.RefreshCurrentModMugshots();
                }
            }).DisposeWith(_disposables);

        this.WhenAnyValue(x => x.IsModIssuesTabSelected)
            .Where(isSelected => isSelected && AreOtherTabsEnabled)
            .Subscribe(_ =>
            {
                if (CurrentViewModel != _modIssuesViewModel)
                {
                    CurrentViewModel = _modIssuesViewModel;
                }
                _modIssuesViewModel.EnsureLoaded();
            }).DisposeWith(_disposables);

        this.WhenAnyValue(x => x.IsSummaryTabSelected)
            .Where(isSelected => isSelected && AreOtherTabsEnabled)
            .Subscribe(_ =>
            {
                if (CurrentViewModel != _summaryViewModel)
                {
                    CurrentViewModel = _summaryViewModel;
                }

                if (_summaryNeedsMugshotPriorityRefresh)
                {
                    _summaryNeedsMugshotPriorityRefresh = false;
                    _summaryViewModel.RefreshDisplay();
                }
            }).DisposeWith(_disposables);

        this.WhenAnyValue(x => x.IsSettingsTabSelected)
            .Where(isSelected => isSelected)
            .Subscribe(_ =>
            {
                if (CurrentViewModel != _settingsViewModel)
                {
                    CurrentViewModel = _settingsViewModel;
                }
            }).DisposeWith(_disposables);

        this.WhenAnyValue(x => x.IsRunTabSelected)
            .Where(isSelected => isSelected && AreOtherTabsEnabled)
            .Subscribe(_ =>
            {
                if (CurrentViewModel != _runViewModel)
                {
                    CurrentViewModel = _runViewModel;
                }
            }).DisposeWith(_disposables);

        this.WhenAnyValue(x => x.IsValidateTabSelected)
            .Where(isSelected => isSelected && AreOtherTabsEnabled)
            .Subscribe(_ =>
            {
                if (CurrentViewModel != _validateViewModel)
                {
                    CurrentViewModel = _validateViewModel;
                }
            }).DisposeWith(_disposables);
    }

    public void InitializeApplicationState(bool isStartup)
    {
        bool gameEnvironmentCanBeCreated =
            _environmentStateProvider.Status == EnvironmentStateProvider.EnvironmentStatus.Valid;
        bool modsFolderIsValid =
            !string.IsNullOrWhiteSpace(_settings.ModsFolder) && UserRoots.DirectoryExists(_settings.ModsFolder);
        bool conditionsMet = gameEnvironmentCanBeCreated && modsFolderIsValid;

        AreOtherTabsEnabled = conditionsMet;

        if (conditionsMet)
        {
            if (isStartup)
            {
                CurrentViewModel = _npcsViewModel;
                IsNpcsTabSelected = true;
                IsModsTabSelected = false;
                IsModIssuesTabSelected = false;
                IsSettingsTabSelected = false;
                IsRunTabSelected = false;
                IsValidateTabSelected = false;
            }
        }
        else
        {
            if (CurrentViewModel != _settingsViewModel || isStartup)
            {
                CurrentViewModel = _settingsViewModel;
                IsSettingsTabSelected = true;
            }

            IsNpcsTabSelected = false;
            IsModsTabSelected = false;
            IsModIssuesTabSelected = false;
            IsRunTabSelected = false;
            IsValidateTabSelected = false;
        }
    }

    public void Dispose()
    {
        _disposables.Dispose();
        GC.SuppressFinalize(this);
    }
}
