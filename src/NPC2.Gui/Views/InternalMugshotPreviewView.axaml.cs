using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NPC2.Core.Models;
using NPC2.Core.Services.CharacterViewerHost;
using NPC2.Core.Services.Mugshots;
using NPC2.Gui.ViewModels;
using SkyRender.Character;
using SkyRender.Character.Offscreen;
using SkyRender.Viewing;
using Splat;

namespace NPC2.Gui.Views;

public partial class InternalMugshotPreviewView : UserControl
{
    private const int AutoRefitMinIntervalMs = 33;

    private InternalMugshotPreviewViewModel? _vm;
    private VM_CharacterViewer? _viewer;
    private Settings? _settings;
    private CameraModeWatcher? _cameraModeWatcher;
    private bool _orbitActive;
    private DateTime _lastAutoRefit;
    private bool _isAutoDragging;

    public InternalMugshotPreviewView()
    {
        InitializeComponent();
        Surface.Pressed += OnPressed;
        Surface.Moved += OnMoved;
        Surface.Released += OnReleased;
        Surface.Wheel += OnWheel;
        ViewportRoot.SizeChanged += (_, _) => UpdateCropOverlay();
    }

    public bool ShowSettingsControls
    {
        get => SettingsToolbar.IsVisible;
        set => SettingsToolbar.IsVisible = value;
    }

    public bool ShowAttireToggles
    {
        get => AttireTogglePanel.IsVisible;
        set => AttireTogglePanel.IsVisible = value;
    }

    public bool IsFullBodyOrbitMode { get; set; }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        BindViewModel(DataContext as InternalMugshotPreviewViewModel);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        BindViewModel(null);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (this.IsAttachedToVisualTree())
        {
            BindViewModel(DataContext as InternalMugshotPreviewViewModel);
        }
    }

    private void BindViewModel(InternalMugshotPreviewViewModel? vm)
    {
        if (ReferenceEquals(_vm, vm))
        {
            return;
        }

        _orbitActive = false;
        if (_vm != null)
        {
            _vm.PreviewLoaded -= OnPreviewLoaded;
        }

        if (_viewer != null)
        {
            _viewer.SceneCommitted -= OnSceneCommitted;
            _viewer.ReframeRequested -= OnReframeRequested;
        }

        _cameraModeWatcher?.Stop();
        _cameraModeWatcher = null;

        _vm = vm;
        _viewer = vm?.Viewer;
        if (_vm == null || _viewer == null)
        {
            return;
        }

        _vm.PreviewLoaded += OnPreviewLoaded;
        _viewer.SceneCommitted += OnSceneCommitted;
        _viewer.ReframeRequested += OnReframeRequested;
        _settings = SettingsAccessor.GetSettings();
        _cameraModeWatcher = new CameraModeWatcher(_settings, ApplyCameraModeImmediately, OnAutoTunablesChanged, UpdateCropOverlay);
        ApplyCameraModeImmediately();
        UpdateCropOverlay();
    }

    private void OnPreviewLoaded() => UpdateCropOverlay();

    private void OnSceneCommitted() => Dispatcher.UIThread.Post(() =>
    {
        ApplyCameraModeImmediately();
        UpdateCropOverlay();
    });

    private void OnReframeRequested()
    {
        if (_settings == null || _viewer == null || IsFullBodyOrbitMode || _settings.InternalMugshot.CameraMode != InternalMugshotCameraMode.Auto)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            ApplyCameraModeImmediately();
            UpdateCropOverlay();
        });
    }

    private void ApplyCameraModeImmediately()
    {
        if (_viewer == null || _settings == null)
        {
            return;
        }

        if (IsFullBodyOrbitMode)
        {
            ApplyFullBodyOrbit();
            _orbitActive = true;
            UpdateCropOverlay();
            return;
        }

        InternalMugshotSettings cfg = _settings.InternalMugshot;
        if (cfg.CameraMode == InternalMugshotCameraMode.Auto)
        {
            _orbitActive = true;
            ApplyAutoFraming();
        }
        else
        {
            cfg.ApplyManualTo(_viewer.Camera);
            _orbitActive = true;
        }
    }

    private void ApplyFullBodyOrbit()
    {
        if (_viewer == null || !_viewer.IsSceneReady)
        {
            return;
        }

        var framing = new CameraFraming.MeshAware(
            new List<FramingShape> { new() { Selector = FramingShapeSelector.AllLoaded.Instance } },
            FrameTopFraction: 0.97f,
            FrameBottomFraction: 0.03f,
            Yaw: 180f,
            Pitch: 0f);

        try
        {
            MeshAwareCameraFitter.ApplyTo(_viewer, framing, ViewportWidth, ViewportHeight, log: BuildFramingLogger());
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("MeshAwareCameraFitter.ApplyTo (full body) failed: " + ex.Message);
        }
    }

    private int ViewportWidth => Math.Max(1, (int)Surface.GlViewport.Bounds.Width);

    private int ViewportHeight => Math.Max(1, (int)Surface.GlViewport.Bounds.Height);

    private void ApplyAutoFraming(bool preserveCameraOrientation = false)
    {
        if (_viewer == null || _settings == null || !_viewer.IsSceneReady)
        {
            return;
        }

        CameraFraming.MeshAware framing = _settings.InternalMugshot.AutoFraming();
        try
        {
            MeshAwareCameraFitter.ApplyTo(_viewer, framing, ViewportWidth, ViewportHeight, preserveCameraOrientation, log: BuildFramingLogger());
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("MeshAwareCameraFitter.ApplyTo failed: " + ex.Message);
        }
    }

    private static Action<string>? BuildFramingLogger() =>
        RenderLogCapture.IsCapturing ? msg => RenderLogCapture.Write("[CharacterViewer] " + msg) : null;

    private void OnAutoTunablesChanged()
    {
        if (_isAutoDragging)
        {
            return;
        }

        if (_settings?.InternalMugshot.CameraMode == InternalMugshotCameraMode.Auto)
        {
            ApplyAutoFraming();
        }
    }

    private void OnPressed(ViewButton button, Point pos)
    {
        if (_viewer == null)
        {
            return;
        }

        bool left = button == ViewButton.Left;
        bool middle = button == ViewButton.Middle;
        if (!left && !middle)
        {
            return;
        }

        if (left && _viewer.ShowLightControls)
        {
            double scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;
            int hit = _viewer.HitTestLightArrow(
                (float)(pos.X * scale), (float)(pos.Y * scale),
                (int)(Surface.GlViewport.Bounds.Width * scale), (int)(Surface.GlViewport.Bounds.Height * scale));
            if (hit > 0)
            {
                _viewer.SelectedLightIndex = hit;
                return;
            }
        }

        bool isAutoMode = !IsFullBodyOrbitMode && _settings?.InternalMugshot.CameraMode == InternalMugshotCameraMode.Auto;
        bool orbitAllowed = IsFullBodyOrbitMode || isAutoMode || _settings?.InternalMugshot.CameraMode == InternalMugshotCameraMode.Manual;
        if (!orbitAllowed)
        {
            return;
        }

        _viewer.Camera.OnMouseDown((float)pos.X, (float)pos.Y, left, middleButton: !isAutoMode && middle);
        if (isAutoMode && left)
        {
            _isAutoDragging = true;
        }
    }

    private void OnMoved(Point pos)
    {
        if (_viewer == null || !_orbitActive)
        {
            return;
        }

        _viewer.Camera.OnMouseMove((float)pos.X, (float)pos.Y, (float)Surface.GlViewport.Bounds.Height);

        if (_isAutoDragging && !IsFullBodyOrbitMode && _settings?.InternalMugshot.CameraMode == InternalMugshotCameraMode.Auto)
        {
            DateTime now = DateTime.UtcNow;
            if ((now - _lastAutoRefit).TotalMilliseconds >= AutoRefitMinIntervalMs)
            {
                _lastAutoRefit = now;
                ApplyAutoFraming(preserveCameraOrientation: true);
                _vm?.RaiseAutoFramingYawPitchDragged(_viewer.Camera.Azimuth, _viewer.Camera.Elevation);
            }
        }
    }

    private void OnReleased(ViewButton button)
    {
        if (_viewer == null || !_orbitActive)
        {
            return;
        }

        _viewer.Camera.OnMouseUp();
        bool wasDragging = _isAutoDragging;
        _isAutoDragging = false;

        if (_settings == null || IsFullBodyOrbitMode)
        {
            return;
        }

        InternalMugshotSettings cfg = _settings.InternalMugshot;
        if (wasDragging && cfg.CameraMode == InternalMugshotCameraMode.Auto)
        {
            ApplyAutoFraming(preserveCameraOrientation: true);
            _vm?.RaiseAutoFramingYawPitchDragged(_viewer.Camera.Azimuth, _viewer.Camera.Elevation);
        }
        else if (cfg.CameraMode == InternalMugshotCameraMode.Manual)
        {
            cfg.CaptureManualFrom(_viewer.Camera);
        }
    }

    private void OnWheel(float notches)
    {
        if (_viewer == null || !_orbitActive)
        {
            return;
        }

        if (!IsFullBodyOrbitMode && _settings?.InternalMugshot.CameraMode == InternalMugshotCameraMode.Auto)
        {
            return;
        }

        _viewer.Camera.OnMouseWheelNotches(notches);
        if (_settings != null && !IsFullBodyOrbitMode)
        {
            _settings.InternalMugshot.ManualDistance = _viewer.Camera.Distance;
        }
    }

    private void OnCandidatePointerEntered(object? sender, PointerEventArgs e)
    {
        if (sender is Control { DataContext: IAntlerHoverTarget target })
        {
            target.RaiseHover(true);
        }
    }

    private void OnCandidatePointerExited(object? sender, PointerEventArgs e)
    {
        if (sender is Control { DataContext: IAntlerHoverTarget target })
        {
            target.RaiseHover(false);
        }
    }

    private void UpdateCropOverlay()
    {
        if (_settings == null || IsFullBodyOrbitMode)
        {
            CropRect.IsVisible = false;
            return;
        }

        double prevW = ViewportRoot.Bounds.Width;
        double prevH = ViewportRoot.Bounds.Height;
        if (prevW <= 0 || prevH <= 0)
        {
            CropRect.IsVisible = false;
            return;
        }

        double outAspect = Math.Max(1, _settings.InternalMugshot.OutputWidth) / (double)Math.Max(1, _settings.InternalMugshot.OutputHeight);
        double rectH = outAspect <= prevW / prevH ? prevH : prevW / outAspect;
        double rectW = outAspect <= prevW / prevH ? prevH * outAspect : prevW;

        OverlayCanvas.Width = prevW;
        OverlayCanvas.Height = prevH;
        CropRect.Width = Math.Max(0, rectW);
        CropRect.Height = Math.Max(0, rectH);
        Canvas.SetLeft(CropRect, (prevW - rectW) * 0.5);
        Canvas.SetTop(CropRect, (prevH - rectH) * 0.5);
        CropRect.IsVisible = true;
    }

    private sealed class CameraModeWatcher
    {
        private readonly Settings _settings;
        private readonly Action _onCameraModeChanged;
        private readonly Action _onAutoTunablesChanged;
        private readonly Action _onOutputDimsChanged;
        private readonly DispatcherTimer _timer;
        private InternalMugshotCameraMode _lastMode;
        private float _lastTopFrac, _lastBotFrac, _lastYaw, _lastPitch, _lastPad;
        private bool _lastAccessories;
        private int _lastOutW, _lastOutH;

        public CameraModeWatcher(Settings settings, Action onMode, Action onAuto, Action onOut)
        {
            _settings = settings;
            _onCameraModeChanged = onMode;
            _onAutoTunablesChanged = onAuto;
            _onOutputDimsChanged = onOut;
            Snapshot();
            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _timer.Tick += (_, _) => Tick();
            _timer.Start();
        }

        public void Stop() => _timer.Stop();

        private void Snapshot()
        {
            InternalMugshotSettings c = _settings.InternalMugshot;
            _lastMode = c.CameraMode;
            _lastTopFrac = c.HeadTopFraction;
            _lastBotFrac = c.HeadBottomFraction;
            _lastYaw = c.Yaw;
            _lastPitch = c.Pitch;
            _lastPad = c.HairAbovePadding;
            _lastAccessories = c.IncludeAccessories;
            _lastOutW = c.OutputWidth;
            _lastOutH = c.OutputHeight;
        }

        private void Tick()
        {
            InternalMugshotSettings c = _settings.InternalMugshot;
            if (c.CameraMode != _lastMode)
            {
                _lastMode = c.CameraMode;
                _onCameraModeChanged();
            }

            if (c.OutputWidth != _lastOutW || c.OutputHeight != _lastOutH)
            {
                _lastOutW = c.OutputWidth;
                _lastOutH = c.OutputHeight;
                _onOutputDimsChanged();
            }

            if (c.HeadTopFraction != _lastTopFrac || c.HeadBottomFraction != _lastBotFrac || c.Yaw != _lastYaw
                || c.Pitch != _lastPitch || c.HairAbovePadding != _lastPad || c.IncludeAccessories != _lastAccessories)
            {
                Snapshot();
                _onAutoTunablesChanged();
            }
        }
    }
}

internal static class SettingsAccessor
{
    public static Settings GetSettings() =>
        Locator.Current.GetService<Settings>() ?? throw new InvalidOperationException("Settings not registered with Splat.");
}
