using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NPC2.Gui.ViewModels;

namespace NPC2.Gui.Views;

public partial class ZoomControls : UserControl
{
    private ScrollViewer? _scrollViewer;
    private Func<bool>? _canWheelZoom;
    private IZoomHost? _host;

    public ZoomControls()
    {
        InitializeComponent();
        ZoomBox.AddHandler(PointerWheelChangedEvent, OnTextWheel, RoutingStrategies.Tunnel);
        ZoomBox.LostFocus += (_, _) => CommitText();
        ZoomBox.KeyDown += OnTextKeyDown;
    }

    public bool IsEditingText => ZoomBox.IsFocused;

    public void Attach(ScrollViewer scrollViewer, Func<bool>? canWheelZoom = null)
    {
        _scrollViewer = scrollViewer;
        _canWheelZoom = canWheelZoom;
        if (this.GetVisualRoot() != null)
        {
            scrollViewer.AddHandler(PointerWheelChangedEvent, OnScrollViewerWheel, RoutingStrategies.Tunnel);
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _scrollViewer?.AddHandler(PointerWheelChangedEvent, OnScrollViewerWheel, RoutingStrategies.Tunnel);
        BindHost();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _scrollViewer?.RemoveHandler(PointerWheelChangedEvent, OnScrollViewerWheel);
        UnbindHost();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (this.GetVisualRoot() != null)
        {
            BindHost();
        }
    }

    private static string Format(double zoom) => zoom.ToString("F2", CultureInfo.InvariantCulture);

    private void BindHost()
    {
        UnbindHost();
        _host = DataContext as IZoomHost;
        if (_host != null)
        {
            _host.PropertyChanged += OnHostChanged;
            SyncText();
        }
    }

    private void UnbindHost()
    {
        if (_host != null)
        {
            _host.PropertyChanged -= OnHostChanged;
            _host = null;
        }
    }

    private void OnHostChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IZoomHost.ZoomLevel))
        {
            Dispatcher.UIThread.Post(SyncText);
        }
    }

    private void SyncText()
    {
        if (_host != null)
        {
            ZoomBox.Text = Format(_host.ZoomLevel);
        }
    }

    private void CommitText()
    {
        if (_host == null || ZoomBox.Text == Format(_host.ZoomLevel))
        {
            return;
        }

        string text = (ZoomBox.Text ?? string.Empty).Trim().TrimEnd('%');
        if (double.TryParse(text, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out double parsed))
        {
            double clamped = _host.ZoomLimits.Clamp(parsed);
            if (Math.Abs(_host.ZoomLevel - clamped) > 0.001)
            {
                _host.HasUserManuallyZoomed = true;
                _host.ZoomLevel = clamped;
            }
        }

        SyncText();
    }

    private void OnTextKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitText();
            e.Handled = true;
        }
    }

    private void OnTextWheel(object? sender, PointerWheelEventArgs e)
    {
        if (_host != null && e.Delta.Y != 0)
        {
            _host.StepZoom(e.Delta.Y);
            ZoomBox.SelectAll();
            e.Handled = true;
        }
    }

    private void OnScrollViewerWheel(object? sender, PointerWheelEventArgs e)
    {
        if (_host != null && e.KeyModifiers == KeyModifiers.Control && e.Delta.Y != 0 && _canWheelZoom?.Invoke() != false)
        {
            _host.StepZoom(e.Delta.Y);
            e.Handled = true;
        }
    }
}
