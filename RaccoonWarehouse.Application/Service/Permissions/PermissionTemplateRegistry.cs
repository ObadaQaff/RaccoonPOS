using RaccoonWarehouse.Domain.Enums;

namespace RaccoonWarehouse.Application.Service.Permissions;

// Sections: role per section (missing = no access). Screens: exceptions inside a section;
// an exception on a screen also applies to the screens nested under it.
public sealed record PermissionTemplate(
    string ArabicName,
    string EnglishName,
    string ArabicHelp,
    IReadOnlyDictionary<string, PermissionLevel> Sections,
    IReadOnlyDictionary<string, PermissionLevel> Screens)
{
    public string DisplayName => $"{ArabicName} / {EnglishName}";
}

public static class PermissionTemplateRegistry
{
    private const PermissionLevel None = PermissionLevel.None;
    private const PermissionLevel View = PermissionLevel.View;
    private const PermissionLevel Manage = PermissionLevel.Manage;
    private const PermissionLevel Admin = PermissionLevel.Admin;

    public static IReadOnlyList<PermissionTemplate> All { get; } = new PermissionTemplate[]
    {
        new("كاشير", "Cashier",
            "يبيع من نقطة البيع بكل خصائصها، يضيف العملاء وطلباتهم، ويرى مهامه. لا يرى الفواتير السابقة ولا التقارير.",
            Map(("Sales", Manage), ("Customers", Manage), ("GoalsTasks", View)),
            Map(("Sales.SalesInvoices", None), ("Sales.SalesReports", None), ("Customers.LostCustomers", None),
                ("GoalsTasks.Goals", None), ("GoalsTasks.TeamTasks", None), ("GoalsTasks.MyTasks", Manage))),

        new("محاسب", "Accountant",
            "كل عمليات المحاسبة بما فيها السندات والقيود، ويطّلع على فواتير وتقارير المبيعات والمشتريات والمخزون والعملاء بدون تعديل. لا يفتح نقطة البيع.",
            Map(("Accounting", Admin), ("Sales", View), ("Purchasing", View), ("Inventory", View), ("Customers", View)),
            Map(("Sales.PointOfSale", None))),

        new("أمين مستودع", "Storekeeper",
            "يدير الأصناف والمستودعات وإدخال وإخراج المخزون، ينشئ طلبات الشراء ويستلم البضاعة، ويطّلع على أوامر الشراء والموردين. تسوية المخزون تحتاج «مسؤول القسم».",
            Map(("Inventory", Manage), ("Purchasing", View)),
            Map(("Purchasing.PurchaseRequests", Manage), ("Purchasing.PurchaseInvoices", None), ("Purchasing.PurchaseReports", None))),

        new("موظف مشتريات", "Purchasing officer",
            "ينشئ طلبات وأوامر وفواتير الشراء ويدير الموردين، ويطّلع على الأصناف والمخزون بدون تعديل.",
            Map(("Purchasing", Manage), ("Inventory", View)),
            Map()),

        new("مدير فرع", "Branch manager",
            "كل عمليات المبيعات والمخزون والمشتريات والعملاء والتأمين والمهام، يدير ملفات الموظفين والورديات، ويطّلع على المحاسبة والموارد البشرية. لا يصل إلى المستخدمين ولا إعدادات النظام.",
            Map(("Sales", Admin), ("Inventory", Admin), ("Purchasing", Admin), ("Customers", Admin), ("Insurance", Admin),
                ("GoalsTasks", Admin), ("Employees", Manage), ("Accounting", View), ("HR", View)),
            Map())
    };

    private static IReadOnlyDictionary<string, PermissionLevel> Map(params (string Key, PermissionLevel Level)[] items)
        => items.ToDictionary(x => x.Key, x => x.Level, StringComparer.OrdinalIgnoreCase);
}
