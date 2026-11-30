using System.Globalization;
using Avalonia.Data.Converters;

namespace NPC2.Gui.Views;

public class ModStatusToolTipMultiConverter : IMultiValueConverter
{
    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values.Count < 3 || values[0] is not bool hasMugshotPath || values[1] is not bool hasModPaths || values[2] is not bool isMugshotOnly)
        {
            return "Status: Unknown";
        }

        string baseStatus;
        if (hasMugshotPath && hasModPaths)
        {
            baseStatus = "Status: OK (Has Mugshot path and Mod Data path(s))";
        }
        else if (!hasMugshotPath && hasModPaths)
        {
            baseStatus = "Status: Partial (Has Mod Data path(s), but no Mugshot path assigned)";
        }
        else if (hasMugshotPath)
        {
            baseStatus = "Status: Partial (Has Mugshot path, but no Mod Data path(s) assigned)";
        }
        else
        {
            baseStatus = "Status: Incomplete (Requires Mugshot Path and/or Mod Data Path assignment)";
        }

        return isMugshotOnly
            ? baseStatus + "\n(Note: This entry was created from a Mugshot folder and will not be saved in settings)"
            : baseStatus;
    }
}
