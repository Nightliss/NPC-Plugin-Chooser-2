using System.Globalization;
using System.Reactive.Disposables.Fluent;
using System.Reactive.Linq;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using NPC2.Core.Services;
using NPC2.Gui.ViewModels;
using ReactiveUI;
using ReactiveUI.Avalonia;
using Splat;

namespace NPC2.Gui.Views;

public partial class MultiImageDisplayView : ReactiveWindow<MultiImageDisplayViewModel>
{
    private const double MinZoomPercentage = 10.0;
    private const double MaxZoomPercentage = 500.0;
    private const double ZoomStepPercentage = 5.0;
    private const int ItemMargin = 5;

    public MultiImageDisplayView()
    {
        InitializeComponent();

        ImageDisplayScrollViewer.AddHandler(PointerWheelChangedEvent, OnScrollViewerWheel, RoutingStrategies.Tunnel);
        ZoomPercentageTextBox.AddHandler(PointerWheelChangedEvent, OnZoomTextWheel, RoutingStrategies.Tunnel);
        ZoomPercentageTextBox.LostFocus += (_, _) => CommitZoomText();
        ZoomPercentageTextBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                CommitZoomText();
            }
        };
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

            vm.WhenAnyValue(x => x.ZoomLevel)
                .Subscribe(z => ZoomPercentageTextBox.Text = z.ToString("F0", CultureInfo.InvariantCulture))
                .DisposeWith(d);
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
        if (e.Key == Key.Escape && !ZoomPercentageTextBox.IsFocused)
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

    private void OnClose(object? sender, RoutedEventArgs e) => ViewModel?.Close();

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

    private static void StepZoom(MultiImageDisplayViewModel vm, double delta)
    {
        vm.HasUserManuallyZoomed = true;
        vm.ZoomLevel = Math.Clamp(vm.ZoomLevel + (delta > 0 ? ZoomStepPercentage : -ZoomStepPercentage), MinZoomPercentage, MaxZoomPercentage);
    }

    private void CommitZoomText()
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        if (double.TryParse(ZoomPercentageTextBox.Text, NumberStyles.Any, CultureInfo.InvariantCulture, out double parsed))
        {
            vm.HasUserManuallyZoomed = true;
            vm.ZoomLevel = Math.Clamp(parsed, MinZoomPercentage, MaxZoomPercentage);
        }

        ZoomPercentageTextBox.Text = vm.ZoomLevel.ToString("F0", CultureInfo.InvariantCulture);
    }

    private static void ZeroSizes(MultiImageDisplayViewModel vm)
    {
        foreach (IHasMugshotImage img in vm.ImagesToDisplay)
        {
            img.ImageWidth = 0;
            img.ImageHeight = 0;
        }
    }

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
            ZeroSizes(vm);
            return;
        }

        var visible = vm.ImagesToDisplay
            .Where(img => img.IsVisible && img.OriginalDipDiagonal > 0 && !string.IsNullOrEmpty(img.ImagePath))
            .ToList();
        if (visible.Count == 0)
        {
            ZeroSizes(vm);
            return;
        }

        if (vm.IsZoomLocked || vm.HasUserManuallyZoomed)
        {
            double averageDiagonal = visible.Average(img => img.OriginalDipDiagonal);
            double userZoom = vm.ZoomLevel / 100.0;
            foreach (IHasMugshotImage img in vm.ImagesToDisplay)
            {
                if (visible.Contains(img))
                {
                    double scale = averageDiagonal / img.OriginalDipDiagonal * userZoom;
                    img.ImageWidth = img.OriginalDipWidth * scale;
                    img.ImageHeight = img.OriginalDipHeight * scale;
                }
                else
                {
                    img.ImageWidth = 0;
                    img.ImageHeight = 0;
                }
            }

            return;
        }

        ImagePacker packer = Locator.Current.GetService<ImagePacker>()
            ?? throw new InvalidOperationException("ImagePacker is not registered.");
        vm.ZoomLevel = packer.FitOriginalImagesToContainer(vm.ImagesToDisplay, availableHeight, availableWidth, ItemMargin) * 100.0;
    }
}
