using System.Collections.ObjectModel;
using System.Reactive.Threading.Tasks;
using Autofac;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using FluentAssertions;
using NPC2.Core.Models;
using NPC2.Core.Services.Ui;
using NPC2.Gui.Services;
using NPC2.Gui.Services.CharacterViewerHost;
using NPC2.Gui.Tests.TestSupport;
using NPC2.Gui.ViewModels;
using NPC2.Gui.Views;
using ReactiveUI;
using Splat;
using Xunit;
using static NPC2.Gui.Tests.TestSupport.ViewHelpers;

namespace NPC2.Gui.Tests.Views;

[Collection(StaticStateGroup.Name)]
public sealed class SurveyAndLinkerViewTests : IDisposable
{
    private readonly StaticStateGuard _guard = new(immediateSchedulers: false);
    private readonly IDependencyResolver _originalLocator = (IDependencyResolver)Locator.Current;
    private readonly AvaloniaUiThread _ui = new();
    private IContainer? _container;
    private RecordingWindowService _recording = null!;

    public void Dispose()
    {
        _container?.Dispose();
        Locator.SetLocator(_originalLocator);
        _guard.Dispose();
    }

    private IContainer Build()
    {
        _recording = new RecordingWindowService(new WindowService(_ui));
        _container = GuiComposition.Build(new Settings(), _ui, _recording, new DialogService(_recording),
            builder => builder.RegisterType<StubOffscreenRenderer>().As<SkyRender.Offscreen.IOffscreenRenderer>().SingleInstance());
        return _container;
    }

    [AvaloniaFact]
    public async Task MainWindowShortcutOpensTheMeshSurveyThroughTheWindowService()
    {
        IContainer container = Build();
        MainWindowViewModel main = container.Resolve<MainWindowViewModel>();

        Task opened = main.ShowMeshSurveyCommand.Execute().ToTask();
        Dispatcher.UIThread.RunJobs();

        MeshSurveyViewModel survey = _recording.Shown.Should().ContainSingle().Which.Should().BeOfType<MeshSurveyViewModel>().Subject;
        await survey.RunAsync();
        survey.IsFinished.Should().BeTrue();
        survey.Title.Should().Be("Mesh Survey — No eligible mods");
        survey.CancelButtonText.Should().Be("Close");

        survey.CancelOrCloseCommand.Execute().Subscribe();
        Dispatcher.UIThread.RunJobs();
        await opened;
        survey.Confirmed.Should().BeTrue();
    }

    [AvaloniaFact]
    public async Task MeshSurveyDialogRunsWhenOpenedAndClosesFromItsButton()
    {
        IContainer container = Build();
        MeshSurveyViewModel vm = container.Resolve<MeshSurveyViewModel>();
        var window = (MeshSurveyDialog)container.Resolve<IViewFor<MeshSurveyViewModel>>();
        window.ViewModel = vm;
        bool closed = false;
        window.Closed += (_, _) => closed = true;

        window.Show();
        for (int i = 0; i < 100 && !vm.IsFinished; i++)
        {
            await Task.Delay(20);
            Dispatcher.UIThread.RunJobs();
        }

        vm.IsFinished.Should().BeTrue();
        window.Title.Should().Be("Mesh Survey — No eligible mods");
        ButtonNamed(window, "Open RenderLogs Folder").Command!.CanExecute(null).Should().BeFalse();

        vm.RequestClose += window.Close;
        Press(window, "Close");

        closed.Should().BeTrue();
    }

    [AvaloniaFact]
    public void FaceFinderLinkerShowsBothListsAndClosesFromItsButton()
    {
        ModFaceFinderLinkerViewModel vm = Reflect.Uninitialized<ModFaceFinderLinkerViewModel>();
        var faceFinder = new ObservableCollection<FaceFinderModItemViewModel> { new("FF One"), new("FF Two") };
        var local = new ObservableCollection<LocalModItemViewModel> { new("Local One") };
        Reflect.SetField(vm, "_filteredFaceFinderMods", new ReadOnlyObservableCollection<FaceFinderModItemViewModel>(faceFinder));
        Reflect.SetField(vm, "_filteredLocalMods", new ReadOnlyObservableCollection<LocalModItemViewModel>(local));
        local[0].Links.Add(new LinkInfo("FF One", LinkState.Manual, local[0]));
        var window = new ModFaceFinderLinkerWindow { ViewModel = vm };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        List<ListBox> lists = Find<ListBox>(window);
        lists.Select(l => l.ItemCount).Should().Equal(2, 1);
        Find<Button>(window).Should().Contain(b => (b.Content as string) == "x");

        typeof(ModFaceFinderLinkerViewModel).Should().Implement<IDialogViewModel>();
        window.Close();
    }

    private sealed class CancelledRunner : MeshSurveyRunner
    {
        public CancelledRunner()
            : base(null!, null!, null!, null!, null!, null!)
        {
        }

        public override Task<string?> RunAsync(IProgress<ProgressInfo> progress, CancellationToken ct) =>
            throw new OperationCanceledException(ct);
    }

    [AvaloniaFact]
    public async Task CancelDuringPrewarmShowsAbortedNotFailed()
    {
        var vm = new MeshSurveyViewModel(Reflect.Uninitialized<CancelledRunner>());

        await vm.RunAsync();

        vm.Title.Should().Be("Mesh Survey — Aborted");
        vm.StatusText.Should().NotStartWith("Survey failed");
        vm.IsFinished.Should().BeTrue();
        vm.CancelButtonText.Should().Be("Close");
    }
}
