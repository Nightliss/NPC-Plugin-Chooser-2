using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Reactive;
using System.Reactive.Disposables.Fluent;
using System.Reactive.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NPC2.Core.Services;
using NPC2.Gui.Services;
using NPC2.Gui.ViewModels;
using ReactiveUI;
using ReactiveUI.Avalonia;

namespace NPC2.Gui.Views;

public partial class ModsView : ReactiveUserControl<ModsViewModel>
{
    private const double MinZoomPercentage = 1.0;
    private const double MaxZoomPercentage = 1000.0;
    private const double ZoomStepPercentage = 2.5;
    private const double DefaultLeftPanelFraction = 0.25;

    private ColumnDefinition LeftColumn => MainContentGrid.ColumnDefinitions[0];

    private ColumnDefinition RightColumn => MainContentGrid.ColumnDefinitions[2];

    private bool _userHasAdjustedSplitter;

    public ModsView()
    {
        InitializeComponent();

        MugshotScrollViewer.AddHandler(PointerWheelChangedEvent, OnMugshotWheel, RoutingStrategies.Tunnel);
        ZoomBox.AddHandler(PointerWheelChangedEvent, OnZoomBoxWheel, RoutingStrategies.Tunnel);
        MugshotsItemsControl.AddHandler(PointerPressedEvent, MugshotItem_PointerPressed, RoutingStrategies.Tunnel);
        MugshotsItemsControl.AddHandler(PointerReleasedEvent, MugshotItem_PointerReleased, RoutingStrategies.Tunnel);
        ZoomBox.KeyDown += OnZoomBoxKeyDown;
        ZoomBox.LostFocus += (_, _) => CommitZoomText();
        ColumnSplitter.DragCompleted += OnSplitterDragCompleted;

        this.WhenActivated(d =>
        {
            ModsViewModel vm = ViewModel!;

            vm.WhenAnyValue(x => x.ModsViewZoomLevel)
                .ObserveOn(RxApp.MainThreadScheduler)
                .Subscribe(zoom => ZoomBox.Text = zoom.ToString("F2", CultureInfo.InvariantCulture))
                .DisposeWith(d);

            MugshotScrollViewer.GetObservable(BoundsProperty)
                .Skip(1)
                .Throttle(TimeSpan.FromMilliseconds(250), RxApp.MainThreadScheduler)
                .ObserveOn(RxApp.MainThreadScheduler)
                .Subscribe(_ =>
                {
                    if (!vm.ModsViewIsZoomLocked)
                    {
                        vm.ModsViewHasUserManuallyZoomed = false;
                    }

                    RefreshMugshotImageSizes();
                })
                .DisposeWith(d);

            vm.RefreshMugshotSizesObservable
                .ObserveOn(RxApp.MainThreadScheduler)
                .Subscribe(_ => RefreshMugshotImageSizes())
                .DisposeWith(d);

            MainContentGrid.GetObservable(BoundsProperty)
                .Where(bounds => bounds.Width > 0)
                .Take(1)
                .Subscribe(_ => ApplyLeftColumnWidth())
                .DisposeWith(d);

            vm.RequestScrollToModObservable
                .Where(mod => mod != null)
                .ObserveOn(RxApp.MainThreadScheduler)
                .SubscribeSerialAsync(async mod =>
                {
                    try
                    {
                        await Task.Delay(50);
                        if (mod == vm.SelectedModForMugshots)
                        {
                            ModSettingsList.ScrollIntoView(mod!);
                        }
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"ModsView: scroll to '{mod!.DisplayName}' failed: {ExceptionLogger.GetExceptionStack(ex)}");
                    }
                })
                .DisposeWith(d);

            if (vm.CurrentModNpcMugshots.Count > 0)
            {
                RefreshMugshotImageSizes();
            }
        });
    }

    private void ApplyLeftColumnWidth()
    {
        if (_userHasAdjustedSplitter)
        {
            return;
        }

        double available = MainContentGrid.Bounds.Width;
        double saved = ViewModel?.LeftPanelWidth ?? 0;
        double target = saved > 0 ? saved : available * DefaultLeftPanelFraction;
        double max = available - RightColumn.MinWidth - ColumnSplitter.Width;
        if (max > LeftColumn.MinWidth && target > max)
        {
            target = max;
        }

        LeftColumn.Width = new GridLength(Math.Max(target, LeftColumn.MinWidth));
    }

    private void OnSplitterDragCompleted(object? sender, VectorEventArgs e)
    {
        _userHasAdjustedSplitter = true;
        if (ViewModel != null)
        {
            ViewModel.LeftPanelWidth = LeftColumn.ActualWidth;
        }

        Dispatcher.UIThread.Post(RefreshMugshotImageSizes, DispatcherPriority.Background);
    }

    private void OnMugshotWheel(object? sender, PointerWheelEventArgs e)
    {
        if (ViewModel == null || ViewModel.CurrentModNpcMugshots.Count == 0 || e.KeyModifiers != KeyModifiers.Control || e.Delta.Y == 0)
        {
            return;
        }

        StepZoom(e.Delta.Y);
        e.Handled = true;
    }

    private void OnZoomBoxWheel(object? sender, PointerWheelEventArgs e)
    {
        if (ViewModel == null || e.Delta.Y == 0)
        {
            return;
        }

        StepZoom(e.Delta.Y);
        ZoomBox.SelectAll();
        e.Handled = true;
    }

    private void StepZoom(double wheelDelta)
    {
        ViewModel!.ModsViewHasUserManuallyZoomed = true;
        ViewModel.ModsViewZoomLevel = Math.Clamp(ViewModel.ModsViewZoomLevel + Math.Sign(wheelDelta) * ZoomStepPercentage, MinZoomPercentage, MaxZoomPercentage);
    }

    private void OnZoomBoxKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitZoomText();
            e.Handled = true;
        }
    }

    private void CommitZoomText()
    {
        if (ViewModel == null)
        {
            return;
        }

        if (ZoomBox.Text == ViewModel.ModsViewZoomLevel.ToString("F2", CultureInfo.InvariantCulture))
        {
            return;
        }

        if (!double.TryParse(ZoomBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed))
        {
            ZoomBox.Text = ViewModel.ModsViewZoomLevel.ToString("F2", CultureInfo.InvariantCulture);
            return;
        }

        double clamped = Math.Clamp(parsed, MinZoomPercentage, MaxZoomPercentage);
        if (Math.Abs(ViewModel.ModsViewZoomLevel - clamped) > 0.001)
        {
            ViewModel.ModsViewHasUserManuallyZoomed = true;
            ViewModel.ModsViewZoomLevel = clamped;
        }
    }

    private void MugshotItem_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!IsModifiedRightClick(sender, e, out ModsMenuMugshotViewModel? tile))
        {
            return;
        }

        ReactiveCommand<Unit, Unit> command = e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift) ? tile!.Show3DPreviewCommand : tile!.ToggleFullScreenCommand;
        if (command.CanExecute.FirstAsync().Wait())
        {
            command.Execute().Subscribe();
        }

        e.Handled = true;
    }

    private void MugshotItem_PointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton == MouseButton.Right && IsZoomGesture(e.KeyModifiers))
        {
            e.Handled = true;
        }
    }

    private static bool IsModifiedRightClick(object? sender, PointerPressedEventArgs e, out ModsMenuMugshotViewModel? tile)
    {
        tile = (e.Source as StyledElement)?.DataContext as ModsMenuMugshotViewModel;
        return tile != null
               && e.GetCurrentPoint(sender as Visual).Properties.IsRightButtonPressed
               && IsZoomGesture(e.KeyModifiers);
    }

    private static bool IsZoomGesture(KeyModifiers modifiers) =>
        modifiers == KeyModifiers.Control || modifiers == (KeyModifiers.Control | KeyModifiers.Shift);

    private void RefreshMugshotImageSizes()
    {
        Dispatcher.UIThread.Post(ApplyMugshotSizes, DispatcherPriority.Background);
    }

    private void ApplyMugshotSizes()
    {
        ModsViewModel? vm = ViewModel;
        if (vm == null || !MugshotScrollViewer.IsLoaded)
        {
            return;
        }

        ObservableCollection<ModsMenuMugshotViewModel> tiles = vm.CurrentModNpcMugshots;
        if (vm.ModsViewIsZoomLocked || vm.ModsViewHasUserManuallyZoomed)
        {
            ScaleDirectly(vm, tiles);
            return;
        }

        double width = MugshotScrollViewer.Bounds.Width;
        double height = MugshotScrollViewer.Bounds.Height;
        ScrollBar? bar = MugshotScrollViewer.GetVisualDescendants().OfType<ScrollBar>()
            .FirstOrDefault(b => b.Orientation == Orientation.Vertical && b.IsVisible);
        if (bar != null)
        {
            width -= bar.Bounds.Width;
            height = MugshotScrollViewer.Viewport.Height;
        }

        vm.FitMugshotsToContainer(Math.Max(0, width), height);
    }

    private static void ScaleDirectly(ModsViewModel vm, IReadOnlyCollection<ModsMenuMugshotViewModel> tiles)
    {
        var sizable = tiles.Where(t => t.IsVisible && t.OriginalDipDiagonal > 0).ToList();
        double averageDiagonal = sizable.Count == 0 ? 0 : sizable.Average(t => t.OriginalDipDiagonal);
        double zoom = vm.ModsViewZoomLevel / 100.0;
        foreach (ModsMenuMugshotViewModel tile in tiles)
        {
            if (tile.IsVisible && tile.OriginalDipDiagonal > 0)
            {
                double scale = averageDiagonal / tile.OriginalDipDiagonal * zoom;
                tile.ImageWidth = tile.OriginalDipWidth * scale;
                tile.ImageHeight = tile.OriginalDipHeight * scale;
            }
            else
            {
                tile.ImageWidth = 0;
                tile.ImageHeight = 0;
            }
        }
    }
}
