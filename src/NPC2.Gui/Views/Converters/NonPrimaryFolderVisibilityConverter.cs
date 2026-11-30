using System.Globalization;
using Avalonia.Data.Converters;
using NPC2.Gui.ViewModels;

namespace NPC2.Gui.Views;

public class NonPrimaryFolderVisibilityConverter : IMultiValueConverter
{
    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values.Count < 2 || values[0] is not string path || values[1] is not ModSettingViewModel modSetting)
        {
            return false;
        }

        return !modSetting.IsPrimaryFolderPath(path);
    }
}
