using System;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace WindowsDiagnosticsApp.Converters
{
    public class SeverityToColorConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            var severity = value?.ToString()?.ToLowerInvariant();

            return severity switch
            {
                "critical" => new SolidColorBrush(Color.FromRgb(232, 93, 85)),
                "high" => new SolidColorBrush(Color.FromRgb(230, 174, 62)),
                "medium" => new SolidColorBrush(Color.FromRgb(88, 166, 255)),
                "low" => new SolidColorBrush(Color.FromRgb(56, 211, 126)),
                _ => new SolidColorBrush(Color.FromRgb(148, 160, 174))
            };
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }
}
