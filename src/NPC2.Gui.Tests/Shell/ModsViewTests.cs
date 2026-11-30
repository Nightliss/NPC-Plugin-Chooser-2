using Autofac;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Logging;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAssertions;
using Mutagen.Bethesda.Plugins;
using NPC2.Core.Models;
using NPC2.Gui.Services;
using NPC2.Gui.Tests.TestSupport;
using NPC2.Gui.ViewModels;
using NPC2.Gui.Views;
using ReactiveUI;
using SkyRender.Offscreen;
using Splat;
using Xunit;

namespace NPC2.Gui.Tests.Shell;

[Collection(StaticStateGroup.Name)]
public sealed class ModsViewTests : IDisposable
{
    private readonly StaticStateGuard _guard = new(immediateSchedulers: false);
    private readonly IDependencyResolver _originalLocator = (IDependencyResolver)Locator.Current;
    private readonly AvaloniaUiThread _ui = new();
    private IContainer? _container;

    public void Dispose()
    {
        _container?.Dispose();
        Locator.SetLocator(_originalLocator);
        _guard.Dispose();
    }

    private (ModsView View, ModsViewModel Vm, Window Window) Open(params string[] modNames)
    {
        var recording = new RecordingWindowService(new WindowService(_ui));
        _container = GuiComposition.Build(new Settings(), _ui, recording, new DialogService(recording),
            builder => builder.RegisterType<StubOffscreenRenderer>().As<IOffscreenRenderer>().SingleInstance());
        ModsViewModel vm = _container.Resolve<ModsViewModel>();
        ModSettingViewModel.FromModelFactory factory = _container.Resolve<ModSettingViewModel.FromModelFactory>();
        foreach (string name in modNames)
        {
            Reflect.GetField<List<ModSettingViewModel>>(vm, "_allModSettingsInternal").Add(factory(new ModSetting { DisplayName = name }, vm));
        }

        vm.ApplyFilters();

        var view = (ModsView)_container.Resolve<IViewFor<ModsViewModel>>();
        view.ViewModel = vm;
        var window = new Window { Width = 1200, Height = 800, Content = view };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (view, vm, window);
    }

    [AvaloniaFact]
    public void ModListShowsTheViewModelItemsAndTheLinkRunsShowMugshots()
    {
        (ModsView view, ModsViewModel vm, Window window) = Open("Alpha Mod", "Beta Mod");

        ListBox list = view.GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == "ModSettingsList");
        list.ItemCount.Should().Be(2);
        var texts = list.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        texts.Should().Contain("Alpha Mod").And.Contain("Beta Mod");

        Button link = list.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("link"));
        link.Command.Should().BeSameAs(vm.ShowMugshotsCommand);
        link.CommandParameter.Should().BeSameAs(vm.ModSettingsList[0]);
        window.Close();
    }

    [AvaloniaFact]
    public void BatchButtonRunsItsCommand()
    {
        (ModsView view, ModsViewModel vm, Window window) = Open("Alpha Mod");
        vm.ModSettingsList[0].IncludeOutfits = false;

        Button include = view.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Include");
        include.Command.Should().BeSameAs(vm.BatchIncludeOutfitsCommand);
        window.Close();
    }

    [AvaloniaFact]
    public void ZoomBoxShowsTheZoomLevelAndButtonsStepIt()
    {
        (ModsView view, ModsViewModel vm, Window window) = Open();
        vm.ModsViewZoomLevel = 50;
        Dispatcher.UIThread.RunJobs();

        TextBox box = view.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "ZoomBox");
        box.Text.Should().Be("50.00");

        Button zoomIn = view.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "+");
        zoomIn.Command.Should().BeSameAs(vm.ZoomInModsCommand);
        window.Close();
    }

    [AvaloniaFact]
    public void FolderPathListsAcceptReorderDrops()
    {
        (ModsView view, ModsViewModel vm, Window window) = Open("Alpha Mod");
        vm.ModSettingsList[0].CorrespondingFolderPaths.Add("/mods/Alpha Mod");
        vm.ModSettingsList[0].CorrespondingFolderPaths.Add("/mods/Dependency");
        Dispatcher.UIThread.RunJobs();

        var lists = view.GetVisualDescendants().OfType<ItemsControl>().Where(ReorderDragDrop.GetIsEnabled).ToList();
        lists.Should().ContainSingle();
        lists[0].DataContext.Should().BeSameAs(vm.ModSettingsList[0]);
        lists[0].ItemCount.Should().Be(2);
        window.Close();
    }

    [AvaloniaFact]
    public void PrimaryFolderHidesItsEditButtonsOnly()
    {
        (ModsView view, ModsViewModel vm, Window window) = Open("Alpha Mod");
        vm.ModSettingsList[0].CorrespondingFolderPaths.Add("/mods/Alpha Mod");
        vm.ModSettingsList[0].CorrespondingFolderPaths.Add("/mods/Dependency");
        Dispatcher.UIThread.RunJobs();

        var removeButtons = view.GetVisualDescendants().OfType<Button>().Where(b => b.Content as string == "X").ToList();
        removeButtons.Count(b => b.IsVisible && b.Command == vm.ModSettingsList[0].RemoveFolderPathCommand).Should().Be(1);
        window.Close();
    }

    [AvaloniaFact]
    public void RenamedModStopsTreatingItsOldFolderAsPrimary()
    {
        (ModsView view, ModsViewModel vm, Window window) = Open("Alpha Mod");
        vm.ModSettingsList[0].CorrespondingFolderPaths.Add("/mods/Alpha Mod");
        vm.ModSettingsList[0].CorrespondingFolderPaths.Add("/mods/Dependency");
        Dispatcher.UIThread.RunJobs();

        int VisibleRemoveButtons() => view.GetVisualDescendants().OfType<Button>()
            .Count(b => b.Content as string == "X" && b.IsVisible && b.Command == vm.ModSettingsList[0].RemoveFolderPathCommand);

        VisibleRemoveButtons().Should().Be(1);
        vm.ModSettingsList[0].DisplayName = "Renamed";
        Dispatcher.UIThread.RunJobs();
        VisibleRemoveButtons().Should().Be(2);
        window.Close();
    }

    [AvaloniaFact]
    public void LockButtonReflectsTheFolderLockState()
    {
        (ModsView view, ModsViewModel vm, Window window) = Open("Alpha Mod");
        vm.ModSettingsList[0].CorrespondingFolderPaths.Add("/mods/Alpha Mod");
        vm.ModSettingsList[0].CorrespondingFolderPaths.Add("/mods/Dependency");
        Dispatcher.UIThread.RunJobs();

        Button LockButton() => view.GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("lock") && b.IsVisible);

        LockButton().Classes.Contains("locked").Should().BeFalse();
        vm.ModSettingsList[0].SetFolderLocked("/mods/Dependency", true);
        Dispatcher.UIThread.RunJobs();
        LockButton().Classes.Contains("locked").Should().BeTrue();
        window.Close();
    }

    [AvaloniaFact]
    public void ZoomBoxCommitWithoutAnEditKeepsAutoFit()
    {
        (ModsView view, ModsViewModel vm, Window window) = Open();
        TextBox box = view.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "ZoomBox");
        vm.ModsViewHasUserManuallyZoomed = false;

        box.Focus();
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        vm.ModsViewHasUserManuallyZoomed.Should().BeFalse();
        window.Close();
    }

    [AvaloniaFact]
    public void CtrlRightClickDoesNotOpenTheContextMenu()
    {
        (ModsView view, ModsViewModel vm, Window window) = Open("Alpha Mod");
        ModsMenuMugshotViewModel.Factory tileFactory = _container!.Resolve<ModsMenuMugshotViewModel.Factory>();
        ModsMenuMugshotViewModel tileVm = tileFactory(string.Empty, FormKey.Null, "Lydia", vm, false, [], null, vm.ModSettingsList[0], CancellationToken.None);
        tileVm.ImageWidth = 120;
        tileVm.ImageHeight = 120;
        vm.CurrentModNpcMugshots.Add(tileVm);
        Dispatcher.UIThread.RunJobs();

        Border tile = view.GetVisualDescendants().OfType<Border>().First(b => b.ContextMenu != null);
        Point point = tile.TranslatePoint(new Point(20, 20), window)!.Value;
        window.MouseDown(point, MouseButton.Right, RawInputModifiers.Control | RawInputModifiers.RightMouseButton);
        window.MouseUp(point, MouseButton.Right, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();

        tile.ContextMenu!.IsOpen.Should().BeFalse();
        window.MouseDown(point, MouseButton.Right, RawInputModifiers.RightMouseButton);
        window.MouseUp(point, MouseButton.Right, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        tile.ContextMenu.IsOpen.Should().BeTrue();
        window.Close();
    }

    private sealed class RecordingTarget(DropEffect effect) : IReorderTarget
    {
        public int DragOvers { get; private set; }

        public int Drops { get; private set; }

        public void DragOver(DropRequest request)
        {
            DragOvers++;
            request.Effect = effect;
        }

        public Task Drop(DropRequest request)
        {
            Drops++;
            return Task.CompletedTask;
        }
    }

    private static (RecordingTarget Target, Window Window, ItemsControl List) ReorderHost(DropEffect effect)
    {
        var target = new RecordingTarget(effect);
        var list = new ItemsControl { Background = Brushes.Transparent, DataContext = target, ItemsSource = new List<string> { "a", "b" } };
        ReorderDragDrop.SetIsEnabled(list, true);
        var window = new Window { Width = 300, Height = 300, Content = list };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        ReorderDragDrop.Payload = "a";
        return (target, window, list);
    }

    private static void Raise(Window window, RawDragEventType type)
    {
        window.DragDrop(new Point(10, 10), type, new DataTransfer(), DragDropEffects.Move, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void ReorderHandlersAreNotDoubledByToggling()
    {
        (RecordingTarget target, Window window, ItemsControl list) = ReorderHost(DropEffect.Move);
        ReorderDragDrop.SetIsEnabled(list, false);
        ReorderDragDrop.SetIsEnabled(list, true);

        Raise(window, RawDragEventType.DragEnter);
        int afterEnter = target.DragOvers;
        Raise(window, RawDragEventType.DragOver);
        (target.DragOvers - afterEnter).Should().Be(1);

        ReorderDragDrop.SetIsEnabled(list, false);
        int enabledCount = target.DragOvers;
        Raise(window, RawDragEventType.DragOver);
        target.DragOvers.Should().Be(enabledCount);
        ReorderDragDrop.Payload = null;
        window.Close();
    }

    [AvaloniaFact]
    public void DropIsIgnoredWhenTheTargetRefusesIt()
    {
        (RecordingTarget refusing, Window refusingWindow, _) = ReorderHost(DropEffect.None);
        Raise(refusingWindow, RawDragEventType.DragEnter);
        int refusingBase = refusing.DragOvers;
        Raise(refusingWindow, RawDragEventType.Drop);
        (refusing.DragOvers - refusingBase).Should().Be(1);
        refusing.Drops.Should().Be(0);
        refusingWindow.Close();

        (RecordingTarget accepting, Window acceptingWindow, _) = ReorderHost(DropEffect.Move);
        Raise(acceptingWindow, RawDragEventType.DragEnter);
        int acceptingBase = accepting.DragOvers;
        Raise(acceptingWindow, RawDragEventType.Drop);
        (accepting.DragOvers - acceptingBase).Should().Be(1);
        accepting.Drops.Should().Be(1);
        ReorderDragDrop.Payload = null;
        acceptingWindow.Close();
    }

    [AvaloniaFact]
    public void ViewBindsWithoutBindingErrors()
    {
        var sink = new BindingErrorSink();
        ILogSink? previous = Logger.Sink;
        Logger.Sink = sink;
        try
        {
            (ModsView view, ModsViewModel vm, Window window) = Open("Alpha Mod", "Beta Mod");
            vm.ModSettingsList[0].CorrespondingFolderPaths.Add("/mods/Alpha Mod");
            vm.ModSettingsList[0].CorrespondingFolderPaths.Add("/mods/Dependency");
            vm.ModSettingsList[0].MugShotFolderPaths.Add("/mugshots/Alpha Mod");
            ModsMenuMugshotViewModel.Factory tileFactory = _container!.Resolve<ModsMenuMugshotViewModel.Factory>();
            vm.CurrentModNpcMugshots.Add(tileFactory(string.Empty, FormKey.Null, "Lydia", vm, true,
                [ModKey.FromNameAndExtension("A.esp"), ModKey.FromNameAndExtension("B.esp")],
                ModKey.FromNameAndExtension("A.esp"), vm.ModSettingsList[0], CancellationToken.None));
            Dispatcher.UIThread.RunJobs();
            view.GetVisualDescendants().OfType<Button>().Should().NotBeEmpty();
            Border tile = view.GetVisualDescendants().OfType<Border>().First(b => b.ContextMenu != null);
            tile.ContextMenu!.Open();
            Dispatcher.UIThread.RunJobs();
            tile.ContextMenu.Close();
            window.Close();
        }
        finally
        {
            Logger.Sink = previous;
        }

        sink.Messages.Should().BeEmpty();
    }

    private sealed class BindingErrorSink : ILogSink
    {
        public List<string> Messages { get; } = [];

        public bool IsEnabled(LogEventLevel level, string area) => level >= LogEventLevel.Warning && area is "Binding" or "Property" or "Layout";

        public void Log(LogEventLevel level, string area, object? source, string messageTemplate) => Messages.Add($"{area}: {messageTemplate}");

        public void Log(LogEventLevel level, string area, object? source, string messageTemplate, params object?[] propertyValues) =>
            Messages.Add($"{area}: {messageTemplate} | {string.Join(", ", propertyValues)}");
    }

    [AvaloniaFact]
    public void ModsViewIconsAreEmbeddedAssets()
    {
        foreach (string icon in new[] { "Contains Overrides", "RedDragon", "Multiple Plugins for NPC", "Missing Asset", "Missing Outfit Assets", "Data Folder Assets" })
        {
            AssetLoader.Exists(new Uri($"avares://npc2/Resources/{icon}.png")).Should().BeTrue(icon);
        }
    }

    [Fact]
    public void ZeroConverterMatchesOnlyAnEmptyCollection()
    {
        var zero = (IValueConverter)ModsViewConverters.IsZero;
        zero.Convert(0, typeof(bool), null, System.Globalization.CultureInfo.InvariantCulture).Should().Be(true);
        zero.Convert(3, typeof(bool), null, System.Globalization.CultureInfo.InvariantCulture).Should().Be(false);
    }
}
