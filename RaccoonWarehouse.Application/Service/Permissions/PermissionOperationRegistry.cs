using RaccoonWarehouse.Domain.Enums;

namespace RaccoonWarehouse.Application.Service.Permissions;

public sealed record PermissionOperationInfo(
    PermissionOperation Operation,
    string ArabicName,
    string EnglishName,
    string ArabicHelp,
    PermissionLevel LegacyLevel);

public static class PermissionOperationRegistry
{
    public static IReadOnlyList<PermissionOperationInfo> All { get; } = new PermissionOperationInfo[]
    {
        new(PermissionOperation.View, "عرض", "View", "فتح الشاشة وقراءة البيانات بدون أي تغيير.", PermissionLevel.View),
        new(PermissionOperation.ViewAll, "عرض مستندات الجميع", "All users' documents", "رؤية المستندات التي أنشأها كل المستخدمين. بدونها يرى المستخدم مستنداته فقط.", PermissionLevel.View),
        new(PermissionOperation.Print, "طباعة", "Print", "طباعة المستند أو التقرير.", PermissionLevel.View),
        new(PermissionOperation.Export, "تصدير", "Export", "تصدير البيانات إلى Excel أو PDF.", PermissionLevel.View),
        new(PermissionOperation.Create, "إنشاء", "Create", "إضافة مستند أو سجل جديد.", PermissionLevel.Manage),
        new(PermissionOperation.Edit, "تعديل", "Edit", "تغيير مستند أو سجل موجود.", PermissionLevel.Manage),
        new(PermissionOperation.Delete, "حذف / إلغاء", "Delete", "حذف أو إلغاء مستند أو سجل موجود.", PermissionLevel.Admin),
        new(PermissionOperation.Post, "ترحيل / اعتماد", "Post", "اعتماد المستند وترحيله إلى الحسابات أو المخزون.", PermissionLevel.Manage),
        new(PermissionOperation.Use, "استخدام", "Use", "السماح باستخدام هذه الخاصية. تظهر للخصائص التي هي مسموحة أو غير مسموحة فقط، مثل خصائص نقطة البيع.", PermissionLevel.Manage)
    };

    // Compatibility: what an old None/View/Manage/Admin level grants when no explicit row exists.
    public static bool IsImpliedBy(PermissionLevel level, PermissionOperation operation)
    {
        var info = All.FirstOrDefault(x => x.Operation == operation);
        return info != null && level != PermissionLevel.None && level >= info.LegacyLevel;
    }

    private static readonly PermissionOperation[] ReportOperations =
        { PermissionOperation.View, PermissionOperation.Print, PermissionOperation.Export };
    private static readonly PermissionOperation[] FeatureOperations = { PermissionOperation.Use };
    private static readonly PermissionOperation[] DocumentOperations =
        All.Select(x => x.Operation).Where(x => x != PermissionOperation.Use).ToArray();
    private static readonly PermissionOperation[] AllOperations =
        DocumentOperations.Where(x => x != PermissionOperation.ViewAll).ToArray();
    private static readonly PermissionOperation[] ViewOnlyOperations = { PermissionOperation.View };
    private static readonly HashSet<string> DocumentAreas = new(StringComparer.OrdinalIgnoreCase)
    {
        "Sales.SalesInvoices", "Purchasing.PurchaseInvoices", "Purchasing.PurchaseOrders", "Purchasing.PurchaseRequests"
    };

    // Point-of-sale features are simply allowed or not; report areas (and each single report) can only be viewed,
    // printed and exported; cost visibility is a single "view" tick; only document areas can be limited to the user's own documents.
    public static IReadOnlyList<PermissionOperation> ApplicableTo(string areaKey)
        => areaKey.StartsWith("Sales.PointOfSale", StringComparison.OrdinalIgnoreCase) ? FeatureOperations
            : areaKey.EndsWith("Reports", StringComparison.OrdinalIgnoreCase)
                || areaKey.Contains("Reports.", StringComparison.OrdinalIgnoreCase) ? ReportOperations
            : areaKey.EndsWith(".Cost", StringComparison.OrdinalIgnoreCase) ? ViewOnlyOperations
            : DocumentAreas.Contains(areaKey) ? DocumentOperations
            : AllOperations;

    // The legacy level that matches a set of granted operations (the highest one needed).
    public static PermissionLevel LevelFor(IEnumerable<PermissionOperation> granted)
    {
        var level = PermissionLevel.None;
        foreach (var operation in granted)
        {
            var info = All.FirstOrDefault(x => x.Operation == operation);
            if (info != null && info.LegacyLevel > level) level = info.LegacyLevel;
        }
        return level;
    }
}
