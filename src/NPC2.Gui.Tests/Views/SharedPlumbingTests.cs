using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAssertions;
using NPC2.Core.Services;
using NPC2.Gui.ViewModels;
using NPC2.Gui.Views;
using ReactiveUI;
using SkiaSharp;
using Xunit;

namespace NPC2.Gui.Tests.Views;

public class SharedPlumbingTests
{
    [Fact]
    public void StepZoomMarksManualAndClampsToTheHostLimits()
    {
        var host = new FakeZoomHost { ZoomLevel = 998 };

        host.StepZoom(1);
        host.ZoomLevel.Should().Be(1000);
        host.HasUserManuallyZoomed.Should().BeTrue();

        host.StepZoom(-1);
        host.ZoomLevel.Should().Be(997.5);
    }

    [Fact]
    public void DialogBaseCloseSetsConfirmedOnlyWhenAsked()
    {
        var dialog = new TestDialog();
        int closes = 0;
        dialog.RequestClose += () => closes++;

        dialog.Cancel();
        dialog.Confirmed.Should().BeFalse();
        dialog.Accept();
        dialog.Confirmed.Should().BeTrue();
        closes.Should().Be(2);
    }

    [Fact]
    public void ScaleDirectlyScalesByAverageDiagonalAndZeroesUnsizable()
    {
        var a = new FakeImage { OriginalDipWidth = 100, OriginalDipHeight = 100, OriginalDipDiagonal = 100, IsVisible = true };
        var b = new FakeImage { OriginalDipWidth = 200, OriginalDipHeight = 200, OriginalDipDiagonal = 300, IsVisible = true };
        var hidden = new FakeImage { OriginalDipWidth = 50, OriginalDipHeight = 50, OriginalDipDiagonal = 50, ImageWidth = 9, ImageHeight = 9 };

        ZoomSizing.ScaleDirectly([a, b, hidden], 50);

        a.ImageWidth.Should().BeApproximately(100 * (200.0 / 100) * 0.5, 0.001);
        b.ImageWidth.Should().BeApproximately(200 * (200.0 / 300) * 0.5, 0.001);
        hidden.ImageWidth.Should().Be(0);
        hidden.ImageHeight.Should().Be(0);
    }

    private static (Window Window, ZoomControls Zoom, ScrollViewer Scroll, TextBox Box) ShowZoom(FakeZoomHost host, Func<bool>? canWheelZoom = null)
    {
        var zoom = new ZoomControls();
        var scroll = new ScrollViewer { Content = new Border { Width = 400, Height = 400 } };
        zoom.Attach(scroll, canWheelZoom);
        var panel = new DockPanel { DataContext = host };
        DockPanel.SetDock(zoom, Dock.Bottom);
        panel.Children.Add(zoom);
        panel.Children.Add(scroll);
        var window = new Window { Width = 600, Height = 600, Content = panel };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, zoom, scroll, zoom.GetVisualDescendants().OfType<TextBox>().Single());
    }

    [AvaloniaFact]
    public void ZoomControlsShowTheLevelAndCommitTypedTextOnLostFocus()
    {
        var host = new FakeZoomHost { ZoomLevel = 50 };
        (Window window, _, _, TextBox box) = ShowZoom(host);
        box.Text.Should().Be("50.00");

        box.Text = "5,000%";
        box.RaiseEvent(new RoutedEventArgs(InputElement.LostFocusEvent));
        host.ZoomLevel.Should().Be(1000);
        host.HasUserManuallyZoomed.Should().BeTrue();
        box.Text.Should().Be("1000.00");

        host.HasUserManuallyZoomed = false;
        box.Text = "nonsense";
        box.RaiseEvent(new RoutedEventArgs(InputElement.LostFocusEvent));
        host.ZoomLevel.Should().Be(1000);
        host.HasUserManuallyZoomed.Should().BeFalse();
        box.Text.Should().Be("1000.00");
        window.Close();
    }

    [AvaloniaFact]
    public void CtrlWheelZoomsOnlyWhenThePredicateAllows()
    {
        var host = new FakeZoomHost { ZoomLevel = 100 };
        bool allow = false;
        (Window window, _, ScrollViewer scroll, _) = ShowZoom(host, () => allow);
        Point point = scroll.TranslatePoint(new Point(50, 50), window)!.Value;

        window.MouseWheel(point, new Vector(0, 1), RawInputModifiers.Control);
        host.ZoomLevel.Should().Be(100);

        allow = true;
        window.MouseWheel(point, new Vector(0, 1), RawInputModifiers.Control);
        host.ZoomLevel.Should().Be(102.5);
        window.Close();
    }

    [AvaloniaFact]
    public void ZoomControlsStopFollowingTheHostOnceDetached()
    {
        var host = new FakeZoomHost { ZoomLevel = 50 };
        (Window window, _, _, TextBox box) = ShowZoom(host);
        window.Close();
        Dispatcher.UIThread.RunJobs();

        host.ZoomLevel = 70;
        Dispatcher.UIThread.RunJobs();
        box.Text.Should().Be("50.00");
    }

    [AvaloniaFact]
    public void SpinClassAppliesTheRotationStyleToAnyVisual()
    {
        var image = new Image { Classes = { "spin" } };
        var grid = new Grid { Classes = { "spin" } };
        var plain = new Grid();
        var window = new Window { Content = new StackPanel { Children = { image, grid, plain } } };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        image.RenderTransform.Should().NotBeSameAs(plain.RenderTransform);
        grid.RenderTransform.Should().NotBeSameAs(plain.RenderTransform);
        window.Close();
    }

    [AvaloniaFact]
    public void ToolTipKeepsControlContentAndWrapsStringContent()
    {
        var panel = new StackPanel { Children = { new TextBlock { Text = "inner" } } };
        var controlTip = new ToolTip { Content = panel };
        var stringTip = new ToolTip { Content = "plain text" };
        var window = new Window { Content = new StackPanel { Children = { controlTip, stringTip } } };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        controlTip.GetVisualDescendants().Should().Contain(panel);
        controlTip.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).Should().NotContain(panel.ToString());
        stringTip.GetVisualDescendants().OfType<TextBlock>().Single().TextWrapping.Should().Be(TextWrapping.Wrap);
        window.Close();
    }

    [AvaloniaFact]
    public void OverlayKeepsWhiteTextAndLinkButtonsKeepTheirAlignment()
    {
        var box = new TextBox();
        var check = new CheckBox();
        var link = new Button { Classes = { "link" } };
        var window = new Window { Content = new StackPanel { Children = { new Border { Classes = { "overlay" }, Child = new StackPanel { Children = { box, check } } }, link } } };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        ((ISolidColorBrush)box.Foreground!).Color.Should().Be(Colors.White);
        ((ISolidColorBrush)check.Foreground!).Color.Should().Be(Colors.White);
        link.HorizontalAlignment.Should().Be(HorizontalAlignment.Left);
        link.VerticalAlignment.Should().Be(VerticalAlignment.Center);
        window.Close();
    }

    [Fact]
    public void ScaleDirectlyHonoursACallerPredicateAndCanLeaveOthersUntouched()
    {
        var sized = new FakeImage { OriginalDipWidth = 10, OriginalDipHeight = 10, OriginalDipDiagonal = 10 };
        var other = new FakeImage { OriginalDipDiagonal = 0, ImageWidth = 7, ImageHeight = 7 };

        ZoomSizing.ScaleDirectly([sized, other], 100, ZoomSizing.DiagonalOnly, zeroOthers: false);

        sized.ImageWidth.Should().BeApproximately(10, 0.001);
        other.ImageWidth.Should().Be(7);
        ZoomSizing.VisibleWithDiagonalAndPath(new FakeImage { OriginalDipDiagonal = 1, IsVisible = true }).Should().BeFalse();
    }

    [AvaloniaFact]
    public void FilterBarBindsItsTextTwoWayAndHostsExtras()
    {
        var extra = new CheckBox { Content = "extra" };
        var bar = new FilterBar { Extras = extra };
        var window = new Window { Content = bar };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        TextBox box = bar.GetVisualDescendants().OfType<TextBox>().Single();
        box.Text = "abc";
        bar.Text.Should().Be("abc");
        extra.GetVisualRoot().Should().BeSameAs(window);
        window.Close();
    }

    private sealed class TestDialog : DialogViewModelBase
    {
        public void Accept() => Close(true);

        public void Cancel() => Close(false);
    }

    private sealed class FakeZoomHost : IZoomHost
    {
        public FakeZoomHost() => (ZoomInCommand, ZoomOutCommand, ResetZoomCommand) = this.CreateZoomCommands(() => { });

        public event PropertyChangedEventHandler? PropertyChanged;

        public double ZoomLevel
        {
            get;
            set
            {
                field = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ZoomLevel)));
            }
        }

        public bool IsZoomLocked { get; set; }

        public bool HasUserManuallyZoomed { get; set; }

        public ZoomLimits ZoomLimits { get; } = new(1, 1000, 2.5);

        public ReactiveCommand<System.Reactive.Unit, System.Reactive.Unit> ZoomInCommand { get; }

        public ReactiveCommand<System.Reactive.Unit, System.Reactive.Unit> ZoomOutCommand { get; }

        public ReactiveCommand<System.Reactive.Unit, System.Reactive.Unit> ResetZoomCommand { get; }
    }

    private sealed class FakeImage : IHasMugshotImage
    {
        public double ImageWidth { get; set; }

        public double ImageHeight { get; set; }

        public int OriginalPixelWidth { get; set; }

        public int OriginalPixelHeight { get; set; }

        public double OriginalDipWidth { get; set; }

        public double OriginalDipHeight { get; set; }

        public double OriginalDipDiagonal { get; set; }

        public bool HasMugshot => true;

        public bool IsVisible { get; set; }

        public string ImagePath { get; set; } = string.Empty;

        public SKBitmap? GetSourceBitmap() => null;

        public void ApplyNormalizedMugshot(SKBitmap bitmap) => bitmap.Dispose();
    }
}
