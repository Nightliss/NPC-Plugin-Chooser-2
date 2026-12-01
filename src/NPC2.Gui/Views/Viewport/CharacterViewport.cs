using Avalonia;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NPC2.Gui.Services.CharacterViewerHost;
using NPC2.Gui.ViewModels;
using OpenTK.Graphics.OpenGL4;
using SkyRender;
using SkyRender.Avalonia;
using SkyRender.Character;
using SkyRender.Viewing;
using Splat;

namespace NPC2.Gui.Views.Viewport;

public sealed class CharacterViewport : SkyRenderGlView
{
    private const int MsaaSamples = 4;

    public static readonly StyledProperty<InternalMugshotPreviewViewModel?> PreviewProperty =
        AvaloniaProperty.Register<CharacterViewport, InternalMugshotPreviewViewModel?>(nameof(Preview));

    private InternalMugshotPreviewViewModel? _subscribed;
    private InternalMugshotPreviewViewModel? _initializedFor;
    private InternalMugshotPreviewViewModel? _retired;
    private InternalMugshotPreviewViewModel? _shutdownVm;
    private int _invalidatePending;
    private int _msaaFbo = -1;
    private int _msaaColorRbo = -1;
    private int _msaaDepthRbo = -1;
    private (int W, int H) _msaaSize;

    public CharacterViewport()
    {
        ControlsEnabled = false;
        GlReady += TryInitViewer;
        RenderFrame += OnFrame;
        GlClosing += OnClosing;
        GlFailed += OnFailed;
    }

    public InternalMugshotPreviewViewModel? Preview
    {
        get => GetValue(PreviewProperty);
        set => SetValue(PreviewProperty, value);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Subscribe(Preview);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Subscribe(null);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != PreviewProperty)
        {
            return;
        }

        if (_initializedFor is { } old && !ReferenceEquals(old, change.NewValue))
        {
            _retired = old;
            _initializedFor = null;
            RequestFrame();
        }

        if (this.IsAttachedToVisualTree())
        {
            Subscribe(Preview);
        }
    }

    private void Subscribe(InternalMugshotPreviewViewModel? vm)
    {
        if (ReferenceEquals(_subscribed, vm))
        {
            return;
        }

        if (_subscribed is { } old)
        {
            old.ViewShutdownRequested -= OnShutdownRequested;
            old.Viewer.PropertyChanged -= OnViewerChanged;
            old.Viewer.SceneCommitted -= RequestFrame;
        }

        _subscribed = vm;
        if (vm is null)
        {
            return;
        }

        Camera = vm.Viewer.Camera;
        vm.ViewShutdownRequested += OnShutdownRequested;
        vm.Viewer.PropertyChanged += OnViewerChanged;
        vm.Viewer.SceneCommitted += RequestFrame;
        if (InitError is { } failure)
        {
            vm.NotifyGlFailed(failure);
        }

        RequestFrame();
    }

    private void OnViewerChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => RequestFrame();

    private void RequestFrame()
    {
        if (Interlocked.Exchange(ref _invalidatePending, 1) == 0)
        {
            Dispatcher.UIThread.Post(() =>
            {
                Volatile.Write(ref _invalidatePending, 0);
                Invalidate();
            });
        }
    }

    private void OnShutdownRequested()
    {
        _shutdownVm = _subscribed;
        if (!IsGlReady)
        {
            _subscribed?.Dispose();
        }
    }

    private void TryInitViewer()
    {
        if (Preview is not { } vm || ReferenceEquals(_initializedFor, vm))
        {
            return;
        }

        vm.Viewer.InitializeGl(ModuleResourceLocator.ShaderDirectory);
        _initializedFor = vm;
        vm.NotifyGlReady();
    }

    private void OnFrame(ViewFrame frame)
    {
        if (_retired is { } retired)
        {
            _retired = null;
            Release(retired);
        }

        TryInitViewer();
        if (_initializedFor is not { } vm)
        {
            return;
        }

        VM_CharacterViewer viewer = vm.Viewer;
        viewer.ProcessPendingScene();

        GL.GetInteger(GetPName.DrawFramebufferBinding, out int target);
        int w = frame.Width, h = frame.Height;
        try
        {
            EnsureMsaa(w, h);
            if (_msaaFbo > 0)
            {
                GL.BindFramebuffer(FramebufferTarget.Framebuffer, _msaaFbo);
                GL.Enable(EnableCap.Multisample);
                viewer.Renderer.Render(viewer.Camera, w, h);
                GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer, _msaaFbo);
                GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer, target);
                GL.BlitFramebuffer(0, 0, w, h, 0, 0, w, h, ClearBufferMask.ColorBufferBit, BlitFramebufferFilter.Nearest);
            }
            else
            {
                viewer.Renderer.Render(viewer.Camera, w, h);
            }
        }
        finally
        {
            GL.BindFramebuffer(FramebufferTarget.Framebuffer, target);
        }

        if (viewer.HasPendingSceneWork)
        {
            Invalidate();
        }
    }

    private void OnClosing()
    {
        DestroyMsaa();
        if (_retired is { } retired)
        {
            _retired = null;
            Release(retired);
        }

        if (_initializedFor is { } vm)
        {
            _initializedFor = null;
            Release(vm);
        }
    }

    private void Release(InternalMugshotPreviewViewModel vm)
    {
        vm.NotifyGlLost();
        if (vm.IsDisposed)
        {
            return;
        }

        if (ReferenceEquals(vm, _shutdownVm))
        {
            vm.Dispose();
        }
        else
        {
            vm.Viewer.HandleGlContextLoss();
        }
    }

    private void OnFailed(string reason)
    {
        _subscribed?.NotifyGlFailed(reason);
        Locator.Current.GetService<GlViewportFailsafe>()?.Report(reason);
    }

    private void EnsureMsaa(int width, int height)
    {
        if (_msaaFbo != -1 && _msaaSize == (width, height))
        {
            return;
        }

        DestroyMsaa();
        _msaaFbo = GL.GenFramebuffer();
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, _msaaFbo);

        _msaaColorRbo = GL.GenRenderbuffer();
        GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, _msaaColorRbo);
        GL.RenderbufferStorageMultisample(RenderbufferTarget.Renderbuffer, MsaaSamples, RenderbufferStorage.Rgba8, width, height);
        GL.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, RenderbufferTarget.Renderbuffer, _msaaColorRbo);

        _msaaDepthRbo = GL.GenRenderbuffer();
        GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, _msaaDepthRbo);
        GL.RenderbufferStorageMultisample(RenderbufferTarget.Renderbuffer, MsaaSamples, RenderbufferStorage.Depth24Stencil8, width, height);
        GL.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthStencilAttachment, RenderbufferTarget.Renderbuffer, _msaaDepthRbo);

        if (GL.CheckFramebufferStatus(FramebufferTarget.Framebuffer) != FramebufferErrorCode.FramebufferComplete)
        {
            DestroyMsaa();
            return;
        }

        _msaaSize = (width, height);
    }

    private void DestroyMsaa()
    {
        if (_msaaDepthRbo != -1) { GL.DeleteRenderbuffer(_msaaDepthRbo); _msaaDepthRbo = -1; }
        if (_msaaColorRbo != -1) { GL.DeleteRenderbuffer(_msaaColorRbo); _msaaColorRbo = -1; }
        if (_msaaFbo != -1) { GL.DeleteFramebuffer(_msaaFbo); _msaaFbo = -1; }
        _msaaSize = (0, 0);
    }
}
