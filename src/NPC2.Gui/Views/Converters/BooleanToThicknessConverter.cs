using System.Globalization;
using Avalonia;
using Avalonia.Data;
using Avalonia.Data.Converters;

namespace NPC2.Gui.Views;

public class BooleanToThicknessConverter : IValueConverter
{
    public Thickness TrueThickness { get; set; } = new(1);
    public Thickness FalseThickness { get; set; } = new(0);

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? TrueThickness : FalseThickness;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        BindingOperations.DoNothing;
}
