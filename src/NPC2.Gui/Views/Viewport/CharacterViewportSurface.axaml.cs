using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using SkyRender.Viewing;

namespace NPC2.Gui.Views.Viewport;

public partial class CharacterViewportSurface : UserControl
{
    public static readonly StyledProperty<double> LoadingFontSizeProperty =
        AvaloniaProperty.Register<CharacterViewportSurface, double>(nameof(LoadingFontSize), 13);

    private int _held;

    public CharacterViewportSurface()
    {
        InitializeComponent();
        InputLayer.PointerPressed += OnPressed;
        InputLayer.PointerMoved += (_, e) => Moved?.Invoke(e.GetPosition(Viewport));
        InputLayer.PointerReleased += OnReleased;
        InputLayer.PointerWheelChanged += (_, e) =>
        {
            Wheel?.Invoke((float)e.Delta.Y);
            e.Handled = true;
        };
        InputLayer.PointerCaptureLost += (_, _) =>
        {
            _held = 0;
            InputCancelled?.Invoke();
        };
    }

    public event Action<ViewButton, Point>? Pressed;

    public event Action<Point>? Moved;

    public event Action<ViewButton>? Released;

    public event Action<float>? Wheel;

    public event Action? InputCancelled;

    public double LoadingFontSize
    {
        get => GetValue(LoadingFontSizeProperty);
        set => SetValue(LoadingFontSizeProperty, value);
    }

    public CharacterViewport GlViewport => Viewport;

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        ViewButton? button = e.GetCurrentPoint(InputLayer).Properties.PointerUpdateKind switch
        {
            PointerUpdateKind.LeftButtonPressed => ViewButton.Left,
            PointerUpdateKind.MiddleButtonPressed => ViewButton.Middle,
            PointerUpdateKind.RightButtonPressed => ViewButton.Right,
            _ => null,
        };
        if (button is not { } pressed)
        {
            return;
        }

        if (_held++ == 0)
        {
            e.Pointer.Capture(InputLayer);
        }

        Pressed?.Invoke(pressed, e.GetPosition(Viewport));
    }

    private void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        ViewButton? button = e.InitialPressMouseButton switch
        {
            MouseButton.Left => ViewButton.Left,
            MouseButton.Middle => ViewButton.Middle,
            MouseButton.Right => ViewButton.Right,
            _ => null,
        };
        if (button is not { } released)
        {
            return;
        }

        if (_held > 0 && --_held == 0)
        {
            e.Pointer.Capture(null);
        }

        Released?.Invoke(released);
    }
}
