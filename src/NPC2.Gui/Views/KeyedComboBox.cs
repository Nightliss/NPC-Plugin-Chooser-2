using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;

namespace NPC2.Gui.Views;

public static class KeyedComboBox
{
    public static readonly AttachedProperty<bool> IsEnabledProperty =
        AvaloniaProperty.RegisterAttached<ComboBox, bool>("IsEnabled", typeof(KeyedComboBox));

    static KeyedComboBox()
    {
        IsEnabledProperty.Changed.AddClassHandler<ComboBox>(OnEnabledChanged);
    }

    public static bool GetIsEnabled(ComboBox control) => control.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(ComboBox control, bool value) => control.SetValue(IsEnabledProperty, value);

    private static void OnEnabledChanged(ComboBox control, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.NewValue is true)
        {
            control.SelectedValueBinding = new Binding("Key");
            control.DisplayMemberBinding = new Binding("Value");
        }
    }
}
