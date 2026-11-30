using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace NPC2.Gui.Views;

public static class NumericRestore
{
    public static readonly AttachedProperty<bool> IsEnabledProperty =
        AvaloniaProperty.RegisterAttached<NumericUpDown, bool>("IsEnabled", typeof(NumericRestore));

    private static readonly AttachedProperty<decimal?> LastValueProperty =
        AvaloniaProperty.RegisterAttached<NumericUpDown, decimal?>("LastValue", typeof(NumericRestore));

    static NumericRestore()
    {
        IsEnabledProperty.Changed.AddClassHandler<NumericUpDown>(OnEnabledChanged);
    }

    public static bool GetIsEnabled(NumericUpDown control) => control.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(NumericUpDown control, bool value) => control.SetValue(IsEnabledProperty, value);

    private static void OnEnabledChanged(NumericUpDown control, AvaloniaPropertyChangedEventArgs e)
    {
        control.PropertyChanged -= OnPropertyChanged;
        control.LostFocus -= OnLostFocus;
        if (e.NewValue is true)
        {
            control.SetValue(LastValueProperty, control.Value);
            control.PropertyChanged += OnPropertyChanged;
            control.LostFocus += OnLostFocus;
        }
    }

    private static void OnPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == NumericUpDown.ValueProperty && e.NewValue is decimal value)
        {
            ((NumericUpDown)sender!).SetValue(LastValueProperty, value);
        }
    }

    private static void OnLostFocus(object? sender, RoutedEventArgs e)
    {
        var control = (NumericUpDown)sender!;
        if (control.Value == null)
        {
            control.Value = control.GetValue(LastValueProperty);
        }
    }
}
