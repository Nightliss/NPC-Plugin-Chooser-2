using System.Collections.ObjectModel;
using System.Globalization;
using System.Reactive;
using System.Reactive.Disposables;
using System.Reactive.Disposables.Fluent;
using System.Reactive.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Mutagen.Bethesda.Plugins;
using NPC2.Core.Models;
using NPC2.Core.Services;
using NPC2.Gui.ViewModels;
using ReactiveUI;
using ReactiveUI.Avalonia;
using Splat;

namespace NPC2.Gui.Views;

public partial class NpcsView : ReactiveUserControl<NpcSelectionBarViewModel>
{
    private const double MinZoomPercentage = 1.0;
    private const double MaxZoomPercentage = 1000.0;
    private const double ZoomStepPercentage = 2.5;
    private const int MugshotMargin = 2;

    public static readonly ShareStatusFilterType[] ShareStatusFilters = Enum.GetValues<ShareStatusFilterType>();
    public static readonly UniquenessFilterType[] UniquenessFilters = Enum.GetValues<UniquenessFilterType>();
    public static readonly GenderFilterType[] GenderFilters = Enum.GetValues<GenderFilterType>();
    public static readonly TemplateFilterType[] TemplateFilters = Enum.GetValues<TemplateFilterType>();


    public NpcsView()
    {
        InitializeComponent();

        ImageDisplayScrollViewer.AddHandler(PointerWheelChangedEvent, OnImageAreaWheel, RoutingStrategies.Tunnel);
        AppearanceModsItemsControl.AddHandler(PointerReleasedEvent, OnTilePointerReleased, RoutingStrategies.Tunnel);
        ZoomPercentageTextBox.AddHandler(PointerWheelChangedEvent, OnZoomTextBoxWheel, RoutingStrategies.Tunnel);
        ZoomPercentageTextBox.KeyDown += OnZoomTextBoxKeyDown;
        ZoomPercentageTextBox.LostFocus += (_, _) => CommitZoomText();

        this.WhenActivated(d =>
        {
            NpcSelectionBarViewModel vm = ViewModel!;

            vm.WhenAnyValue(x => x.NpcsViewZoomLevel)
                .ObserveOn(RxApp.MainThreadScheduler)
                .Select(FormatZoom)
                .Subscribe(text => ZoomPercentageTextBox.Text = text)
                .DisposeWith(d);

            vm.RefreshImageSizesObservable
                .ObserveOn(RxApp.MainThreadScheduler)
                .Subscribe(_ => RefreshImageSizes())
                .DisposeWith(d);

            ImageDisplayScrollViewer.GetObservable(BoundsProperty)
                .Skip(1)
                .Subscribe(_ =>
                {
                    if (!vm.NpcsViewIsZoomLocked)
                    {
                        vm.NpcsViewHasUserManuallyZoomed = false;
                    }

                    RefreshImageSizes();
                })
                .DisposeWith(d);

            vm.RequestScrollToNpcObservable
                .Where(npc => npc != null)
                .Delay(TimeSpan.FromMilliseconds(5), RxApp.MainThreadScheduler)
                .Subscribe(npc =>
                {
                    if (npc == vm.SelectedNpc)
                    {
                        NpcListBox.ScrollIntoView(npc!);
                    }
                })
                .DisposeWith(d);

            AnimateOnSuccess(vm.AddCurrentNpcToGroupCommand, AddCurrentNpcButton, "Add", d);
            AnimateOnSuccess(vm.RemoveCurrentNpcFromGroupCommand, RemoveCurrentNpcButton, "Remove", d);
            AnimateOnSuccess(vm.AddAllVisibleNpcsToGroupCommand, AddVisibleNpcsButton, "Add", d);
            AnimateOnSuccess(vm.RemoveAllVisibleNpcsFromGroupCommand, RemoveVisibleNpcsButton, "Remove", d);

            if (vm.CurrentNpcAppearanceMods?.Count > 0)
            {
                RefreshImageSizes();
            }

            if (TopLevel.GetTopLevel(this) is { } top)
            {
                SearchFilterHotkey.Attach(top, () => ViewModel).DisposeWith(d);
                top.AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);
                Disposable.Create(() => top.RemoveHandler(KeyDownEvent, OnWindowKeyDown)).DisposeWith(d);
            }

            Dispatcher.UIThread.Post(() =>
            {
                RestoreSplitterPosition();
                if (vm.SelectedNpc is { } selected)
                {
                    NpcListBox.ScrollIntoView(selected);
                }
            }, DispatcherPriority.Loaded);
        });
    }

    private ColumnDefinition NpcListColumn => MainContentGrid.ColumnDefinitions[0];

    private ColumnDefinition NpcDisplayColumn => MainContentGrid.ColumnDefinitions[2];

    private static string FormatZoom(double zoom) => zoom.ToString("F2", CultureInfo.InvariantCulture);

    private void OnZoomTextBoxKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitZoomText();
            e.Handled = true;
        }
    }

    private void CommitZoomText()
    {
        if (ViewModel is not { } vm || ZoomPercentageTextBox.Text == FormatZoom(vm.NpcsViewZoomLevel))
        {
            return;
        }

        if (!double.TryParse(ZoomPercentageTextBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed))
        {
            ZoomPercentageTextBox.Text = FormatZoom(vm.NpcsViewZoomLevel);
            return;
        }

        double clamped = Math.Clamp(parsed, MinZoomPercentage, MaxZoomPercentage);
        if (Math.Abs(vm.NpcsViewZoomLevel - clamped) > 0.001)
        {
            vm.NpcsViewHasUserManuallyZoomed = true;
            vm.NpcsViewZoomLevel = clamped;
        }
    }

    private void StepZoom(int direction)
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        vm.NpcsViewHasUserManuallyZoomed = true;
        vm.NpcsViewZoomLevel = Math.Clamp(vm.NpcsViewZoomLevel + direction * ZoomStepPercentage, MinZoomPercentage, MaxZoomPercentage);
    }

    private void OnImageAreaWheel(object? sender, PointerWheelEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.Control)
        {
            return;
        }

        StepZoom(e.Delta.Y > 0 ? 1 : -1);
        e.Handled = true;
    }

    private void OnZoomTextBoxWheel(object? sender, PointerWheelEventArgs e)
    {
        StepZoom(e.Delta.Y > 0 ? 1 : -1);
        ZoomPercentageTextBox.SelectAll();
        e.Handled = true;
    }

    private void RestoreSplitterPosition()
    {
        double saved = ViewModel?.LeftPanelWidth ?? 0;
        if (saved <= 0)
        {
            return;
        }

        double available = MainContentGrid.Bounds.Width;
        if (available > 0)
        {
            double max = available - NpcDisplayColumn.MinWidth - ColumnSplitter.Bounds.Width;
            if (max > NpcListColumn.MinWidth)
            {
                saved = Math.Min(saved, max);
            }
        }

        NpcListColumn.Width = new GridLength(Math.Max(saved, NpcListColumn.MinWidth), GridUnitType.Pixel);
    }

    private void OnSplitterDragCompleted(object? sender, VectorEventArgs e)
    {
        if (ViewModel is { } vm)
        {
            vm.LeftPanelWidth = NpcListColumn.ActualWidth;
        }
    }

    private static void AnimateOnSuccess(ReactiveCommand<Unit, bool> command, Button button, string originalContent, CompositeDisposable d) =>
        command.Where(ok => ok)
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(async _ =>
            {
                button.Classes.Add("done");
                button.Content = "Done";
                await Task.Delay(TimeSpan.FromSeconds(2));
                button.Classes.Remove("done");
                button.Content = originalContent;
            })
            .DisposeWith(d);

    private void OnHideUnhideClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { ContextMenu: { } menu } button)
        {
            menu.Open(button);
        }
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        OnAltNavigationKeyDown(e);
        OnSelectAllKeyDown(e);
    }

    private void OnAltNavigationKeyDown(KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.Alt || ViewModel is not { } vm)
        {
            return;
        }

        System.Windows.Input.ICommand? command = e.Key switch
        {
            Key.Up => vm.NavigatePreviousNpcCommand,
            Key.Down => vm.NavigateNextNpcCommand,
            Key.Left => vm.NavigateBackNpcCommand,
            Key.Right => vm.NavigateForwardNpcCommand,
            _ => null,
        };

        if (command?.CanExecute(null) == true)
        {
            command.Execute(null);
            e.Handled = true;
        }
    }

    private void OnSelectAllKeyDown(KeyEventArgs e)
    {
        if (e.Key != Key.A || e.KeyModifiers != KeyModifiers.Control || e.Source is TextBox || ViewModel is not { } vm)
        {
            return;
        }

        vm.ToggleCheckAllVisibleMugshots();
        e.Handled = true;
    }

    private void RefreshImageSizes()
    {
        if (ViewModel?.CurrentNpcAppearanceMods is not { Count: > 0 })
        {
            return;
        }

        Dispatcher.UIThread.Post(ApplyImageSizes, DispatcherPriority.Loaded);
    }

    private void ApplyImageSizes()
    {
        if (ViewModel is not { CurrentNpcAppearanceMods: { } tiles } vm || !ImageDisplayScrollViewer.IsLoaded)
        {
            return;
        }

        var visible = tiles.Where(t => t.IsVisible && t.OriginalDipDiagonal > 0).ToList();
        if (visible.Count == 0)
        {
            foreach (NpcsMenuMugshotViewModel tile in tiles)
            {
                tile.ImageWidth = 0;
                tile.ImageHeight = 0;
            }

            return;
        }

        if (vm.NpcsViewIsZoomLocked || vm.NpcsViewHasUserManuallyZoomed)
        {
            double average = visible.Average(t => t.OriginalDipDiagonal);
            if (average <= 0)
            {
                average = 100.0;
            }

            double userZoom = vm.NpcsViewZoomLevel / 100.0;
            foreach (NpcsMenuMugshotViewModel tile in tiles)
            {
                if (tile.IsVisible && tile.OriginalDipDiagonal > 0)
                {
                    double scale = average / tile.OriginalDipDiagonal * userZoom;
                    tile.ImageWidth = tile.OriginalDipWidth * scale;
                    tile.ImageHeight = tile.OriginalDipHeight * scale;
                }
                else
                {
                    tile.ImageWidth = 0;
                    tile.ImageHeight = 0;
                }
            }

            return;
        }

        Size viewport = ImageDisplayScrollViewer.Viewport;
        if (viewport.Height <= 0 || viewport.Width <= 0 || Locator.Current.GetService<ImagePacker>() is not { } packer)
        {
            return;
        }

        double scaleFactor = packer.FitOriginalImagesToContainer(
            new ObservableCollection<IHasMugshotImage>(tiles.Cast<IHasMugshotImage>()),
            viewport.Height,
            viewport.Width,
            MugshotMargin,
            vm.NormalizeImageDimensions,
            vm.MaxMugshotsToFit);
        if (double.IsFinite(scaleFactor) && scaleFactor > 0)
        {
            vm.NpcsViewZoomLevel = Math.Clamp(scaleFactor * 100.0, MinZoomPercentage, MaxZoomPercentage);
        }
    }

    private static NpcsMenuMugshotViewModel? TileOf(object? source) =>
        (source as StyledElement)?.DataContext as NpcsMenuMugshotViewModel;

    private static bool IsInsideCheckBox(object? source) =>
        source is Visual visual && visual.GetSelfAndVisualAncestors().OfType<CheckBox>().Any();

    // Tunnelled so a handled Ctrl+RClick or Ctrl/Shift+LClick never reaches the tile's context menu or select action.
    private void OnTilePointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (TileOf(e.Source) is not { } tile || IsInsideCheckBox(e.Source))
        {
            return;
        }

        switch (e.InitialPressMouseButton)
        {
            case MouseButton.Right when e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift):
                tile.Show3DPreviewCommand.TryExecute();
                e.Handled = true;
                break;
            case MouseButton.Right when e.KeyModifiers == KeyModifiers.Control:
                tile.ToggleFullScreenCommand.TryExecute();
                e.Handled = true;
                break;
            case MouseButton.Left when e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Shift:
                tile.IsCheckedForCompare = !tile.IsCheckedForCompare;
                e.Handled = true;
                break;
            case MouseButton.Left:
                tile.SelectCommand.TryExecute();
                break;
        }
    }

    private void OnMugshotContextMenuOpening(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (sender is not ContextMenu { DataContext: NpcsMenuMugshotViewModel tile } menu)
        {
            return;
        }

        tile.RefreshVisibleMugshotSource();
        MenuItem folders = menu.Items.OfType<MenuItem>().Single(m => m.Tag is "modFolders");
        ObservableCollection<string> paths = tile.AssociatedModSetting?.CorrespondingFolderPaths ?? [];
        folders.IsVisible = tile.CanOpenModFolder;
        folders.ItemsSource = paths.Count > 1 ? paths : null;
    }

    private void OnNpcContextMenuOpening(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (sender is not ContextMenu { DataContext: NpcsMenuSelectionViewModel npc } menu || ViewModel is not { } vm)
        {
            return;
        }

        MenuItem refs = menu.Items.OfType<MenuItem>().Single(m => m.Tag is "templateRefs");
        refs.IsVisible = npc.HasTemplateReferences;
        refs.ItemsSource = npc.TemplateReferenceEntries.Count > 1 ? npc.TemplateReferenceEntries : null;

        OutfitOverride current = vm.GetNpcOutfitOverride(npc.NpcFormKey);
        foreach (MenuItem item in menu.Items.OfType<MenuItem>().SelectMany(m => m.Items.OfType<MenuItem>()).Where(m => m.Tag is OutfitOverride))
        {
            item.IsChecked = (OutfitOverride)item.Tag! == current;
        }
    }

    private void OnOutfitOverrideClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: OutfitOverride choice, DataContext: NpcsMenuSelectionViewModel npc } && ViewModel is { } vm)
        {
            vm.SetNpcOutfitOverrideCommand.Execute(new object[] { choice, npc }).Subscribe();
        }
    }

    private void OnRenderSubmenuOpened(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: NpcsMenuSelectionViewModel npc })
        {
            npc.RefreshRenderMenuFromGlobal();
        }
    }

    private void OnTemplateReferenceClick(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is not { } vm || e.Source is not MenuItem item)
        {
            return;
        }

        TemplateReferenceEntry? entry = item.DataContext switch
        {
            TemplateReferenceEntry picked => picked,
            NpcsMenuSelectionViewModel { TemplateReferenceEntries: [var only] } => only,
            _ => null,
        };
        if (entry != null)
        {
            vm.JumpToTemplateReferenceCommand.Execute(entry.NpcFormKey).Subscribe();
        }
    }

    private void OnSourcePluginClick(object? sender, RoutedEventArgs e)
    {
        if (e.Source is MenuItem { DataContext: ModKey modKey } item && TileOfMenu(item) is { } tile)
        {
            tile.SetNpcSourcePluginCommand.Execute(modKey).Subscribe();
        }
    }

    private void OnOpenFolderClick(object? sender, RoutedEventArgs e)
    {
        if (e.Source is not MenuItem item || TileOfMenu(item) is not { } tile)
        {
            return;
        }

        string? path = item.DataContext switch
        {
            string picked => picked,
            NpcsMenuMugshotViewModel { AssociatedModSetting.CorrespondingFolderPaths: [var only] } => only,
            _ => null,
        };
        if (path != null)
        {
            tile.OpenFolderCommand.Execute(path).Subscribe();
        }
    }

    private void OnVisitModPageClick(object? sender, RoutedEventArgs e)
    {
        if (e.Source is MenuItem { DataContext: NpcsMenuMugshotViewModel.ModPageInfo page } item && TileOfMenu(item) is { } tile)
        {
            tile.VisitModPageCommand.Execute(page.Url).Subscribe();
        }
    }

    private static NpcsMenuMugshotViewModel? TileOfMenu(MenuItem item) =>
        item.FindLogicalAncestorOfType<ContextMenu>()?.DataContext as NpcsMenuMugshotViewModel;
}
