using System.Globalization;
using Avalonia.Data;
using Avalonia.Data.Converters;

namespace NPC2.Gui.Views;

public class EnumMatchToBooleanConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value == null || parameter == null)
        {
            return false;
        }

        return string.Equals(value.ToString(), parameter.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        Type enumType = Nullable.GetUnderlyingType(targetType) ?? targetType;
        if (value is not true || parameter == null || !enumType.IsEnum ||
            !Enum.TryParse(enumType, parameter.ToString(), true, out object? parsed) || !Enum.IsDefined(enumType, parsed))
        {
            return BindingOperations.DoNothing;
        }

        return parsed;
    }
}
