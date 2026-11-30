using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using Avalonia.Data.Converters;

namespace NPC2.Gui.Views;

public class EnumDescriptionConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value == null)
        {
            return string.Empty;
        }

        if (value is not Enum enumValue)
        {
            return value.ToString() ?? string.Empty;
        }

        return GetEnumDescription(enumValue);
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();

    public static string GetEnumDescription(Enum enumObj)
    {
        FieldInfo? fieldInfo = enumObj.GetType().GetField(enumObj.ToString());
        DescriptionAttribute? attribute = fieldInfo?.GetCustomAttributes(false).OfType<DescriptionAttribute>().FirstOrDefault();
        return attribute?.Description ?? enumObj.ToString();
    }
}
