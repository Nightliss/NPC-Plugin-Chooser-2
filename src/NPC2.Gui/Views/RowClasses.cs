using Avalonia;
using Avalonia.Controls;

namespace NPC2.Gui.Views;

public abstract class RowClasses : AvaloniaObject
{
    public static readonly AttachedProperty<bool> ErrorProperty =
        AvaloniaProperty.RegisterAttached<RowClasses, DataGridRow, bool>("Error");

    public static readonly AttachedProperty<bool> WarningProperty =
        AvaloniaProperty.RegisterAttached<RowClasses, DataGridRow, bool>("Warning");

    public static readonly AttachedProperty<bool> NoteProperty =
        AvaloniaProperty.RegisterAttached<RowClasses, DataGridRow, bool>("Note");

    public static readonly AttachedProperty<bool> IgnoredProperty =
        AvaloniaProperty.RegisterAttached<RowClasses, DataGridRow, bool>("Ignored");

    public static bool GetError(DataGridRow row) => row.GetValue(ErrorProperty);

    public static void SetError(DataGridRow row, bool value) => row.SetValue(ErrorProperty, value);

    public static bool GetWarning(DataGridRow row) => row.GetValue(WarningProperty);

    public static void SetWarning(DataGridRow row, bool value) => row.SetValue(WarningProperty, value);

    public static bool GetNote(DataGridRow row) => row.GetValue(NoteProperty);

    public static void SetNote(DataGridRow row, bool value) => row.SetValue(NoteProperty, value);

    public static bool GetIgnored(DataGridRow row) => row.GetValue(IgnoredProperty);

    public static void SetIgnored(DataGridRow row, bool value) => row.SetValue(IgnoredProperty, value);

    static RowClasses()
    {
        Track(ErrorProperty, "error");
        Track(WarningProperty, "warning");
        Track(NoteProperty, "note");
        Track(IgnoredProperty, "ignored");
    }

    private static void Track(AttachedProperty<bool> property, string cssClass) =>
        property.Changed.AddClassHandler<DataGridRow>((row, e) => row.Classes.Set(cssClass, e.GetNewValue<bool>()));
}
