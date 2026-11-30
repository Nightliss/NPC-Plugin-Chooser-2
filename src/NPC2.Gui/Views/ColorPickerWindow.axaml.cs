using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace NPC2.Gui.Views;

public partial class ColorPickerWindow : Window
{
    public ColorPickerWindow()
    {
        InitializeComponent();
    }

    public Color Initial
    {
        set => Picker.Color = value;
    }

    public Color? PickedColor { get; private set; }

    private void OnOk(object? sender, RoutedEventArgs e)
    {
        PickedColor = Picker.Color;
        Close();
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close();
}
