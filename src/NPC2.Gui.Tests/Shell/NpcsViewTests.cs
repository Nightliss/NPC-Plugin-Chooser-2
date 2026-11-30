using System.Globalization;
using Autofac;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAssertions;
using Mutagen.Bethesda.Plugins;
using NPC2.Core.Models;
using NPC2.Core.Services;
using NPC2.Core.Services.Ui;
using NPC2.Gui.Tests.TestSupport;
using NPC2.Gui.ViewModels;
using NPC2.Gui.Views;
using Xunit;

namespace NPC2.Gui.Tests.Shell;

[Collection(StaticStateGroup.Name)]
public sealed class NpcsViewTests : IDisposable
{
    private readonly GuiHarness _harness = new();

    public void Dispose() => _harness.Dispose();

    private Window Window => _harness.Window!;

    private IContainer Container => _harness.Container;

    private (NpcsView View, NpcSelectionBarViewModel Vm) Show()
    {
        (NpcsView view, NpcSelectionBarViewModel vm) = _harness.Show<NpcsView, NpcSelectionBarViewModel>();
        GuiHarness.Settle(vm);
        return (view, vm);
    }

    private NpcsMenuSelectionViewModel NewNpc(NpcSelectionBarViewModel vm, string name, uint id)
    {
        IContainer c = Container;
        return new NpcsMenuSelectionViewModel(new FormKey(ModKey.FromNameAndExtension("Skyrim.esm"), id), c.Resolve<EnvironmentStateProvider>(),
            vm, c.Resolve<Auxilliary>(), c.Resolve<Settings>(), c.Resolve<IClipboardService>())
        {
            DisplayName = name,
        };
    }

    [AvaloniaFact]
    public void NpcListShowsTheFilteredNpcsAndSelectionReachesTheViewModel()
    {
        (NpcsView view, NpcSelectionBarViewModel vm) = Show();
        NpcsMenuSelectionViewModel first = NewNpc(vm, "Lydia", 0xA2C8E);
        NpcsMenuSelectionViewModel second = NewNpc(vm, "Ulfric", 0x13BBF);
        vm.FilteredNpcs.Add(first);
        vm.FilteredNpcs.Add(second);
        Dispatcher.UIThread.RunJobs();

        ListBox list = view.FindControl<ListBox>("NpcListBox")!;
        list.ItemCount.Should().Be(2);
        list.Items.Cast<object>().Should().Equal(first, second);
        view.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).Should().Contain(["Lydia", "Ulfric"]);

        list.SelectedItem = second;
        Dispatcher.UIThread.RunJobs();
        vm.SelectedNpc.Should().BeSameAs(second);
    }

    [AvaloniaFact]
    public void SearchTextAndLockZoomBindTwoWayAndButtonsCarryTheirCommands()
    {
        (NpcsView view, NpcSelectionBarViewModel vm) = Show();

        view.GetVisualDescendants().OfType<TextBox>().First(t => ToolTip.GetTip(t) as string == "Enter search term 1").Text = "lyd";
        view.GetVisualDescendants().OfType<CheckBox>().Single(c => c.Content as string == "Lock Zoom").IsChecked = true;
        Dispatcher.UIThread.RunJobs();

        vm.SearchText1.Should().Be("lyd");
        vm.NpcsViewIsZoomLocked.Should().BeTrue();

        var buttons = view.GetVisualDescendants().OfType<Button>().Where(b => b.Command != null).ToList();
        buttons.Single(b => b.Content as string == "Match Load Order").Command.Should().BeSameAs(vm.ImportChoicesFromLoadOrderCommand);
        buttons.Single(b => b.Content as string == "Compare").Command.Should().BeSameAs(vm.CompareSelectedCommand);
        buttons.Single(b => b.Content as string == "+").Command.Should().BeSameAs(vm.ZoomInNpcsCommand);
        buttons.Single(b => b.Content as string == "Reset Zoom").Command.Should().BeSameAs(vm.ResetZoomNpcsCommand);
    }

    [AvaloniaFact]
    public void CollapsingAGroupHidesItsContentThroughTheHeaderButton()
    {
        (NpcsView view, NpcSelectionBarViewModel vm) = Show();
        Button export = view.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Export");
        export.IsEffectivelyVisible.Should().BeTrue();

        vm.GroupAppearanceSelections.ToggleCommand.Execute().Subscribe();
        Dispatcher.UIThread.RunJobs();

        export.IsEffectivelyVisible.Should().BeFalse();
    }

    [AvaloniaFact]
    public void MugshotTilesRenderSizedAndModifierClicksToggleCompare()
    {
        (NpcsView view, _) = Show();
        NpcSelectionBarViewModel.AppearanceModFactory factory = Container.Resolve<NpcSelectionBarViewModel.AppearanceModFactory>();
        var key = new FormKey(ModKey.FromNameAndExtension("Skyrim.esm"), 0xA2C8E);
        NpcsMenuMugshotViewModel tile = factory("Some Mod", "Lydia", key, key, null, null);
        tile.ImageWidth = 200;
        tile.ImageHeight = 240;
        ItemsControl grid = view.FindControl<ItemsControl>("AppearanceModsItemsControl")!;
        grid.ItemsSource = new[] { tile };
        Dispatcher.UIThread.RunJobs();

        Border border = grid.GetVisualDescendants().OfType<Border>().First(b => b.Width == 200);
        border.Height.Should().Be(240);
        view.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).Should().Contain("Some Mod");

        Point center = border.TranslatePoint(new Point(100, 120), Window)!.Value;
        Window.MouseDown(center, MouseButton.Left, RawInputModifiers.Control);
        Window.MouseUp(center, MouseButton.Left, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();
        tile.IsCheckedForCompare.Should().BeTrue();

        CheckBox check = border.GetVisualDescendants().OfType<CheckBox>().Single();
        check.IsChecked.Should().BeTrue();
        check.IsChecked = false;
        Dispatcher.UIThread.RunJobs();
        tile.IsCheckedForCompare.Should().BeFalse();
    }

    [AvaloniaFact]
    public void RowsTilesAndTheirContextMenusProduceNoBindingErrors() =>
        BindingAssert.AssertNoBindingErrors(() =>
        {
            (NpcsView view, NpcSelectionBarViewModel vm) = Show();
            NpcsMenuSelectionViewModel npc = NewNpc(vm, "Lydia", 0xA2C8E);
            vm.FilteredNpcs.Add(npc);
            NpcSelectionBarViewModel.AppearanceModFactory factory = Container.Resolve<NpcSelectionBarViewModel.AppearanceModFactory>();
            NpcsMenuMugshotViewModel tile = factory("Some Mod", "Lydia", npc.NpcFormKey, npc.NpcFormKey, null, null);
            tile.ImageWidth = 200;
            tile.ImageHeight = 240;
            view.FindControl<ItemsControl>("AppearanceModsItemsControl")!.ItemsSource = new[] { tile };
            Dispatcher.UIThread.RunJobs();

            foreach (Border border in view.GetVisualDescendants().OfType<Border>().Where(b => b.ContextMenu != null).ToList())
            {
                border.ContextMenu!.Open(border);
                Dispatcher.UIThread.RunJobs();
                border.ContextMenu.Close();
            }
        });

    private sealed class TileStub : IReorderTarget
    {
        public DropRequest? Last { get; private set; }

        public int Drops { get; private set; }

        public void DragOver(DropRequest request)
        {
            request.Effect = DropEffect.Move;
        }

        public Task Drop(DropRequest request)
        {
            Last = request;
            Drops++;
            return Task.CompletedTask;
        }
    }

    [AvaloniaFact]
    public void TileDropResolvesItsTargetFromTheHitItemOnAWrapLayout()
    {
        var first = new TileStub();
        var second = new TileStub();
        var grid = new ItemsControl
        {
            DataContext = new object(),
            ItemsSource = new List<TileStub> { first, second },
            ItemsPanel = new FuncTemplate<Panel?>(() => new WrapPanel()),
            ItemTemplate = new FuncDataTemplate<TileStub>((_, _) => new Border { Width = 100, Height = 100, Background = Brushes.Gray }),
        };
        ReorderDragDrop.SetIsEnabled(grid, true);
        var window = new Window { Width = 400, Height = 300, Content = grid };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        ReorderDragDrop.Payload = first;
        window.DragDrop(new Point(150, 50), RawDragEventType.DragEnter, new DataTransfer(), DragDropEffects.Move, RawInputModifiers.None);
        window.DragDrop(new Point(150, 50), RawDragEventType.Drop, new DataTransfer(), DragDropEffects.Move, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        ReorderDragDrop.Payload = null;
        window.Close();

        first.Drops.Should().Be(0);
        second.Drops.Should().Be(1);
        second.Last!.TargetItem.Should().BeSameAs(second);
        second.Last.Data.Should().BeSameAs(first);
        second.Last.InsertIndex.Should().Be(-1);
    }

    [AvaloniaFact]
    public void AltArrowNavigatesThroughTheNpcCommands()
    {
        (NpcsView view, NpcSelectionBarViewModel vm) = Show();
        NpcsMenuSelectionViewModel first = NewNpc(vm, "Lydia", 0xA2C8E);
        NpcsMenuSelectionViewModel second = NewNpc(vm, "Ulfric", 0x13BBF);
        vm.FilteredNpcs.Add(first);
        vm.FilteredNpcs.Add(second);
        vm.SelectedNpc = first;
        Dispatcher.UIThread.RunJobs();

        view.FindControl<ListBox>("NpcListBox")!.Focus();
        Window.KeyPress(Key.Down, RawInputModifiers.Alt, PhysicalKey.ArrowDown, null);
        Dispatcher.UIThread.RunJobs();

        vm.SelectedNpc.Should().BeSameAs(second);
    }

    [AvaloniaFact]
    public void SelectionIndicatorConverterFollowsTheConfiguredMode()
    {
        var converter = new SelectionIndicatorConverter();
        var brush = new SolidColorBrush(Colors.Red);

        converter.Convert(new List<object?> { "Bar", brush }, typeof(Thickness), "thickness", CultureInfo.InvariantCulture).Should().Be(new Thickness(3, 0, 0, 0));
        converter.Convert(new List<object?> { "Bar", brush }, typeof(Thickness), "padding", CultureInfo.InvariantCulture).Should().Be(new Thickness(6, 0, 0, 0));
        converter.Convert(new List<object?> { "Text Color", brush }, typeof(Thickness), "thickness", CultureInfo.InvariantCulture).Should().Be(new Thickness(0));
        converter.Convert(new List<object?> { "Bar", null }, typeof(Thickness), "thickness", CultureInfo.InvariantCulture).Should().Be(new Thickness(0));
        converter.Convert(new List<object?> { "Text Color", brush }, typeof(IBrush), "textBrush", CultureInfo.InvariantCulture).Should().BeSameAs(brush);
        converter.Convert(new List<object?> { "Bar", brush }, typeof(IBrush), "textBrush", CultureInfo.InvariantCulture).Should().Be(AvaloniaProperty.UnsetValue);
    }

    [Fact]
    public void NoneTrueConverterIsTrueOnlyWhenNoFlagIsSet()
    {
        var converter = new NoneTrueConverter();
        converter.Convert(new List<object?> { false, false }, typeof(bool), null, CultureInfo.InvariantCulture).Should().Be(true);
        converter.Convert(new List<object?> { false, true }, typeof(bool), null, CultureInfo.InvariantCulture).Should().Be(false);
    }
}
