using System.Reactive.Disposables.Fluent;
using System.Reactive.Linq;
using Avalonia;
using Avalonia.Input;
using Avalonia.Interactivity;
using NPC2.Core.Services;
using NPC2.Gui.ViewModels;
using ReactiveUI;
using ReactiveUI.Avalonia;
using Splat;

namespace NPC2.Gui.Views;

public partial class SummaryView : ReactiveUserControl<SummaryViewModel>
{
    private const double MinZoomPercentage = 1.0;
    private const double MaxZoomPercentage = 1000.0;
    private const double ZoomStepPercentage = 2.5;
    private const int ItemMargin = 5;

    public SummaryView()
    {
        InitializeComponent();
        MugshotScrollViewer.AddHandler(PointerWheelChangedEvent, OnScrollViewerWheel, RoutingStrategies.Tunnel);
        ZoomPercentageTextBox.AddHandler(PointerWheelChangedEvent, OnZoomTextWheel, RoutingStrategies.Tunnel);
        MugshotScrollViewer.SizeChanged += (_, _) =>
        {
            if (ViewModel is { SummaryViewIsZoomLocked: false })
            {
                ViewModel.SummaryViewHasUserManuallyZoomed = false;
            }

            RefreshMugshotImageSizes();
        };

        this.WhenActivated(d =>
        {
            ViewModel?.RefreshImageSizesObservable
                .ObserveOn(RxApp.MainThreadScheduler)
                .Subscribe(_ => RefreshMugshotImageSizes())
                .DisposeWith(d);
        });
    }

    private void OnScrollViewerWheel(object? sender, PointerWheelEventArgs e)
    {
        if (ViewModel is { } vm && e.KeyModifiers == KeyModifiers.Control)
        {
            StepZoom(vm, e.Delta.Y);
            e.Handled = true;
        }
    }

    private void OnZoomTextWheel(object? sender, PointerWheelEventArgs e)
    {
        if (ViewModel is { } vm)
        {
            StepZoom(vm, e.Delta.Y);
            e.Handled = true;
        }
    }

    private static void StepZoom(SummaryViewModel vm, double delta)
    {
        vm.SummaryViewHasUserManuallyZoomed = true;
        vm.SummaryViewZoomLevel = Math.Clamp(vm.SummaryViewZoomLevel + (delta > 0 ? ZoomStepPercentage : -ZoomStepPercentage),
            MinZoomPercentage, MaxZoomPercentage);
    }

    private void RefreshMugshotImageSizes()
    {
        if (ViewModel is not { ViewMode: SummaryViewModel.SummaryViewMode.Gallery } vm)
        {
            return;
        }

        var images = vm.GalleryItems.OfType<IHasMugshotImage>().ToList();
        Size viewport = MugshotScrollViewer.Viewport;
        if (images.Count == 0 || viewport.Width <= 0)
        {
            return;
        }

        if (vm.SummaryViewIsZoomLocked || vm.SummaryViewHasUserManuallyZoomed)
        {
            var sized = images.Where(i => i.OriginalDipDiagonal > 0).ToList();
            if (sized.Count == 0)
            {
                return;
            }

            double averageDiagonal = sized.Average(i => i.OriginalDipDiagonal);
            double userZoom = vm.SummaryViewZoomLevel / 100.0;
            foreach (IHasMugshotImage img in sized)
            {
                double scale = averageDiagonal / img.OriginalDipDiagonal * userZoom;
                img.ImageWidth = img.OriginalDipWidth * scale;
                img.ImageHeight = img.OriginalDipHeight * scale;
            }

            return;
        }

        ImagePacker packer = Locator.Current.GetService<ImagePacker>()
            ?? throw new InvalidOperationException("ImagePacker is not registered.");
        var items = new System.Collections.ObjectModel.ObservableCollection<IHasMugshotImage>(images);
        vm.SummaryViewZoomLevel = packer.FitOriginalImagesToContainer(items, viewport.Height, viewport.Width, ItemMargin, true, vm.MaxMugshotsToFit) * 100.0;
    }
}
