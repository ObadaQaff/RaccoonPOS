namespace RaccoonWarehouse.Application.Service.Permissions;

public sealed record ReportPeriodLimitOption(int? Days, string ArabicName, string EnglishName)
{
    public string DisplayName => $"{ArabicName} / {EnglishName}";
}

/// <summary>
/// Numeric limits stored per permission group (table PermissionGroupLimits).
/// A missing row always means "no limit".
/// </summary>
public static class PermissionLimitRegistry
{
    /// <summary>How many days back a report may show (0 = today only).</summary>
    public const string ReportMaxDays = "ReportMaxDays";

    public const string HelpArabic = "أقدم فترة يستطيع المستخدم عرضها في هذا التقرير. مثال: «أسبوع» تعني آخر 7 أيام فقط، ولا يستطيع اختيار تاريخ أقدم.";

    private static readonly HashSet<string> PeriodLimitedAreas = new(StringComparer.OrdinalIgnoreCase)
    {
        "Sales.SalesReports.Sales",
        "Purchasing.PurchaseReports.Purchase",
        "Inventory.StockReports.StockMovements",
        "Inventory.StockReports.MovementSummary",
        "Inventory.StockReports.ProductProfit"
    };

    public static IReadOnlyList<ReportPeriodLimitOption> PeriodOptions { get; } = new ReportPeriodLimitOption[]
    {
        new(null, "بدون حد", "No limit"),
        new(0, "اليوم فقط", "Today only"),
        new(1, "اليوم والأمس", "Today and yesterday"),
        new(7, "أسبوع", "Week"),
        new(14, "أسبوعين", "Two weeks"),
        new(31, "شهر", "Month"),
        new(366, "سنة", "Year")
    };

    public static IReadOnlyCollection<string> PeriodAreas => PeriodLimitedAreas;

    public static bool SupportsPeriodLimit(string areaKey) => PeriodLimitedAreas.Contains(areaKey);

    public static bool IsKnown(string areaKey, string limitKey)
        => string.Equals(limitKey, ReportMaxDays, StringComparison.Ordinal) && SupportsPeriodLimit(areaKey);
}
