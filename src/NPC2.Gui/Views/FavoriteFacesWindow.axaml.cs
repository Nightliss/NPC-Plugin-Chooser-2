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

public partial class FavoriteFacesWindow : ReactiveWindow<FavoriteFacesViewModel>
{
    private const double MinZoomPercentage = 1.0;
    private const double MaxZoomPercentage = 1000.0;
    private const double ZoomStepPercentage = 2.5;
    private const int ItemMargin = 5;

    public static IReadOnlyList<FavoriteFaceSearchType> SearchTypes { get; } = Enum.GetValues<FavoriteFaceSearchType>();

    public static IReadOnlyList<GenderFilterType> GenderFilters { get; } = Enum.GetValues<GenderFilterType>();

    public static IReadOnlyList<UniquenessFilterType> UniquenessFilters { get; } = Enum.GetValues<UniquenessFilterType>();

    public FavoriteFacesWindow()
    {
        InitializeComponent();
        MugshotScrollViewer.AddHandler(PointerWheelChangedEvent, OnScrollViewerWheel, RoutingStrategies.Tunnel);
        ZoomPercentageTextBox.AddHandler(PointerWheelChangedEvent, OnZoomTextWheel, RoutingStrategies.Tunnel);
        FavoritesItemsControl.AddHandler(PointerReleasedEvent, OnMugshotReleased, RoutingStrategies.Bubble);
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
            if (ViewModel is not { } vm)
            {
                return;
            }

            vm.RefreshImageSizesObservable
                .ObserveOn(RxApp.MainThreadScheduler)
                .Subscribe(_ => RefreshMugshotImageSizes())
                .DisposeWith(d);
            SearchFilterHotkey.Attach(this, () => ViewModel).DisposeWith(d);
        });
    }

    protected override void OnClosed(EventArgs e)
    {
        ViewModel?.Dispose();
        base.OnClosed(e);
    }

    private void OnMugshotReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (ViewModel is not { } vm || e.InitialPressMouseButton != MouseButton.Left ||
            (e.Source as StyledElement)?.DataContext is not SummaryMugshotViewModel selected)
        {
            return;
        }

        vm.SelectedMugshot = selected;
        foreach (SummaryMugshotViewModel item in vm.FavoriteMugshots)
        {
            item.IsSelected = item == selected;
        }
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

    private static void StepZoom(FavoriteFacesViewModel vm, double delta)
    {
        vm.HasUserManuallyZoomed = true;
        vm.ZoomLevel = Math.Clamp(vm.ZoomLevel + (delta > 0 ? ZoomStepPercentage : -ZoomStepPercentage), MinZoomPercentage, MaxZoomPercentage);
    }

    private void RefreshMugshotImageSizes()
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        var images = vm.FilteredFavoriteMugshots.OfType<IHasMugshotImage>().ToList();
        Size viewport = MugshotScrollViewer.Viewport;
        if (images.Count == 0 || viewport.Width <= 0)
        {
            return;
        }

        if (vm.IsZoomLocked || vm.HasUserManuallyZoomed)
        {
            var sized = images.Where(i => i.OriginalDipDiagonal > 0).ToList();
            if (sized.Count == 0)
            {
                return;
            }

            double averageDiagonal = sized.Average(i => i.OriginalDipDiagonal);
            double userZoom = vm.ZoomLevel / 100.0;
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
        vm.ZoomLevel = packer.FitOriginalImagesToContainer(items, viewport.Height, viewport.Width, ItemMargin, true, vm.MaxMugshotsToFit) * 100.0;
    }
}
