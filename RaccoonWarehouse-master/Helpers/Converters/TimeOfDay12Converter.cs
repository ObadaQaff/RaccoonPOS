using System;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows.Data;

namespace RaccoonWarehouse.Helpers.Converters
{
    /// <summary>
    /// Shows a time of day (TimeSpan) in 12-hour form, e.g. 20:30 -> "08:30 PM".
    /// Also parses what a user types: "8:30 PM", "8 pm", "8:30م", or 24-hour "20:30" / "20".
    /// </summary>
    public sealed class TimeOfDay12Converter : IValueConverter
    {
        public static readonly TimeOfDay12Converter Instance = new();

        private static readonly Regex Pattern = new(
            @"^\s*(?<h>\d{1,2})(?::(?<m>\d{2}))?\s*(?<ampm>am|pm|a\.m\.|p\.m\.|ص|م)?\s*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public static string Format(TimeSpan time)
            => DateTime.Today.Add(time).ToString("hh:mm tt", CultureInfo.InvariantCulture);

        public static bool TryParse(string? text, out TimeSpan time)
        {
            time = default;
            var match = Pattern.Match(text ?? string.Empty);
            if (!match.Success)
                return false;

            var hour = int.Parse(match.Groups["h"].Value, CultureInfo.InvariantCulture);
            var minute = match.Groups["m"].Success ? int.Parse(match.Groups["m"].Value, CultureInfo.InvariantCulture) : 0;
            if (minute > 59)
                return false;

            if (match.Groups["ampm"].Success)
            {
                if (hour is < 1 or > 12)
                    return false;
                var marker = match.Groups["ampm"].Value.ToLowerInvariant();
                var isPm = marker.StartsWith("p") || marker == "م";
                hour %= 12;
                if (isPm)
                    hour += 12;
            }
            else if (hour > 23)
            {
                return false;
            }

            time = new TimeSpan(hour, minute, 0);
            return true;
        }

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            => value is TimeSpan time ? Format(time) : value?.ToString() ?? string.Empty;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => Binding.DoNothing;
    }
}
