using System.Reactive.Disposables.Fluent;
using System.Reactive.Linq;
using Avalonia;
using Avalonia.Input;
using Avalonia.Interactivity;
using NPC2.Core.Services;
using NPC2.Gui.ViewModels;
using ReactiveUI;
using ReactiveUI.Avalonia;

namespace NPC2.Gui.Views;

public partial class FavoriteFacesWindow : ReactiveWindow<FavoriteFacesViewModel>
{
    private const int ItemMargin = 5;

    public static IReadOnlyList<FavoriteFaceSearchType> SearchTypes { get; } = Enum.GetValues<FavoriteFaceSearchType>();

    public static IReadOnlyList<GenderFilterType> GenderFilters { get; } = Enum.GetValues<GenderFilterType>();

    public static IReadOnlyList<UniquenessFilterType> UniquenessFilters { get; } = Enum.GetValues<UniquenessFilterType>();

    public FavoriteFacesWindow()
    {
        InitializeComponent();
        Zoom.Attach(MugshotScrollViewer);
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
            ZoomSizing.ScaleDirectly(images, vm.ZoomLevel, ZoomSizing.DiagonalOnly, zeroOthers: false);
            return;
        }

        var items = new System.Collections.ObjectModel.ObservableCollection<IHasMugshotImage>(images);
        ZoomSizing.Fit(vm, packer => packer.FitOriginalImagesToContainer(items, viewport.Height, viewport.Width, ItemMargin, true, vm.MaxMugshotsToFit));
    }
}
