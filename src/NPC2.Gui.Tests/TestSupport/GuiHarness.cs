using Autofac;
using NPC2.Core.Models;
using NPC2.Gui.Services;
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

    public IContainer Build()
    {
        Windows = new RecordingWindowService(new WindowService(Ui));
        _container = GuiComposition.Build(new Settings(), Ui, Windows, new DialogService(Windows),
            builder => builder.RegisterType<StubOffscreenRenderer>().As<IOffscreenRenderer>().SingleInstance());
        return _container;
    }

    public void Dispose()
    {
        _container?.Dispose();
        Locator.SetLocator(_originalLocator);
        _guard.Dispose();
    }
}
