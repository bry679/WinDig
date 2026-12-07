using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace WindowsDiagnosticsApp.Converters
{
    /// <summary>
    /// Maps a severity / event level / status keyword to a themed brush.
    /// ConverterParameter "Soft" returns a translucent background tint of the same hue.
    /// </summary>
    public class SeverityToColorConverter : IValueConverter
    {
        private static readonly Brush Danger = Make(0xF0, 0x60, 0x5A);
        private static readonly Brush Orange = Make(0xF0, 0x8A, 0x4B);
        private static readonly Brush Warning = Make(0xE3, 0xA7, 0x3B);
        private static readonly Brush Accent = Make(0x5B, 0x8C, 0xFF);
        private static readonly Brush Success = Make(0x3F, 0xB9, 0x7A);
        private static readonly Brush Info = Make(0x4F, 0xB3, 0xD9);
        private static readonly Brush Neutral = Make(0x8A, 0x95, 0xA3);

        private static readonly Brush DangerSoft = Make(0xF0, 0x60, 0x5A, 0x24);
        private static readonly Brush OrangeSoft = Make(0xF0, 0x8A, 0x4B, 0x24);
        private static readonly Brush WarningSoft = Make(0xE3, 0xA7, 0x3B, 0x24);
        private static readonly Brush AccentSoft = Make(0x5B, 0x8C, 0xFF, 0x24);
        private static readonly Brush SuccessSoft = Make(0x3F, 0xB9, 0x7A, 0x24);
        private static readonly Brush InfoSoft = Make(0x4F, 0xB3, 0xD9, 0x24);
        private static readonly Brush NeutralSoft = Make(0x8A, 0x95, 0xA3, 0x1C);

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            var key = value?.ToString()?.Trim().ToLowerInvariant() ?? string.Empty;
            bool soft = string.Equals(parameter as string, "Soft", StringComparison.OrdinalIgnoreCase);

            return key switch
            {
                "critical" or "danger" or "error-state" => soft ? DangerSoft : Danger,
                "high" or "error" => soft ? OrangeSoft : Orange,
                "medium" or "warning" => soft ? WarningSoft : Warning,
                "low" or "busy" => soft ? AccentSoft : Accent,
                "success" or "ok" => soft ? SuccessSoft : Success,
                "informational" or "info" => soft ? InfoSoft : Info,
                _ => soft ? NeutralSoft : Neutral
            };
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => DependencyProperty.UnsetValue;

        private static Brush Make(byte r, byte g, byte b, byte a = 0xFF)
        {
            var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
            brush.Freeze();
            return brush;
        }
    }

    /// <summary>bool → Visibility; ConverterParameter "Invert" flips the logic.</summary>
    public class BoolToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            bool flag = value is bool b && b;
            if (string.Equals(parameter as string, "Invert", StringComparison.OrdinalIgnoreCase))
                flag = !flag;
            return flag ? Visibility.Visible : Visibility.Collapsed;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => value is Visibility v && v == Visibility.Visible;
    }

    public class InverseBoolConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            => !(value is bool b && b);

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => !(value is bool b && b);
    }

    /// <summary>Hides an element when the bound string is null/empty.</summary>
    public class StringToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            => string.IsNullOrWhiteSpace(value as string) ? Visibility.Collapsed : Visibility.Visible;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => DependencyProperty.UnsetValue;
    }
}
