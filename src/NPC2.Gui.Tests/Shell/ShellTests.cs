using Autofac;
using Autofac.Core;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAssertions;
using NPC2.Core.Services.Ui;
using NPC2.Gui.Services;
using NPC2.Gui.Tests.TestSupport;
using NPC2.Gui.ViewModels;
using NPC2.Gui.Views;
using ReactiveUI;
using Xunit;

namespace NPC2.Gui.Tests.Shell;

[Collection(StaticStateGroup.Name)]
public sealed class ShellTests : IDisposable
{
    private GuiHarness? _harness;

    private GuiHarness Harness => _harness ??= new GuiHarness();

    private AvaloniaUiThread _ui => Harness.Ui;

    private RecordingWindowService _recording => Harness.Windows;

    public void Dispose() => _harness?.Dispose();

    private IContainer Build() => Harness.Build();

    [AvaloniaFact]
    public void EveryRegisteredViewResolves()
    {
        IContainer container = Build();
        var viewServices = container.ComponentRegistry.Registrations
            .SelectMany(r => r.Services.OfType<TypedService>())
            .Select(s => s.ServiceType)
            .Where(t => t.IsGenericType && t.GetGenericTypeDefinition() == typeof(IViewFor<>))
            .ToList();

        viewServices.Should().HaveCountGreaterThanOrEqualTo(12);
        foreach (Type service in viewServices)
        {
            container.Resolve(service).Should().BeAssignableTo<Control>(service.Name);
        }
    }

    private static bool IsUnderlined(RadioButton tab) =>
        tab.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "Bar").BorderBrush is not null and not ISolidColorBrush { Color.A: 0 };

    [AvaloniaFact]
    public void MainWindowOpensWithItsTabs()
    {
        IContainer container = Build();
        var window = (MainWindow)container.Resolve<IViewFor<MainWindowViewModel>>();
        window.ViewModel = container.Resolve<MainWindowViewModel>();
        window.Show();
        window.ViewModel.InitializeApplicationState(isStartup: true);
        Dispatcher.UIThread.RunJobs();

        var tabs = window.GetVisualDescendants().OfType<RadioButton>().ToList();
        tabs.Select(t => t.Content).Should().Equal("NPCs", "Mods", "Mod Issues", "Summary", "Settings", "Run", "Validate");
        tabs.Single(t => (string?)t.Content == "Settings").IsChecked.Should().BeTrue();
        tabs.Where(t => (string?)t.Content != "Settings").Should().OnlyContain(t => !t.IsEnabled);
        tabs.Where(IsUnderlined).Select(t => t.Content).Should().Equal("Settings");
        window.GetVisualDescendants().OfType<SettingsView>().Should().ContainSingle();
        window.Close();
    }

    [AvaloniaFact]
    public async Task DialogServiceRoundTripsConfirm()
    {
        IContainer container = Build();
        RecordingWindowService windows = _recording;
        IDialogService dialogs = container.Resolve<IDialogService>();

        Task<bool> yes = dialogs.ConfirmAsync("Proceed?", "Confirm");
        Dispatcher.UIThread.RunJobs();
        windows.Shown.Should().ContainSingle().Which.Should().BeOfType<ScrollableMessageBoxViewModel>().Which.Choose(true);
        (await yes).Should().BeTrue();

        Task<bool> no = dialogs.ConfirmAsync("Proceed?", "Confirm");
        Dispatcher.UIThread.RunJobs();
        ((ScrollableMessageBoxViewModel)windows.Shown[1]).Choose(false);
        (await no).Should().BeFalse();

        Task<bool?> cancelled = dialogs.ChooseAsync("Which?", "Choose", "A", "B");
        Dispatcher.UIThread.RunJobs();
        ((ScrollableMessageBoxViewModel)windows.Shown[2]).Choose(null);
        (await cancelled).Should().BeNull();
    }

    [AvaloniaFact]
    public void WindowServiceShowsModallyAndClosesThroughTheHandle()
    {
        Build();
        var owner = new Window();
        owner.Show();
        var windows = new WindowService(_ui, _ => owner);
        var progress = new ProgressWindowViewModel();
        int closed = 0;

        IDisposable handle = windows.Show(progress, () => closed++, modal: true);
        Dispatcher.UIThread.RunJobs();

        owner.IsEnabled.Should().BeFalse();
        handle.Dispose();
        Dispatcher.UIThread.RunJobs();

        closed.Should().Be(1);
        owner.IsEnabled.Should().BeTrue();
        handle.Dispose();
        closed.Should().Be(1);
        owner.Close();
    }

    [AvaloniaFact]
    public async Task WindowServiceClosesADialogOnRequestClose()
    {
        Build();
        var windows = new WindowService(_ui);
        var welcome = new WelcomeViewModel();

        Task<bool?> result = windows.ShowDialogAsync(welcome);
        Dispatcher.UIThread.RunJobs();
        welcome.Choose(WelcomeChoice.Wizard);

        (await result).Should().BeTrue();
        welcome.Choice.Should().Be(WelcomeChoice.Wizard);
    }

    [AvaloniaFact]
    public async Task WindowServiceRejectsAViewModelThatIsNotADialog()
    {
        Build();
        var windows = new WindowService(_ui);

        Func<Task> act = () => windows.ShowDialogAsync(new ProgressWindowViewModel());

        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public void ConfirmDialogsReportTheButtonThatClosedThem()
    {
        var invalid = new InvalidSelectionsWindowViewModel([], new RecordingClipboard());
        int closes = 0;
        invalid.RequestClose += () => closes++;
        invalid.Confirm();
        invalid.Confirmed.Should().BeTrue();
        invalid.Cancel();
        invalid.Confirmed.Should().BeFalse();
        closes.Should().Be(2);

        var scope = new ValidationScopeWindowViewModel([]);
        scope.Confirm();
        scope.Confirmed.Should().BeTrue();
        typeof(EasyNpcTransferWindowViewModel).Should().Implement<IDialogViewModel>();
    }

    [AvaloniaFact]
    public async Task UiThreadInvokeRunsInlineOnTheUiThreadAndMarshalsFromOtherThreads()
    {
        int uiThread = Environment.CurrentManagedThreadId;

        int inline = _ui.Invoke(() => Environment.CurrentManagedThreadId);
        inline.Should().Be(uiThread);

        (int caller, int ranOn) = await Task.Run(() => (Environment.CurrentManagedThreadId, _ui.Invoke(() => Environment.CurrentManagedThreadId)));
        caller.Should().NotBe(uiThread);
        ranOn.Should().Be(uiThread);
    }
}
