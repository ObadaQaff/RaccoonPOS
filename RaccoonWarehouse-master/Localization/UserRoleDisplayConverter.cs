using System;
using System.Globalization;
using System.Windows.Data;

namespace RaccoonWarehouse.Localization;

public sealed class UserRoleDisplayConverter : IValueConverter
{
    public static string PharmacistLabel => RaccoonWarehouse.Domain.Settings.BusinessProfile.ApplyTerms("صيدلي / Pharmacist");

    public static UserRoleDisplayConverter Instance { get; } = new();

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => GetLabel(value);

    public static string GetLabel(object? value)
    {
        var role = value?.ToString();
        if (string.Equals(role, "Delegate", StringComparison.OrdinalIgnoreCase)) return "مندوب / Sales rep";
        return string.Equals(role, "Casher", StringComparison.OrdinalIgnoreCase)
            ? PharmacistLabel
            : role ?? string.Empty;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;
}
