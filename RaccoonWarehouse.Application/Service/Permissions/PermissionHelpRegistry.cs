using RaccoonWarehouse.Domain.Enums;

namespace RaccoonWarehouse.Application.Service.Permissions;

public sealed record PermissionRoleInfo(PermissionLevel Level, string ArabicName, string EnglishName, string ArabicHelp)
{
    public string DisplayName => $"{ArabicName} / {EnglishName}";
}

public static class PermissionHelpRegistry
{
    public static IReadOnlyList<PermissionRoleInfo> Roles { get; } = new PermissionRoleInfo[]
    {
        new(PermissionLevel.None, "بدون وصول", "No access", "القسم لا يظهر لهذا المستخدم إطلاقًا."),
        new(PermissionLevel.View, "قراءة فقط", "Read only", "يفتح القوائم والتقارير ويطبعها ويصدّرها، بدون إضافة أو تعديل."),
        new(PermissionLevel.Manage, "موظف", "Staff", "العمل اليومي: إنشاء المستندات وتعديلها. العمليات الحساسة (مثل السندات والمرتجعات والتسويات) تحتاج «مسؤول القسم»."),
        new(PermissionLevel.Admin, "مسؤول القسم", "Section manager", "كل عمليات القسم، بما فيها الحذف والاعتماد والعمليات الحساسة.")
    };

    private static readonly Dictionary<string, string> Help = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Sales"] = "نقطة البيع وفواتير المبيعات وتقاريرها.",
        ["Sales.PointOfSale"] = "فتح شاشة نقطة البيع والبيع منها.",
        ["Sales.PointOfSale.Returns"] = "عمل مرتجع من نقطة البيع.",
        ["Sales.PointOfSale.Exchanges"] = "استبدال صنف بصنف من نقطة البيع.",
        ["Sales.PointOfSale.Discounts"] = "إعطاء خصم في نقطة البيع.",
        ["Sales.PointOfSale.CreditSales"] = "البيع الآجل (على الحساب) من نقطة البيع.",
        ["Sales.PointOfSale.HoldResume"] = "تعليق فاتورة مفتوحة واستئنافها لاحقًا.",
        ["Sales.PointOfSale.PaymentMethods"] = "استخدام طرق الدفع المختلفة عند البيع.",
        ["Sales.PointOfSale.CashOperations"] = "تسجيل مقبوضات ومدفوعات نقدية من نقطة البيع.",
        ["Sales.PointOfSale.InsuranceSales"] = "البيع لعملاء التأمين من نقطة البيع.",
        ["Sales.PointOfSale.RetailSales"] = "البيع النقدي العادي من نقطة البيع.",
        ["Sales.SalesInvoices"] = "فواتير المبيعات، مرتجعات المبيعات، واستيراد الطلبات.",
        ["Sales.SalesReports"] = "تقارير المبيعات، البيع الآجل، ربح الفواتير، ملخص الورديات، المقبوضات والمدفوعات، وطرق الدفع.",

        ["Inventory"] = "الأصناف والمستودعات وحركات المخزون وتقاريره.",
        ["Inventory.Products"] = "بطاقات الأصناف والوحدات.",
        ["Inventory.Products.Cost"] = "إظهار سعر الشراء والتكلفة وقيمة المخزون في قائمة الأصناف وتقرير الجرد وقائمة الأسعار ونقطة البيع. أزل العلامة لإخفائها.",
        ["Inventory.StockOperations"] = "إدخال المخزون وإخراجه وتسويته.",
        ["Inventory.StockReports"] = "أرصدة وحركات المخزون، قائمة الأسعار، تكلفة وربح الأصناف، النواقص، والأصناف القريبة من الانتهاء.",
        ["Inventory.Warehouses"] = "المستودعات وتشغيلات الأصناف (Lots).",
        ["Inventory.Categories"] = "الفئات والفئات الفرعية والعلامات التجارية.",
        ["Inventory.StockAdjustments"] = "تسويات المخزون.",

        ["Purchasing"] = "فواتير وأوامر وطلبات الشراء والموردون.",
        ["Purchasing.PurchaseInvoices"] = "فواتير المشتريات ومرتجعات المشتريات.",
        ["Purchasing.PurchaseOrders"] = "أوامر الشراء.",
        ["Purchasing.PurchaseRequests"] = "طلبات الشراء، لوحة متابعة المشتريات، وسندات استلام البضاعة.",
        ["Purchasing.Suppliers"] = "بيانات الموردين.",
        ["Purchasing.PurchaseReports"] = "تقرير المشتريات.",

        ["Accounting"] = "الحسابات والقيود والسندات والتقارير المالية.",
        ["Accounting.ChartOfAccounts"] = "شجرة الحسابات، عرض القيود اليومية، ومراكز التكلفة.",
        ["Accounting.FinancialTransactions"] = "إنشاء القيود، الأرصدة الافتتاحية، الشيكات، السنوات المالية، والتسوية البنكية.",
        ["Accounting.Receipts"] = "سندات القبض.",
        ["Accounting.Payments"] = "سندات الصرف.",
        ["Accounting.FinancialReports"] = "ميزان المراجعة، دفتر الأستاذ، الميزانية، ذمم العملاء والموردين، أعمار الديون، وتقرير الضريبة.",

        ["Customers"] = "بيانات العملاء وطلباتهم.",
        ["Customers.CustomerProfiles"] = "بطاقات العملاء.",
        ["Customers.CustomerRequests"] = "طلبات العملاء وتقريرها.",
        ["Customers.LostCustomers"] = "قائمة العملاء المفقودين وتقريرها.",

        ["Insurance"] = "شركات التأمين والمطالبات والتسويات.",
        ["Insurance.Management"] = "شركات التأمين، المطالبات، التسويات، وإعدادات التأمين.",

        ["Employees"] = "ملفات الموظفين والورديات.",
        ["Employees.EmployeeProfiles"] = "ملفات الموظفين وبياناتهم.",
        ["Employees.ShiftManagement"] = "تعريف الورديات وتوزيع الموظفين عليها.",

        ["GoalsTasks"] = "الأهداف والمهام. كل جزء منها يُمنح بشكل مستقل.",
        ["GoalsTasks.Goals"] = "أهداف الفريق ومتابعة التقدم فيها.",
        ["GoalsTasks.TeamTasks"] = "رؤية مهام كل الفريق وتوزيعها.",
        ["GoalsTasks.MyTasks"] = "رؤية المستخدم لمهامه هو وتحديث حالتها.",

        ["HR"] = "الحضور والإجازات والرواتب وتقاريرها.",
        ["HR.Attendance"] = "سجلات الحضور والانصراف.",
        ["HR.Leaves"] = "طلبات الإجازات والغياب وأرصدتها.",
        ["HR.Payroll"] = "الرواتب.",
        ["HR.HRReports"] = "لوحة الموارد البشرية وتقارير الحضور والغياب والإجازات.",
        ["HR.Reports"] = "تقارير الموارد البشرية التفصيلية.",

        ["Users"] = "حسابات المستخدمين والمندوبون.",
        ["Users.UserManagement"] = "إنشاء حسابات المستخدمين وتعديلها.",
        ["Users.AccountRoles"] = "تغيير دور حساب المستخدم من ملف الموظف.",
        ["Users.Delegates"] = "المندوبون والموزعون: العملاء، المناطق، الطلبات، التحصيل، والأداء.",

        ["Settings"] = "إعدادات النظام والصلاحيات وسجل التدقيق.",
        ["Settings.ModuleManagement"] = "تفعيل الوحدات وإيقافها وتبديل قاعدة البيانات.",
        ["Settings.SystemConfiguration"] = "إعدادات المحاسبة، التكلفة، الفوترة الإلكترونية، شكل المستندات، اللغة، والإشعارات.",
        ["Settings.AuditLogs"] = "سجل التدقيق: من عمل ماذا ومتى.",
        ["Settings.PermissionManagement"] = "هذه الشاشة: مجموعات الصلاحيات وأعضاؤها.",
        ["Settings.Announcements"] = "نشر الإعلانات للموظفين وتعديلها وحذفها ومتابعة من قرأها. قراءة الإعلانات نفسها متاحة للجميع بدون صلاحية."
    };

    public static string AreaHelp(string areaKey)
    {
        if (Help.TryGetValue(areaKey, out var text)) return text;
        // Individual reports: one generic sentence instead of an entry per report.
        var area = PermissionAreaRegistry.Find(areaKey);
        return area != null && areaKey.Contains("Reports.", StringComparison.OrdinalIgnoreCase)
            ? $"فتح تقرير «{area.ArabicName}» وطباعته وتصديره. أزل العلامة لإخفاء هذا التقرير فقط."
            : string.Empty;
    }
}
