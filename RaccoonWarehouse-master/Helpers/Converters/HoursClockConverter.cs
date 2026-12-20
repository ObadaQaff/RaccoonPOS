using System;
using System.Globalization;
using System.Windows.Data;

namespace RaccoonWarehouse.Helpers.Converters
{
    /// <summary>
    /// Shows decimal worked hours as hours:minutes, e.g. 1.8333 -> "1:50", 0.69 -> "0:41".
    /// Display only: the stored value stays decimal hours.
    /// </summary>
    public sealed class HoursClockConverter : IValueConverter
    {
        public static readonly HoursClockConverter Instance = new();

        public static string Format(decimal hours)
        {
            var minutes = (int)Math.Round(hours * 60m, MidpointRounding.AwayFromZero);
            return $"{minutes / 60}:{minutes % 60:00}";
        }

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            => value is decimal hours ? Format(hours) : value?.ToString() ?? string.Empty;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => Binding.DoNothing;
    }
}
