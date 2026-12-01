using System.Diagnostics;
using System.Reactive;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Reflection;
using Mutagen.Bethesda.Skyrim;
using Noggog;
using NPC2.Core.Models;
using NPC2.Core.Services;
using NPC2.Core.Services.SetupValidation;
using NPC2.Core.Services.Ui;
using NPC2.Gui.Services;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;

namespace NPC2.Gui.ViewModels.SetupWizard;

/// <summary>
/// Every value the wizard can set. The wizard edits a draft and nothing reaches the running app
/// until Finish, when the settings view model applies it in dependency
/// order — so going back and forth never triggers a mods-folder rescan or an environment rebuild,
/// and Cancel leaves everything as it was.
/// </summary>
public sealed record SetupWizardDraft
{
    public SkyrimRelease SkyrimRelease { get; init; } = SkyrimRelease.SkyrimSE;
    public string SkyrimGamePath { get; init; } = string.Empty;
    public string AmethystPluginsPath { get; init; } = string.Empty;
    public string SkyrimIniPath { get; init; } = string.Empty;
    public string ModsFolder { get; init; } = string.Empty;
    public bool FilterByActiveMods { get; init; }
    public string ModlistPath { get; init; } = string.Empty;
    public bool UseCuratedMugshots { get; init; } = true;
    public bool UseFaceFinder { get; init; }
    public bool UseAutoGeneration { get; init; }
    public bool UseLiveTiles { get; init; }
    public string MugshotsFolder { get; init; } = string.Empty;
    public string FaceFinderMugshotsFolder { get; init; } = string.Empty;
    public string AutogenMugshotsFolder { get; init; } = string.Empty;
    public string OutputDirectory { get; init; } = "NPC Output";
    public string OutputPluginName { get; init; } = "NPC";
    public PatchingMode PatchingMode { get; init; } = PatchingMode.CreateAndPatch;
    public OutputBackend OutputBackend { get; init; } = OutputBackend.ESP;
    public RecastMode RecastMode { get; init; } = RecastMode.Hybrid;
}

public sealed class SetupWizardViewModel : DialogViewModelBase, IDisposable
{
    private readonly CompositeDisposable _disposables = new();
    private readonly Func<Task<int>> _testFaceFinder;
    private readonly IFilePickerService _filePicker;

    public SetupWizardViewModel(SetupWizardDraft initial, string? appliedModsFolder, int existingModCount,
        Func<Task<int>> testFaceFinder, IFilePickerService filePicker)
    {
        _testFaceFinder = testFaceFinder;
        _filePicker = filePicker;
        AppliedModsFolder = appliedModsFolder;
        ExistingModCount = existingModCount;

        SkyrimRelease = initial.SkyrimRelease;
        SkyrimGamePath = initial.SkyrimGamePath;
        AmethystPluginsPath = initial.AmethystPluginsPath;
        SkyrimIniPath = initial.SkyrimIniPath;
        ModsFolder = initial.ModsFolder;
        FilterByActiveMods = initial.FilterByActiveMods;
        ModlistPath = initial.ModlistPath;
        UseCuratedMugshots = initial.UseCuratedMugshots;
        UseFaceFinder = initial.UseFaceFinder;
        UseAutoGeneration = initial.UseAutoGeneration;
        UseLiveTiles = initial.UseLiveTiles;
        MugshotsFolder = initial.MugshotsFolder;
        FaceFinderMugshotsFolder = initial.FaceFinderMugshotsFolder;
        AutogenMugshotsFolder = initial.AutogenMugshotsFolder;
        OutputDirectory = initial.OutputDirectory;
        OutputPluginName = initial.OutputPluginName;
        PatchingMode = initial.PatchingMode;
        OutputBackend = initial.OutputBackend;
        RecastMode = initial.RecastMode;

        Steps = new List<WizardStep>
        {
            new InstallLocationStep(this),
            new GameVersionStep(this),
            new AmethystPluginsStep(this),
            new SkyrimIniStep(this),
            new GameDataStep(this),
            new ModsFolderStep(this),
            new ModlistFilterStep(this),
            new MugshotSourcesStep(this),
            new MugshotsFolderStep(this),
            new FaceFinderStep(this),
            new AutoGenerationStep(this),
            new OutputDirectoryStep(this),
            new OutputPluginNameStep(this),
            new PatchingModeStep(this),
            new OutputBackendStep(this),
            new SummaryStep(this),
        };
        CurrentStep = Steps[0];

        IObservable<bool> canGoNext = this.WhenAnyValue(x => x.CurrentStep)
            .Select(s => s.WhenAnyValue(x => x.CanProceed))
            .Switch();
        NextCommand = ReactiveCommand.Create(GoNext, canGoNext).DisposeWith(_disposables);
        BackCommand = ReactiveCommand.Create(GoBack, this.WhenAnyValue(x => x.CanGoBack)).DisposeWith(_disposables);
        CancelCommand = ReactiveCommand.Create(() => Close(false)).DisposeWith(_disposables);
        BrowseFolderCommand = ReactiveCommand.CreateFromTask<string>(BrowseFolderAsync).DisposeWith(_disposables);
        BrowseModlistCommand = ReactiveCommand.CreateFromTask(BrowseModlistAsync).DisposeWith(_disposables);
        BrowsePluginsCommand = ReactiveCommand.CreateFromTask(BrowsePluginsAsync).DisposeWith(_disposables);
        BrowseSkyrimIniCommand = ReactiveCommand.CreateFromTask(BrowseSkyrimIniAsync).DisposeWith(_disposables);
        OpenLinkCommand = ReactiveCommand.Create<string>(OpenLink).DisposeWith(_disposables);
        TestFaceFinderCommand = ReactiveCommand.CreateFromTask(TestFaceFinderAsync).DisposeWith(_disposables);

        // Entering a page validates it; editing a draft value re-validates the page being shown.
        this.WhenAnyValue(x => x.CurrentStep)
            .Subscribe(step =>
            {
                RefreshNavigation();
                _ = step.RevalidateAsync();
            })
            .DisposeWith(_disposables);
        Changed
            .Where(e => e.PropertyName is not (nameof(CurrentStep) or nameof(CanGoBack) or nameof(IsLastStep)
                or nameof(StepCounterText) or nameof(NextButtonText) or nameof(FaceFinderTestResult)
                or nameof(LastProbe)))
            .Throttle(TimeSpan.FromMilliseconds(350), RxApp.MainThreadScheduler)
            .Subscribe(change => { _ = CurrentStep.RevalidateAsync(); })
            .DisposeWith(_disposables);
    }

    /// <summary>The mods folder currently applied in the app (null on a fresh install).</summary>
    public string? AppliedModsFolder { get; }
    public int ExistingModCount { get; }

    // ---------------------------------------------------------------- draft values

    [Reactive] public SkyrimRelease SkyrimRelease { get; set; }
    [Reactive] public string SkyrimGamePath { get; set; }
    [Reactive] public string AmethystPluginsPath { get; set; }
    [Reactive] public string SkyrimIniPath { get; set; }
    [Reactive] public string ModsFolder { get; set; }
    [Reactive] public bool FilterByActiveMods { get; set; }
    [Reactive] public string ModlistPath { get; set; }
    [Reactive] public bool UseCuratedMugshots { get; set; }
    [Reactive] public bool UseFaceFinder { get; set; }
    [Reactive] public bool UseAutoGeneration { get; set; }
    [Reactive] public bool UseLiveTiles { get; set; }
    [Reactive] public string MugshotsFolder { get; set; }
    [Reactive] public string FaceFinderMugshotsFolder { get; set; }
    [Reactive] public string AutogenMugshotsFolder { get; set; }
    [Reactive] public string OutputDirectory { get; set; }
    [Reactive] public string OutputPluginName { get; set; }
    [Reactive] public PatchingMode PatchingMode { get; set; }
    [Reactive] public OutputBackend OutputBackend { get; set; }
    [Reactive] public RecastMode RecastMode { get; set; }

    public IReadOnlyList<SkyrimRelease> SkyrimReleases { get; } = SkyrimReleaseChoices.All;
    public IReadOnlyList<PatchingMode> PatchingModes { get; } = Enum.GetValues<PatchingMode>();
    public IReadOnlyList<OutputBackend> OutputBackends { get; } = Enum.GetValues<OutputBackend>();
    public IReadOnlyList<RecastMode> RecastModes { get; } = Enum.GetValues<RecastMode>();

    /// <summary>Last trial environment build (Game Data page); later pages read its Data folder and plugins.</summary>
    [Reactive] public EnvironmentProbe? LastProbe { get; set; }

    /// <summary>The Data folder later checks compare against: the probed one, else the typed path.</summary>
    public string? EffectiveDataFolder =>
        LastProbe?.DataFolderPath ?? (string.IsNullOrWhiteSpace(SkyrimGamePath) ? null : SkyrimGamePath);

    /// <summary>null until the user runs the FaceFinder connection test; then the number of mods it returned (-1: failed).</summary>
    [Reactive] public int? FaceFinderTestResult { get; private set; }

    public SetupWizardDraft ToDraft() => new()
    {
        SkyrimRelease = SkyrimRelease,
        SkyrimGamePath = SkyrimGamePath?.Trim() ?? string.Empty,
        AmethystPluginsPath = AmethystPluginsPath?.Trim() ?? string.Empty,
        SkyrimIniPath = SkyrimIniPath?.Trim() ?? string.Empty,
        ModsFolder = ModsFolder?.Trim() ?? string.Empty,
        FilterByActiveMods = FilterByActiveMods,
        ModlistPath = ModlistPath ?? string.Empty,
        UseCuratedMugshots = UseCuratedMugshots,
        UseFaceFinder = UseFaceFinder,
        UseAutoGeneration = UseAutoGeneration,
        UseLiveTiles = UseLiveTiles,
        MugshotsFolder = MugshotsFolder?.Trim() ?? string.Empty,
        FaceFinderMugshotsFolder = FaceFinderMugshotsFolder?.Trim() ?? string.Empty,
        AutogenMugshotsFolder = AutogenMugshotsFolder?.Trim() ?? string.Empty,
        OutputDirectory = OutputDirectory?.Trim() ?? string.Empty,
        OutputPluginName = Path.GetFileNameWithoutExtension(OutputPluginName?.Trim() ?? string.Empty),
        PatchingMode = PatchingMode,
        OutputBackend = OutputBackend,
        RecastMode = RecastMode,
    };

    // ---------------------------------------------------------------- navigation

    public IReadOnlyList<WizardStep> Steps { get; }
    [Reactive] public WizardStep CurrentStep { get; private set; }
    [Reactive] public bool CanGoBack { get; private set; }
    [Reactive] public bool IsLastStep { get; private set; }
    [Reactive] public string StepCounterText { get; private set; } = string.Empty;
    [Reactive] public string NextButtonText { get; private set; } = "Next >";

    public ReactiveCommand<Unit, Unit> NextCommand { get; }
    public ReactiveCommand<Unit, Unit> BackCommand { get; }
    public ReactiveCommand<Unit, Unit> CancelCommand { get; }
    public ReactiveCommand<string, Unit> BrowseFolderCommand { get; }
    public ReactiveCommand<Unit, Unit> BrowseModlistCommand { get; }
    public ReactiveCommand<Unit, Unit> BrowsePluginsCommand { get; }
    public ReactiveCommand<Unit, Unit> BrowseSkyrimIniCommand { get; }
    public ReactiveCommand<string, Unit> OpenLinkCommand { get; }
    public ReactiveCommand<Unit, Unit> TestFaceFinderCommand { get; }

    internal void GoTo(WizardStep step) => CurrentStep = step;

    private List<WizardStep> ApplicableSteps => Steps.Where(s => s.IsApplicable).ToList();

    private void GoNext()
    {
        List<WizardStep> steps = ApplicableSteps;
        int index = steps.IndexOf(CurrentStep);
        if (index >= steps.Count - 1)
        {
            Close(true);
            return;
        }
        CurrentStep = steps[index + 1];
    }

    private void GoBack()
    {
        List<WizardStep> steps = ApplicableSteps;
        int index = steps.IndexOf(CurrentStep);
        if (index > 0)
        {
            CurrentStep = steps[index - 1];
        }
    }

    private void RefreshNavigation()
    {
        List<WizardStep> steps = ApplicableSteps;
        int index = steps.IndexOf(CurrentStep);
        CanGoBack = index > 0;
        IsLastStep = index == steps.Count - 1;
        StepCounterText = $"Step {index + 1} of {steps.Count}";
        NextButtonText = IsLastStep ? "Finish" : "Next >";
    }

    // ---------------------------------------------------------------- page actions

    /// <summary>Folder picker for the draft property named by <paramref name="propertyName"/>.</summary>
    private async Task BrowseFolderAsync(string propertyName)
    {
        PropertyInfo? property = GetType().GetProperty(propertyName);
        if (property == null)
        {
            return;
        }

        string? current = property.GetValue(this) as string;
        string? initialDirectory = !string.IsNullOrWhiteSpace(current) && UserRoots.DirectoryExists(current) ? current : null;

        string? picked = await _filePicker.PickFolderAsync("Select Folder", initialDirectory);
        if (picked != null)
        {
            property.SetValue(this, picked);
        }
    }

    private async Task PickInto(string title, string fileName, string? current, Action<string> set)
    {
        string? picked = await _filePicker.PickTxtAsync(title, fileName, current);
        if (picked != null)
        {
            set(picked);
        }
    }

    private Task BrowseModlistAsync() => PickInto("Select modlist.txt", "modlist.txt", ModlistPath, p => ModlistPath = p);

    private Task BrowsePluginsAsync() => PickInto("Select the profile's plugins.txt", "plugins.txt", AmethystPluginsPath, p => AmethystPluginsPath = p);

    private Task BrowseSkyrimIniAsync() => PickInto("Select the profile's skyrim.ini", "skyrim.ini", SkyrimIniPath, p => SkyrimIniPath = p);

    private static void OpenLink(string url)
    {
        try
        {
            Auxilliary.OpenUrl(url);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Could not open {url}: {ex.Message}");
        }
    }

    private async Task TestFaceFinderAsync()
    {
        try
        {
            FaceFinderTestResult = await _testFaceFinder();
        }
        catch
        {
            FaceFinderTestResult = -1;
        }
        await CurrentStep.RevalidateAsync();
    }

    public void Dispose() => _disposables.Dispose();
}
