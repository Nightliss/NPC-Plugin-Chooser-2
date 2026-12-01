using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NPC2.Core.Models;
using NPC2.Core.Services.Mugshots;
using NPC2.Gui.ViewModels;
using SkyRender;
using SkyRender.Character;
using SkyRender.Character.Offscreen;
using SkyRender.Viewing;

namespace NPC2.Gui.Views;

public partial class LiveTileViewportView : UserControl
{
    private const double MinimumDragDistance = 4;

    public static readonly AttachedProperty<LiveTileCameraSyncGroup?> SyncGroupProperty =
        AvaloniaProperty.RegisterAttached<LiveTileViewportView, Control, LiveTileCameraSyncGroup?>("SyncGroup", inherits: true);

    private InternalMugshotPreviewViewModel? _vm;
    private VM_CharacterViewer? _viewer;
    private Settings? _settings;
    private bool _userAdjustedCamera;
    private int _buttonsHeld;
    private Point _dragStart;
    private bool _gestureMoved;
    private LiveTileCameraSyncGroup? _joinedGroup;
    private OrbitCamera? _joinedCamera;

    public LiveTileViewportView()
    {
        InitializeComponent();
        Surface.Pressed += OnPressed;
        Surface.Moved += OnMoved;
        Surface.Released += OnReleased;
        Surface.Wheel += OnWheel;
        Surface.InputCancelled += OnInputCancelled;
        this.GetObservable(SyncGroupProperty).Subscribe(_ => UpdateSyncMembership());
    }

    public static LiveTileCameraSyncGroup? GetSyncGroup(Control control) => control.GetValue(SyncGroupProperty);

    public static void SetSyncGroup(Control control, LiveTileCameraSyncGroup? value) => control.SetValue(SyncGroupProperty, value);

    // Asked from the tile list's tunnelled release handler, which runs before this view's own release handler clears the drag.
    public static bool IsDragRelease(object? source) =>
        (source as Visual)?.GetSelfAndVisualAncestors().OfType<LiveTileViewportView>().FirstOrDefault() is { _gestureMoved: true };

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_viewer != null)
        {
            _viewer.SceneCommitted -= OnSceneCommitted;
        }

        if (_vm != null)
        {
            _vm.ViewShutdownRequested -= OnShutdownRequested;
        }

        _vm = DataContext as InternalMugshotPreviewViewModel;
        _viewer = _vm?.Viewer;
        _userAdjustedCamera = false;

        if (_viewer != null)
        {
            _viewer.SceneCommitted += OnSceneCommitted;
        }

        if (_vm != null)
        {
            _vm.ViewShutdownRequested += OnShutdownRequested;
            _settings = SettingsAccessor.GetSettings();
        }

        UpdateSyncMembership();
    }

    private void OnShutdownRequested()
    {
        LeaveSyncGroup();
        if (!Surface.GlViewport.IsAttachedToVisualTree())
        {
            _vm?.Dispose();
        }
    }

    private void UpdateSyncMembership()
    {
        LiveTileCameraSyncGroup? group = GetSyncGroup(this);
        OrbitCamera? camera = group != null ? _viewer?.Camera : null;
        if (ReferenceEquals(group, _joinedGroup) && ReferenceEquals(camera, _joinedCamera))
        {
            return;
        }

        LeaveSyncGroup();
        if (group != null && camera != null)
        {
            group.Join(camera);
            _joinedGroup = group;
            _joinedCamera = camera;
            if (_viewer!.IsSceneReady && !_userAdjustedCamera)
            {
                group.SetBaseline(camera);
            }
        }
    }

    private void LeaveSyncGroup()
    {
        if (_joinedGroup != null && _joinedCamera != null)
        {
            _joinedGroup.Leave(_joinedCamera);
        }

        _joinedGroup = null;
        _joinedCamera = null;
    }

    private void PublishUserCameraChange()
    {
        if (_joinedGroup != null && _joinedCamera != null)
        {
            _joinedGroup.PublishUserChange(_joinedCamera);
        }
    }

    private void OnSceneCommitted() => Dispatcher.UIThread.Post(ApplyMugshotFraming);

    private void ApplyMugshotFraming()
    {
        if (_viewer == null || _settings == null || _userAdjustedCamera || !_viewer.IsSceneReady)
        {
            return;
        }

        if (!ApplyOwnFraming())
        {
            return;
        }

        _joinedGroup?.SetBaseline(_viewer.Camera);
        _joinedGroup?.TryAdoptLockedView(_viewer.Camera);
    }

    private bool ApplyOwnFraming()
    {
        if (_viewer == null || _settings == null)
        {
            return false;
        }

        if (_vm?.InitialCameraPose is { } pose)
        {
            _viewer.Camera.Azimuth = pose.Azimuth;
            _viewer.Camera.Elevation = pose.Elevation;
            _viewer.Camera.Distance = pose.Distance;
            _viewer.Camera.Target = new OpenTK.Mathematics.Vector3(pose.TargetX, pose.TargetY, pose.TargetZ);
            return true;
        }

        InternalMugshotSettings cfg = _settings.InternalMugshot;
        if (cfg.CameraMode == InternalMugshotCameraMode.Manual)
        {
            cfg.ApplyManualTo(_viewer.Camera);
            return true;
        }

        CameraFraming.MeshAware framing = cfg.AutoFraming();
        try
        {
            // Output size, not the tile's: the fitter reads only the aspect, and the tile is packed at the output aspect.
            MeshAwareCameraFitter.ApplyTo(_viewer, framing, Math.Max(1, cfg.OutputWidth), Math.Max(1, cfg.OutputHeight));
            return true;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("LiveTileViewportView: MeshAwareCameraFitter.ApplyTo failed: " + ex.Message);
            return false;
        }
    }

    private void OnPressed(ViewButton button, Point pos)
    {
        if (_viewer == null || button == ViewButton.Right)
        {
            return;
        }

        _viewer.Camera.OnMouseDown((float)pos.X, (float)pos.Y, button == ViewButton.Left, middleButton: button == ViewButton.Middle);
        _buttonsHeld++;
        _dragStart = pos;
        _gestureMoved = false;
    }

    private void OnMoved(Point pos)
    {
        if (_viewer == null)
        {
            return;
        }

        _viewer.Camera.OnMouseMove((float)pos.X, (float)pos.Y, (float)Surface.GlViewport.Bounds.Height);
        if (_buttonsHeld == 0)
        {
            return;
        }

        if (Math.Abs(pos.X - _dragStart.X) >= MinimumDragDistance || Math.Abs(pos.Y - _dragStart.Y) >= MinimumDragDistance)
        {
            _gestureMoved = true;
            _userAdjustedCamera = true;
        }

        PublishUserCameraChange();
    }

    private void OnReleased(ViewButton button)
    {
        if (_viewer == null)
        {
            return;
        }

        _viewer.Camera.OnMouseUp();
        _buttonsHeld = Math.Max(0, _buttonsHeld - 1);
    }

    private void OnInputCancelled()
    {
        _buttonsHeld = 0;
        _gestureMoved = false;
    }

    private void OnWheel(float notches)
    {
        if (_viewer == null)
        {
            return;
        }

        _viewer.Camera.OnMouseWheelNotches(notches);
        _userAdjustedCamera = true;
        _gestureMoved = true;
        PublishUserCameraChange();
    }
}
