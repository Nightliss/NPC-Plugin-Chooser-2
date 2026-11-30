using Autofac;
using Avalonia.Controls;
using Avalonia.Threading;
using NPC2.Core.Models;
using NPC2.Gui.Services;
using NPC2.Gui.ViewModels;
using ReactiveUI;
using SkyRender.Offscreen;
using Splat;

namespace NPC2.Gui.Tests.TestSupport;

internal sealed class GuiHarness : IDisposable
{
    private readonly StaticStateGuard _guard = new(immediateSchedulers: false);
    private readonly IDependencyResolver _originalLocator = (IDependencyResolver)Locator.Current;
    private IContainer? _container;

    public AvaloniaUiThread Ui { get; } = new();

    public RecordingWindowService Windows { get; private set; } = null!;

    public IContainer Container => _container!;

    public Window? Window { get; private set; }

    public IContainer Build()
    {
        Windows = new RecordingWindowService(new WindowService(Ui));
        _container = GuiComposition.Build(new Settings(), Ui, Windows, new DialogService(Windows),
            builder => builder.RegisterType<StubOffscreenRenderer>().As<IOffscreenRenderer>().SingleInstance());
        return _container;
    }

    public (TView View, TVm Vm) Show<TView, TVm>()
        where TView : Control, IViewFor<TVm>
        where TVm : class
    {
        IContainer container = _container ?? Build();
        TVm vm = container.Resolve<TVm>();
        var view = (TView)container.Resolve<IViewFor<TVm>>();
        view.ViewModel = vm;
        view.DataContext = vm;
        Window = new Window { Width = 1200, Height = 800, Content = view };
        Window.Show();
        return (view, vm);
    }

    public static void Settle(NpcSelectionBarViewModel vm)
    {
        for (int i = 0; i < 40 && vm.CurrentNpcAppearanceMods == null; i++)
        {
            Thread.Sleep(50);
            Dispatcher.UIThread.RunJobs();
        }

        for (int i = 0; i < 4; i++)
        {
            Thread.Sleep(80);
            Dispatcher.UIThread.RunJobs();
        }
    }

    public void Dispose()
    {
        Window?.Close();
        _container?.Dispose();
        Locator.SetLocator(_originalLocator);
        _guard.Dispose();
    }
}
