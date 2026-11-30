using System.Reactive.Disposables.Fluent;
using System.Reactive.Linq;
using Avalonia;
using NPC2.Core.Services;
using NPC2.Gui.ViewModels;
using ReactiveUI;
using ReactiveUI.Avalonia;

namespace NPC2.Gui.Views;

public partial class SummaryView : ReactiveUserControl<SummaryViewModel>
{
    private const int ItemMargin = 5;

    public SummaryView()
    {
        InitializeComponent();
        Zoom.Attach(MugshotScrollViewer);
        MugshotScrollViewer.SizeChanged += (_, _) =>
        {
            if (ViewModel is { IsZoomLocked: false })
            {
                ViewModel.HasUserManuallyZoomed = false;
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

        if (vm.IsZoomLocked || vm.HasUserManuallyZoomed)
        {
            ZoomSizing.ScaleDirectly(images, vm.ZoomLevel, ZoomSizing.DiagonalOnly, zeroOthers: false);
            return;
        }

        var items = new System.Collections.ObjectModel.ObservableCollection<IHasMugshotImage>(images);
        ZoomSizing.Fit(vm, packer => packer.FitOriginalImagesToContainer(items, viewport.Height, viewport.Width, ItemMargin, true, vm.MaxMugshotsToFit));
    }
}
