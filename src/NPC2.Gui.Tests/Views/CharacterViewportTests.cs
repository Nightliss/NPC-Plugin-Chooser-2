using Autofac;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using FluentAssertions;
using Mutagen.Bethesda.Plugins;
using NPC2.Gui.Services.CharacterViewerHost;
using NPC2.Gui.Tests.TestSupport;
using NPC2.Gui.ViewModels;
using NPC2.Gui.Views;
using NPC2.Gui.Views.Viewport;
using Xunit;
using static NPC2.Gui.Tests.TestSupport.ViewHelpers;

namespace NPC2.Gui.Tests.Views;

[Collection(StaticStateGroup.Name)]
public sealed class CharacterViewportTests : IDisposable
{
    private static readonly FormKey Npc = new(ModKey.FromNameAndExtension("Skyrim.esm"), 0x13BBF);

    private readonly GuiHarness _harness = new();

    public void Dispose() => _harness.Dispose();

    private InternalMugshotPreviewViewModel NewPreview() => _harness.Build().Resolve<InternalMugshotPreviewViewModel>();

    private static void Pump(int rounds)
    {
        for (int i = 0; i < rounds; i++)
        {
            Thread.Sleep(50);
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public async Task LoadWaitsUntilTheGlContextIsReady()
    {
        InternalMugshotPreviewViewModel vm = NewPreview();

        Task load = vm.LoadAsync(Npc);
        await Task.Delay(100);
        load.IsCompleted.Should().BeFalse();
        vm.StatusText.Should().BeEmpty();

        vm.NotifyGlReady();
        await load;

        vm.StatusText.Should().Be("Environment not ready yet.");
    }

    [AvaloniaFact]
    public async Task LoadAfterContextLossWaitsForTheNextContext()
    {
        InternalMugshotPreviewViewModel vm = NewPreview();
        vm.NotifyGlReady();
        vm.NotifyGlLost();

        Task load = vm.LoadAsync(Npc);
        await Task.Delay(100);
        load.IsCompleted.Should().BeFalse();

        vm.NotifyGlReady();
        await load;
    }

    [AvaloniaFact]
    public async Task LoadEndsWithoutTouchingGlWhenTheViewportFailed()
    {
        InternalMugshotPreviewViewModel vm = NewPreview();

        Task load = vm.LoadAsync(Npc);
        vm.NotifyGlFailed("no context");
        await load;

        vm.StatusText.Should().Be("3D view unavailable: no context");
        vm.Viewer.IsGlInitialized.Should().BeFalse();
    }

    [AvaloniaFact]
    public async Task ViewportWithoutAContextShowsTheFailureAndTurnsLiveTilesOff()
    {
        InternalMugshotPreviewViewModel vm = NewPreview();
        _harness.Container.Resolve<SettingsViewModel>().EnableLiveTilesOnSelection = true;
        var view = new LiveTileViewportView { DataContext = vm };
        view.Surface.GlViewport.InitTimeout = TimeSpan.FromMilliseconds(150);
        Task load = vm.LoadAsync(Npc);

        Show(new Window { Width = 300, Height = 300, Content = view });
        Pump(2);
        load.IsCompleted.Should().BeFalse();
        vm.Viewer.IsGlInitialized.Should().BeFalse();

        Pump(10);
        await load;

        vm.GlFailure.Should().NotBeNullOrEmpty();
        view.Surface.FailureOverlay.IsVisible.Should().BeTrue();
        view.Surface.FailureText.Text.Should().Contain(vm.GlFailure!);
        _harness.Container.Resolve<GlViewportFailsafe>().HasReported.Should().BeTrue();
        _harness.Container.Resolve<SettingsViewModel>().EnableLiveTilesOnSelection.Should().BeFalse();
    }

    [AvaloniaFact]
    public void ShutdownDisposesAViewModelWhoseViewportNeverGotAContext()
    {
        InternalMugshotPreviewViewModel vm = NewPreview();
        var view = new LiveTileViewportView { DataContext = vm };
        view.Surface.GlViewport.InitTimeout = TimeSpan.Zero;
        Show(new Window { Width = 300, Height = 300, Content = view });

        vm.RequestViewShutdown().Should().BeTrue();

        vm.IsDisposed.Should().BeTrue();
    }

    [AvaloniaFact]
    public void ViewModelBoundAfterAttachIsSubscribed()
    {
        InternalMugshotPreviewViewModel vm = NewPreview();
        var surface = new CharacterViewportSurface();
        surface.GlViewport.InitTimeout = TimeSpan.Zero;
        Show(new Window { Width = 300, Height = 300, Content = surface });

        surface.DataContext = vm;
        Pump(2);

        vm.RequestViewShutdown().Should().BeTrue();
        vm.IsDisposed.Should().BeTrue();
    }

    [AvaloniaFact]
    public void FullScreenPreviewWindowHostsThePreviewView()
    {
        InternalMugshotPreviewViewModel inner = NewPreview();
        var vm = new FullScreen3DPreviewViewModel(inner, _harness.Container.Resolve<NPC2.Core.Models.Settings>(), "3D Preview — test");
        var window = new FullScreen3DPreviewView { ViewModel = vm, DataContext = vm };

        Show(window);

        window.Title.Should().Be("3D Preview — test");
        Find<InternalMugshotPreviewView>(window).Should().ContainSingle().Which.DataContext.Should().BeSameAs(inner);
        Find<InternalMugshotPreviewView>(window).Single().ShowSettingsControls.Should().BeFalse();
        window.Close();
        inner.IsDisposed.Should().BeTrue();
    }
}
