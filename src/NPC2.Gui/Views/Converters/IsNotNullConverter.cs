using System;
using System.Globalization;
using System.Windows.Data;

namespace NPC2.Gui.Views // Or your Converters namespace
{
    [ValueConversion(typeof(object), typeof(bool))]
    public class IsNotNullConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            // Returns true if the value is NOT null, false otherwise
            return value != null;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            // ConvertBack is typically not needed for this scenario
            throw new NotImplementedException();
        }
    }
}