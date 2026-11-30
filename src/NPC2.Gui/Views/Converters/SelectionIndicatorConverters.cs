using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace NPC2.Gui.Views;

public class SelectionIndicatorConverter : IMultiValueConverter
{
    private static readonly Thickness BarThickness = new(3, 0, 0, 0);
    private static readonly Thickness BarPadding = new(6, 0, 0, 0);

    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        bool hasBrush = values.Count >= 2 && values[1] is IBrush;
        bool isBar = hasBrush && values[0] is "Bar";
        return parameter switch
        {
            "thickness" => isBar ? BarThickness : default(Thickness),
            "padding" => isBar ? BarPadding : default(Thickness),
            "textBrush" => hasBrush && values[0] is "Text Color" ? values[1] : AvaloniaProperty.UnsetValue,
            _ => AvaloniaProperty.UnsetValue,
        };
    }
}
