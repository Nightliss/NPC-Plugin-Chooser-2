using System.Reactive.Disposables.Fluent;
using System.Reactive.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using NPC2.Gui.ViewModels;
using ReactiveUI;
using ReactiveUI.Avalonia;

namespace NPC2.Gui.Views;

public partial class MultiImageDisplayView : ReactiveWindow<MultiImageDisplayViewModel>
{
    private const int ItemMargin = 5;

    public MultiImageDisplayView()
    {
        InitializeComponent();

        Zoom.Attach(ImageDisplayScrollViewer);
        ImageDisplayScrollViewer.SizeChanged += (_, _) =>
        {
            if (ViewModel is { IsZoomLocked: false })
            {
                ViewModel.HasUserManuallyZoomed = false;
            }

            RefreshImageSizes();
        };

        this.WhenActivated(d =>
        {
            if (ViewModel is not { } vm)
            {
                return;
            }

            vm.RefreshImageSizesObservable
                .ObserveOn(RxApp.MainThreadScheduler)
                .Subscribe(_ => RefreshImageSizes())
                .DisposeWith(d);
            Dispatcher.UIThread.Post(RefreshImageSizes, DispatcherPriority.Loaded);
        });
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape && !Zoom.IsEditingText)
        {
            ViewModel?.Close();
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        ViewModel?.Dispose();
        base.OnClosed(e);
    }

    private void OnBackgroundPressed(object? sender, PointerPressedEventArgs e)
    {
        if (ReferenceEquals(e.Source, sender))
        {
            ViewModel?.Close();
        }
    }

    private void OnTileContextMenuOpening(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (sender is not ContextMenu { DataContext: CompareMugshotViewModel { IsLiveTile: true } })
        {
            e.Cancel = true;
        }
    }

    private void OnClose(object? sender, RoutedEventArgs e) => ViewModel?.Close();

    private void RefreshImageSizes()
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        double availableWidth = ImageDisplayScrollViewer.Viewport.Width;
        double availableHeight = ImageDisplayScrollViewer.Viewport.Height;
        if (vm.ImagesToDisplay.Count == 0 || availableWidth <= 0 || availableHeight <= 0)
        {
            ZoomSizing.Zero(vm.ImagesToDisplay);
            return;
        }

        if (vm.IsZoomLocked || vm.HasUserManuallyZoomed
            || !vm.ImagesToDisplay.Any(img => ZoomSizing.VisibleWithDiagonalAndPath(img)))
        {
            ZoomSizing.ScaleDirectly(vm.ImagesToDisplay, vm.ZoomLevel, ZoomSizing.VisibleWithDiagonalAndPath);
            return;
        }

        ZoomSizing.Fit(vm, packer => packer.FitOriginalImagesToContainer(vm.ImagesToDisplay, availableHeight, availableWidth, ItemMargin));
    }
}
