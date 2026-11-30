using System.Windows.Input;
using Autofac;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using FluentAssertions;
using Mutagen.Bethesda.Plugins;
using NPC2.Core.Models;
using NPC2.Core.Services;
using NPC2.Core.Services.Ui;
using NPC2.Gui.Services;
using NPC2.Gui.Tests.TestSupport;
using NPC2.Gui.ViewModels;
using NPC2.Gui.Views;
using ReactiveUI;
using SkyRender.Offscreen;
using Splat;
using Xunit;
using static NPC2.Gui.Tests.TestSupport.ViewHelpers;

namespace NPC2.Gui.Tests.Views;

[Collection(StaticStateGroup.Name)]
public sealed class ResultViewsTests : IDisposable
{
    private readonly StaticStateGuard _guard = new(immediateSchedulers: false);
    private readonly IDependencyResolver _originalLocator = (IDependencyResolver)Locator.Current;
    private readonly AvaloniaUiThread _ui = new();
    private readonly IContainer _container;
    private readonly RecordingClipboard _clipboard = new();
    private readonly RecordingDialogService _dialogs = new();
    private readonly StubFilePicker _filePicker = new();
    private readonly List<Window> _windows = [];

    public ResultViewsTests()
    {
        var recording = new RecordingWindowService(new WindowService(_ui));
        _container = GuiComposition.Build(new Settings(), _ui, recording, new DialogService(recording),
            builder => builder.RegisterType<StubOffscreenRenderer>().As<IOffscreenRenderer>().SingleInstance());
    }

    public void Dispose()
    {
        foreach (Window window in _windows)
        {
            window.Close();
        }

        _container.Dispose();
        Locator.SetLocator(_originalLocator);
        _guard.Dispose();
    }

    private TView Open<TView, TViewModel>(TViewModel viewModel)
        where TView : Window
        where TViewModel : class
    {
        var view = (TView)_container.Resolve<IViewFor<TViewModel>>();
        ((IViewFor)view).ViewModel = viewModel;
        _windows.Add(view);
        view.Show();
        Dispatcher.UIThread.RunJobs();
        return view;
    }

    private static ValidationIssue Issue(ValidationSeverity severity, string text) =>
        new() { Severity = severity, Check = ValidationCheckKind.Record, NpcDisplayName = "Npc", Issue = text };

    [AvaloniaFact]
    public void ValidateViewButtonsRunTheViewModelCommands()
    {
        ValidateViewModel vm = _container.Resolve<ValidateViewModel>();
        var host = new Window { Content = _container.Resolve<IViewFor<ValidateViewModel>>() };
        ((IViewFor)host.Content).ViewModel = vm;
        _windows.Add(host);
        host.Show();
        Dispatcher.UIThread.RunJobs();

        ButtonNamed(host, "Validate Output").Command.Should().BeSameAs(vm.ValidateOutputCommand);
        ButtonNamed(host, "Analyze Masters").Command.Should().BeSameAs(vm.AnalyzeMastersCommand);
    }

    [AvaloniaFact]
    public void RunViewShowsTheLogAndBindsTheRunButton()
    {
        RunViewModel vm = _container.Resolve<RunViewModel>();
        vm.LogLines.Add(new RunLogEntry("hello", RunLogSeverity.Info));
        vm.LogLines.Add(new RunLogEntry("oops", RunLogSeverity.Error));
        IViewFor<RunViewModel> view = _container.Resolve<IViewFor<RunViewModel>>();
        view.ViewModel = vm;
        var host = new Window { Content = view, Width = 900, Height = 600 };
        _windows.Add(host);
        host.Show();
        Dispatcher.UIThread.RunJobs();

        ListBox log = Find<ListBox>(host).Single();
        log.ItemCount.Should().Be(2);
        ButtonNamed(host, vm.RunButtonText).Command.Should().BeSameAs(vm.RunCommand);
        Find<ComboBox>(host).Single().ItemsSource.Should().BeSameAs(vm.AvailableNpcGroups);
    }

    [AvaloniaFact]
    public void SummaryViewBindsItsPagingAndZoomControls()
    {
        SummaryViewModel vm = _container.Resolve<SummaryViewModel>();
        IViewFor<SummaryViewModel> view = _container.Resolve<IViewFor<SummaryViewModel>>();
        view.ViewModel = vm;
        var host = new Window { Content = view, Width = 900, Height = 600 };
        _windows.Add(host);
        host.Show();
        Dispatcher.UIThread.RunJobs();

        ButtonNamed(host, "<").Command.Should().BeSameAs(vm.PreviousPageCommand);
        ButtonNamed(host, ">").Command.Should().BeSameAs(vm.NextPageCommand);
        ButtonNamed(host, "Reset Zoom").Command.Should().BeSameAs(vm.ResetZoomSummaryCommand);
        Find<DataGrid>(host).Single().ItemsSource.Should().BeSameAs(vm.ListItems);
    }

    [AvaloniaFact]
    public void ModIssuesViewBindsTheScanToolbarAndTheIssueTable()
    {
        ModIssuesViewModel vm = _container.Resolve<ModIssuesViewModel>();
        IViewFor<ModIssuesViewModel> view = _container.Resolve<IViewFor<ModIssuesViewModel>>();
        view.ViewModel = vm;
        var host = new Window { Content = view, Width = 1200, Height = 800 };
        _windows.Add(host);
        host.Show();
        Dispatcher.UIThread.RunJobs();

        ButtonNamed(host, "Scan").Command.Should().BeSameAs(vm.ScanCommand);
        ButtonNamed(host, "Rescan All").Command.Should().BeSameAs(vm.RescanAllCommand);
        ButtonNamed(host, "Export CSV").Command.Should().BeSameAs(vm.ExportCsvCommand);
        Find<DataGrid>(host).Single().ItemsSource.Should().BeSameAs(vm.IssueTableRows);
        Find<ListBox>(host).Single().ItemsSource.Should().BeSameAs(vm.FilteredModEntries);
    }

    [AvaloniaFact]
    public void ValidationResultsWindowListsTheFindingsAndCloses()
    {
        var result = new ValidationRunResult { NpcsChecked = 2 };
        result.Issues.Add(Issue(ValidationSeverity.Error, "bad"));
        result.Issues.Add(Issue(ValidationSeverity.Warning, "meh"));
        result.Notes.Add("note");
        var vm = new ValidationResultsWindowViewModel(result, _clipboard, _filePicker, _dialogs);

        int closes = 0;
        vm.RequestClose += () => closes++;
        ValidationResultsWindow window = Open<ValidationResultsWindow, ValidationResultsWindowViewModel>(vm);

        DataGrid grid = Find<DataGrid>(window).Single();
        grid.ItemsSource.Should().BeSameAs(vm.FilteredIssues);
        vm.FilteredIssues.Should().HaveCount(2);
        ButtonNamed(window, "Copy to Clipboard (TSV)").Command.Should().BeSameAs(vm.CopyTsvCommand);
        Press(window, "Close");
        closes.Should().Be(1);
    }

    [AvaloniaFact]
    public void MasterAnalysisResultsWindowListsTheReferences()
    {
        var master = ModKey.FromNameAndExtension("Skyrim.esm");
        var result = new MasterAnalysisResult { TargetPlugin = ModKey.FromNameAndExtension("Face.esp") };
        result.AnalyzedMasters.Add(master);
        result.ReferencesByMaster[master] = [new MasterReference { SourceRecord = "Npc", ReferencePath = "Race" }];
        var vm = new MasterAnalysisResultsWindowViewModel(result, "text", _clipboard, _filePicker, _dialogs);

        MasterAnalysisResultsWindow window = Open<MasterAnalysisResultsWindow, MasterAnalysisResultsWindowViewModel>(vm);

        Find<DataGrid>(window).Single().ItemsSource.Should().BeSameAs(vm.FilteredRows);
        vm.FilteredRows.Should().ContainSingle();
        ButtonNamed(window, "Copy Text").Command.Should().BeSameAs(vm.CopyTextCommand);
    }

    [AvaloniaTheory]
    [InlineData("invalid", true)]
    [InlineData("invalid", false)]
    [InlineData("easynpc", true)]
    [InlineData("easynpc", false)]
    [InlineData("randomize", true)]
    [InlineData("randomize", false)]
    public void ConfirmDialogsSetConfirmedAndRequestClose(string kind, bool confirm)
    {
        (Window window, IDialogViewModel vm, string button) = kind switch
        {
            "invalid" => OpenInvalid(confirm),
            "easynpc" => OpenEasyNpc(confirm),
            _ => OpenRandomize(confirm),
        };
        int closes = 0;
        vm.RequestClose += () => closes++;

        Press(window, button);

        vm.Confirmed.Should().Be(confirm);
        closes.Should().Be(1);
    }

    private (Window, IDialogViewModel, string) OpenInvalid(bool confirm)
    {
        Validator.InvalidSelection[] entries = [new("Npc", "Mod", "Missing record", "000800:Skyrim.esm", "detail")];
        var vm = new InvalidSelectionsWindowViewModel(entries, _clipboard);
        InvalidSelectionsWindow window = Open<InvalidSelectionsWindow, InvalidSelectionsWindowViewModel>(vm);
        Find<DataGrid>(window).Single().ItemsSource.Should().BeSameAs(vm.FilteredRows);
        return (window, vm, confirm ? "Skip and Continue" : "Cancel Run");
    }

    private (Window, IDialogViewModel, string) OpenEasyNpc(bool confirm)
    {
        var options = new EasyNpcTransferWindowOptions("EasyNPC Import", "Import", "will change", "Current", "New", ["note"]);
        EasyNpcTransferRow[] rows = [new("Changed", "Npc", "000800:Skyrim.esm", "A", "B", "", "", "", "") { IsApplicable = true }];
        var vm = new EasyNpcTransferWindowViewModel(options, rows, _clipboard);
        EasyNpcTransferWindow window = Open<EasyNpcTransferWindow, EasyNpcTransferWindowViewModel>(vm);
        window.Title.Should().Be("EasyNPC Import");
        Find<DataGrid>(window).Single().Columns[3].Header.Should().Be("Current");
        return (window, vm, confirm ? "Import (1)" : "Cancel");
    }

    private (Window, IDialogViewModel, string) OpenRandomize(bool confirm)
    {
        var vm = new RandomizeOptionsViewModel(["Mod B", "Mod A"], () => Task.CompletedTask, _dialogs);
        RandomizeOptionsView window = Open<RandomizeOptionsView, RandomizeOptionsViewModel>(vm);
        Find<ListBox>(window).Single().ItemCount.Should().Be(2);
        Find<RadioButton>(window).Single(r => (string?)r.Content == "All NPCs").IsChecked = true;
        vm.Scope.Should().Be(RandomizeScope.AllNpcs);
        return (window, vm, confirm ? "Randomize" : "Cancel");
    }

    [AvaloniaFact]
    public void RescanDoesNotRunWhileAScanIsRunning()
    {
        ModIssuesViewModel vm = _container.Resolve<ModIssuesViewModel>();
        typeof(ModIssuesViewModel).GetProperty(nameof(ModIssuesViewModel.IsScanning))!.SetValue(vm, true);
        Dispatcher.UIThread.RunJobs();
        int runs = 0;
        using IDisposable subscription = vm.RescanModCommand.Subscribe(_ => runs++);

        ((ICommand)vm.RescanModCommand).CanExecute(null).Should().BeFalse();
        vm.RescanModCommand.TryExecute(null);
        Dispatcher.UIThread.RunJobs();

        runs.Should().Be(0);
    }

    [AvaloniaFact]
    public void EasyNpcTransferWindowHidesTheCurrentColumnWhenThereIsNone()
    {
        var options = new EasyNpcTransferWindowOptions("Export", "Export", "exported", null, "Exported", []);
        var vm = new EasyNpcTransferWindowViewModel(options, [], _clipboard);

        EasyNpcTransferWindow window = Open<EasyNpcTransferWindow, EasyNpcTransferWindowViewModel>(vm);

        Find<DataGrid>(window).Single().Columns[3].IsVisible.Should().BeFalse();
    }

    [AvaloniaFact]
    public void RandomizeResultsWindowAppendsACandidateColumnPerRejectedCandidate()
    {
        RandomizeIssueRow[] rows =
        [
            new("Exhausted", "Npc", "000800:Skyrim.esm", "") { CandidateFailures = ["A: x", "B: y"] },
            new("Exhausted", "Other", "000801:Skyrim.esm", "") { CandidateFailures = ["A: x"] },
        ];
        var vm = new RandomizeResultsWindowViewModel("summary", ["note"], rows, _clipboard);
        int closes = 0;
        vm.RequestClose += () => closes++;

        RandomizeResultsWindow window = Open<RandomizeResultsWindow, RandomizeResultsWindowViewModel>(vm);

        DataGrid grid = Find<DataGrid>(window).Single();
        grid.Columns.Should().HaveCount(6);
        grid.Columns[5].Header.Should().Be("Candidate 2");
        Press(window, "Close");
        closes.Should().Be(1);
        vm.Confirmed.Should().BeFalse();
    }

    [AvaloniaFact]
    public void FullScreenImageViewShowsTheImageAndClosesOnClick()
    {
        var bitmap = new WriteableBitmap(new PixelSize(4, 4), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        var vm = new FullScreenImageViewModel(bitmap);

        int closes = 0;
        vm.RequestClose += () => closes++;
        FullScreenImageView window = Open<FullScreenImageView, FullScreenImageViewModel>(vm);

        Find<Image>(window).Single().Source.Should().BeSameAs(bitmap);
        Find<Grid>(window).First().RaiseEvent(new PointerPressedEventArgs(window, new Pointer(0, PointerType.Mouse, true), window, default,
            0, new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), KeyModifiers.None));
        closes.Should().Be(1);
    }

    [AvaloniaFact]
    public void FullScreenImageViewModelLoadsTheFileAndRaisesRequestClose()
    {
        using var temp = new TempDir();
        string path = Path.Combine(temp.Path, "face.png");
        File.WriteAllBytes(path, Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg=="));
        File.Exists(path).Should().BeTrue();
        using var vm = new FullScreenImageViewModel(path);
        int closes = 0;
        vm.RequestClose += () => closes++;
        vm.Close();

        vm.MugshotSource.Should().NotBeNull();
        closes.Should().Be(1);
        vm.Confirmed.Should().BeFalse();
    }

    [AvaloniaFact]
    public void MultiImageDisplayViewBindsZoomAndClosesOnEscape()
    {
        var vm = new MultiImageDisplayViewModel([]);
        int closes = 0;
        vm.RequestClose += () => closes++;
        MultiImageDisplayView window = Open<MultiImageDisplayView, MultiImageDisplayViewModel>(vm);

        Find<Button>(window).Single(b => b.Content as string == "+").Command.Should().BeSameAs(vm.ZoomInCommand);
        Find<Button>(window).Single(b => b.Content as string == "-").Command.Should().BeSameAs(vm.ZoomOutCommand);
        Find<TextBox>(window).Single().Text.Should().Be("100");

        vm.ZoomInCommand.Execute().Subscribe();
        Dispatcher.UIThread.RunJobs();
        vm.ZoomLevel.Should().BeGreaterThan(100);

        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        closes.Should().Be(1);
    }

    [AvaloniaFact]
    public void FavoriteFacesWindowBindsTheFilterRowsAndCloseButtons()
    {
        FavoriteFacesViewModel.Factory factory = _container.Resolve<FavoriteFacesViewModel.Factory>();
        FavoriteFacesViewModel vm = factory(FavoriteFacesViewModel.FavoriteFacesMode.Share, null);
        int closes = 0;
        vm.RequestClose += () => closes++;

        FavoriteFacesWindow window = Open<FavoriteFacesWindow, FavoriteFacesViewModel>(vm);

        ButtonNamed(window, "Clear").Command.Should().BeSameAs(vm.ClearFiltersCommand);
        ButtonNamed(window, "Share with NPC").IsVisible.Should().BeTrue();
        ButtonNamed(window, "Cancel").IsVisible.Should().BeFalse();
        Find<ComboBox>(window).Where(c => c.ItemsSource == FavoriteFacesWindow.SearchTypes).Should().HaveCount(3);
        vm.SearchType1 = FavoriteFaceSearchType.Gender;
        Dispatcher.UIThread.RunJobs();
        vm.IsGenderSearch1.Should().BeTrue();
        vm.IsTextSearch1.Should().BeFalse();

        vm.CloseCommand.Execute().Subscribe();
        Dispatcher.UIThread.RunJobs();
        closes.Should().Be(1);
        vm.Confirmed.Should().BeFalse();
        vm.Dispose();
    }
}
