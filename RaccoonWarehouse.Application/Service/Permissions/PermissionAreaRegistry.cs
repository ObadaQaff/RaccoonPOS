using RaccoonWarehouse.Domain.Permissions;

namespace RaccoonWarehouse.Application.Service.Permissions;

public static class PermissionAreaRegistry
{
    public static IReadOnlyList<PermissionArea> All { get; } = new[]
    {
        Category("Sales", "المبيعات", "Sales"),
        Child("Sales.PointOfSale", "نقطة البيع", "Point of Sale", "Sales"),
        Child("Sales.PointOfSale.Returns", "مرتجعات نقطة البيع", "Point of Sale Returns", "Sales.PointOfSale"),
        Child("Sales.PointOfSale.Exchanges", "استبدالات نقطة البيع", "Point of Sale Exchanges", "Sales.PointOfSale"),
        Child("Sales.PointOfSale.Discounts", "خصومات نقطة البيع", "Point of Sale Discounts", "Sales.PointOfSale"),
        Child("Sales.PointOfSale.CreditSales", "مبيعات الآجل", "Credit Sales", "Sales.PointOfSale"),
        Child("Sales.PointOfSale.HoldResume", "تعليق واستئناف الفواتير", "Hold and Resume Sales", "Sales.PointOfSale"),
        Child("Sales.PointOfSale.PaymentMethods", "طرق الدفع", "Payment Methods", "Sales.PointOfSale"),
        Child("Sales.PointOfSale.CashOperations", "عمليات المقبوضات والمدفوعات", "Cash Operations", "Sales.PointOfSale"),
        Child("Sales.PointOfSale.InsuranceSales", "مبيعات التأمين", "Insurance Sales", "Sales.PointOfSale"),
        Child("Sales.PointOfSale.RetailSales", "المبيعات النقدية", "Retail Sales", "Sales.PointOfSale"),
        Child("Sales.SalesInvoices", "فواتير المبيعات", "Sales Invoices", "Sales"),
        Child("Sales.SalesReports", "تقارير المبيعات", "Sales Reports", "Sales"),
        Child("Sales.SalesReports.Sales", "تقرير المبيعات", "Sales Report", "Sales.SalesReports"),
        Child("Sales.SalesReports.CreditSales", "تقرير مبيعات الآجل", "Credit Sales Report", "Sales.SalesReports"),
        Child("Sales.SalesReports.InvoiceProfit", "تحليل ربحية الفواتير", "Invoice Profitability", "Sales.SalesReports"),
        Child("Sales.SalesReports.ShiftSummary", RaccoonWarehouse.Domain.Settings.BusinessProfile.ApplyTerms("لوحة الصيادلة"), RaccoonWarehouse.Domain.Settings.BusinessProfile.ApplyTerms("Pharmacists Board"), "Sales.SalesReports"),
        Child("Sales.SalesReports.PaymentsReceipts", "تقرير المدفوعات والمقبوضات", "Payments and Receipts Report", "Sales.SalesReports"),
        Child("Sales.SalesReports.InvoicePaymentMethods", "تقرير طرق دفع الفواتير", "Invoice Payment Methods Report", "Sales.SalesReports"),

        Category("Inventory", "المخزون", "Inventory"),
        Child("Inventory.Products", "الأصناف", "Products", "Inventory"),
        Child("Inventory.Products.Cost", "عرض التكلفة والربح", "View Cost and Profit", "Inventory.Products"),
        Child("Inventory.StockOperations", "عمليات المخزون", "Stock Operations", "Inventory"),
        Child("Inventory.StockReports", "تقارير المخزون", "Stock Reports", "Inventory"),
        Child("Inventory.StockReports.PriceList", "قائمة الأسعار", "Price List", "Inventory.StockReports"),
        Child("Inventory.StockReports.ItemCostDetails", "تفاصيل تكلفة الأصناف", "Item Cost Details", "Inventory.StockReports"),
        Child("Inventory.StockReports.ProductProfit", "أرباح الأصناف", "Product Profit", "Inventory.StockReports"),
        Child("Inventory.StockReports.InactiveProducts", "اصناف لم تتحرك منذ مدة", "Inactive Products", "Inventory.StockReports"),
        Child("Inventory.StockReports.Balances", "تقرير الجرد", "Inventory Report", "Inventory.StockReports"),
        Child("Inventory.StockReports.StockMovements", "تفصيل حركة المخزون", "Stock Movements", "Inventory.StockReports"),
        Child("Inventory.StockReports.BalanceByDate", "أرصدة المخزون بتاريخ", "Stock Balance by Date", "Inventory.StockReports"),
        Child("Inventory.StockReports.MovementSummary", "ملخص حركة الأصناف", "Inventory Movement Summary", "Inventory.StockReports"),
        Child("Inventory.StockReports.LowStock", "بضائع تحت الحد الأدنى", "Below Minimum Stock", "Inventory.StockReports"),
        Child("Inventory.StockReports.ExpiringStock", "الأصناف المنتهية والقريبة من الانتهاء", "Expired and Near-Expiry Stock", "Inventory.StockReports"),
        Child("Inventory.StockReports.MaterialMovements", "التسويات المخزنية", "Material Movements", "Inventory.StockReports"),
        Child("Inventory.StockReports.ProductSalesAverage", "متوسط مبيعات الأصناف", "Product Sales Average", "Inventory.StockReports"),
        Child("Inventory.Warehouses", "المستودعات", "Warehouses", "Inventory"),
        Child("Inventory.Categories", "الفئات والعلامات التجارية", "Categories and Brands", "Inventory"),
        Child("Inventory.StockAdjustments", "تسويات المخزون", "Stock Adjustments", "Inventory"),

        Category("Purchasing", "المشتريات", "Purchasing"),
        Child("Purchasing.PurchaseInvoices", "فواتير المشتريات", "Purchase Invoices", "Purchasing"),
        Child("Purchasing.PurchaseOrders", "أوامر الشراء", "Purchase Orders", "Purchasing"),
        Child("Purchasing.PurchaseRequests", "طلبات الشراء", "Purchase Requests", "Purchasing"),
        Child("Purchasing.Suppliers", "الموردون", "Suppliers", "Purchasing"),
        Child("Purchasing.PurchaseReports", "تقارير المشتريات", "Purchase Reports", "Purchasing"),
        Child("Purchasing.PurchaseReports.Purchase", "تقرير المشتريات", "Purchase Report", "Purchasing.PurchaseReports"),

        Category("Accounting", "المحاسبة", "Accounting"),
        Child("Accounting.ChartOfAccounts", "شجرة الحسابات", "Chart of Accounts", "Accounting"),
        Child("Accounting.FinancialTransactions", "العمليات المالية", "Financial Transactions", "Accounting"),
        Child("Accounting.Receipts", "سندات القبض", "Receipts", "Accounting"),
        Child("Accounting.Payments", "سندات الصرف", "Payments", "Accounting"),
        Child("Accounting.FinancialReports", "التقارير المالية", "Financial Reports", "Accounting"),
        Child("Accounting.FinancialReports.TrialBalance", "ميزان المراجعة", "Trial Balance", "Accounting.FinancialReports"),
        Child("Accounting.FinancialReports.GeneralLedger", "دفتر الأستاذ", "General Ledger", "Accounting.FinancialReports"),
        Child("Accounting.FinancialReports.BalanceSheet", "الميزانية العمومية", "Balance Sheet", "Accounting.FinancialReports"),
        Child("Accounting.FinancialReports.CustomerDebts", "ذمم العملاء", "Customer Debts", "Accounting.FinancialReports"),
        Child("Accounting.FinancialReports.SupplierPayables", "ذمم الموردين", "Supplier Payables", "Accounting.FinancialReports"),
        Child("Accounting.FinancialReports.PartyBalances", "أرصدة العملاء والموردين", "Customer and Supplier Balances", "Accounting.FinancialReports"),
        Child("Accounting.FinancialReports.Aging", "أعمار الذمم", "Receivables & Payables Aging", "Accounting.FinancialReports"),
        Child("Accounting.FinancialReports.VatReport", "تقرير ضريبة المبيعات", "Sales Tax Report", "Accounting.FinancialReports"),
        Child("Accounting.FinancialReports.CostCenterProfit", "الأرباح حسب مركز التكلفة", "Profit by Cost Center", "Accounting.FinancialReports"),

        Category("Customers", "العملاء", "Customers"),
        Child("Customers.CustomerProfiles", "بيانات العملاء", "Customer Profiles", "Customers"),
        Child("Customers.CustomerRequests", "طلبات العملاء", "Customer Requests", "Customers"),
        Child("Customers.LostCustomers", "العملاء المفقودون", "Lost Customers", "Customers"),

        Category("Insurance", "التأمين", "Insurance"),
        Child("Insurance.Management", "إدارة التأمين", "Insurance Management", "Insurance"),

        Category("Employees", "الموظفون", "Employees", true, "Employees"),
        Child("Employees.EmployeeProfiles", "ملفات الموظفين", "Employee Profiles", "Employees", true, "Employees"),
        Child("Employees.ShiftManagement", "إدارة الورديات", "Shift Management", "Employees", true, "Employees"),

        Category("GoalsTasks", "الأهداف والمهام", "Goals & Tasks", true, "GoalsTasks"),
        Child("GoalsTasks.Goals", "الأهداف", "Goals", "GoalsTasks", true, "GoalsTasks"),
        Child("GoalsTasks.TeamTasks", "مهام الفريق", "Team Tasks", "GoalsTasks", true, "GoalsTasks"),
        Child("GoalsTasks.MyTasks", "مهامي", "My Tasks", "GoalsTasks", true, "GoalsTasks"),

        Category("HR", "الموارد البشرية", "Human Resources", true, "HR"),
        Child("HR.Attendance", "الحضور والانصراف", "Attendance", "HR", true, "HR"),
        Child("HR.Leaves", "الإجازات والغياب", "Leaves and Absences", "HR", true, "HR"),
        Child("HR.Payroll", "الرواتب", "Payroll", "HR", true, "HR"),
        Child("HR.HRReports", "تقارير الموارد البشرية", "HR Reports", "HR", true, "HR"),
        Child("HR.HRReports.Attendance", "تقرير الحضور والانصراف", "Attendance Report", "HR.HRReports", true, "HR"),
        Child("HR.HRReports.Absence", "ملخص الغياب والتأخير", "Absence & Tardiness Summary", "HR.HRReports", true, "HR"),
        Child("HR.HRReports.Leaves", "تقرير الإجازات", "Leave Report", "HR.HRReports", true, "HR"),
        Child("HR.HRReports.Sessions", "الجلسات حسب الموظف", "Sessions by Employee", "HR.HRReports", true, "HR"),
        Child("HR.Reports", "تقارير HR التفصيلية", "Detailed HR Reports", "HR", true, "HR"),

        Category("Users", "المستخدمون", "Users"),
        Child("Users.UserManagement", "إدارة المستخدمين", "User Management", "Users"),
        Child("Users.AccountRoles", "أدوار حسابات المستخدمين", "User Account Roles", "Users"),
        Child("Users.Delegates", "المندوبون والموزعون", "Delegates and Distributors", "Users"),
        Category("Settings", "إعدادات النظام", "System Settings"),
        Child("Settings.ModuleManagement", "إدارة الوحدات", "Module Management", "Settings"),
        Child("Settings.SystemConfiguration", "إعدادات النظام", "System Configuration", "Settings"),
        Child("Settings.AuditLogs", "سجل التدقيق", "Audit Logs", "Settings"),
        Child("Settings.PermissionManagement", "إدارة الصلاحيات", "Permission Management", "Settings"),
        Child("Settings.PrintPreviewEditing", "تعديل القيم في معاينة الطباعة", "Edit values in print preview", "Settings"),
        Child("Settings.Announcements", "إدارة الإعلانات", "Announcements Management", "Settings"),

        // Legacy keys remain recognized so existing database rows are not invalidated.
        Legacy("POS", "نقطة البيع", "Point of Sale"),
        Legacy("Products", "الأصناف", "Products"),
        Legacy("Inventory", "المخزون", "Inventory"),
        Legacy("Purchasing", "المشتريات", "Purchasing"),
        Legacy("Customers", "العملاء", "Customers"),
        Legacy("Suppliers", "الموردون", "Suppliers"),
        Legacy("Accounting", "المحاسبة", "Accounting"),
        Legacy("Reports", "التقارير", "Reports"),
        Legacy("Employees", "الموظفون", "Employees", true, "Employees"),
        Legacy("Shifts", "الورديات", "Shift Management", true, "Employees"),
        Legacy("HR", "الموارد البشرية", "Human Resources", true, "HR"),
        Legacy("Settings", "إعدادات النظام", "System Settings"),
        Legacy("Modules", "إدارة الوحدات", "Module Management"),
        Legacy("Users", "المستخدمون", "Users"),
        Legacy("Permissions", "مجموعات الصلاحيات", "Permission Groups")
    };

    public static IReadOnlyList<PermissionArea> DisplayAreas { get; } = All.Where(x => !x.IsLegacy).ToArray();

    public static bool IsKnown(string key) => All.Any(x => string.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase));
    public static PermissionArea? Find(string key) => All.FirstOrDefault(x => string.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase));

    public static string? AreaForModule(string moduleKey) => moduleKey switch
    {
        "Sales" => "Sales",
        "PurchaseOrders" => "Purchasing",
        "Warehouses" or "Categories" or "Brands" or "Products" => "Inventory",
        "Users" => "Users",
        "Delegates" => "Users.Delegates",
        "Settings" => "Settings",
        "Accounting" => "Accounting",
        "Customers" => "Customers",
        "Insurance" => "Insurance",
        "Employees" => "Employees",
        "GoalsTasks" => "GoalsTasks",
        "HR" => "HR",
        _ => null
    };

    public static string? AreaForAction(string actionKey) => actionKey switch
    {
        "Products.Create" or "Products.List" or "Units.Create" or "Units.List" => "Inventory.Products",
        "Products.PriceList" => "Inventory.StockReports.PriceList",
        "Products.ItemCostDetails" => "Inventory.StockReports.ItemCostDetails",
        // Stock valuation shows cost figures, so it follows the cost permission (the assistant's guard
        // already uses this area for it). Without an area the reports page hid the report from everyone.
        "stock-valuation" => "Inventory.Products.Cost",
        "Products.ProfitReport" => "Inventory.StockReports.ProductProfit",
        "Products.InactiveReport" => "Inventory.StockReports.InactiveProducts",
        "Stocks.BalancesReport" => "Inventory.StockReports.Balances",
        "Stocks.StockMovementsReport" => "Inventory.StockReports.StockMovements",
        "Stocks.StockBalanceByDateReport" => "Inventory.StockReports.BalanceByDate",
        "Stocks.InventoryMovementSummary" => "Inventory.StockReports.MovementSummary",
        "Stocks.LowStockReport" or "below-min-stock" => "Inventory.StockReports.LowStock",
        "Stocks.ExpiringStockReport" => "Inventory.StockReports.ExpiringStock",
        "Stocks.MaterialMovementsReport" => "Inventory.StockReports.MaterialMovements",
        "product-sales-average" => "Inventory.StockReports.ProductSalesAverage",
        "Categories.Create" or "Categories.List" or "SubCategories.Create" or "SubCategories.List" or "Brands.Create" or "Brands.List" => "Inventory.Categories",
        "Warehouses.Create" or "Warehouses.List" or "Stocks.Lots" => "Inventory.Warehouses",
        "Stocks.In" or "Stocks.Out" or "Stocks.Adjustment" => "Inventory.StockOperations",
        "Invoices.Purchase" or "Invoices.PurchaseReturn" => "Purchasing.PurchaseInvoices",
        "PurchaseOrders.Create" or "PurchaseOrders.List" => "Purchasing.PurchaseOrders",
        "PurchaseRequests.List" or "PurchaseControl.Dashboard" or "PurchaseControl.List" or "GoodsReceipts.List" => "Purchasing.PurchaseRequests",
        "Suppliers.Create" or "Suppliers.List" or "Customers.CreateSupplier" => "Purchasing.Suppliers",
        "Reports.Purchase" or "purchase-report" => "Purchasing.PurchaseReports.Purchase",
        "Vouchers.Receipt" => "Accounting.Receipts",
        "Vouchers.Payment" => "Accounting.Payments",
        "Accounting.Accounts" or "Accounting.JournalEntries" or "Accounting.CostCenters" => "Accounting.ChartOfAccounts",
        "Accounting.JournalEntry.Create" or "Accounting.OpeningBalances" or "Accounting.Operations" or "Accounting.Checks" or "Accounting.FiscalYears" or "Accounting.BankReconciliation" => "Accounting.FinancialTransactions",
        "Accounting.TrialBalance" => "Accounting.FinancialReports.TrialBalance",
        "Accounting.GeneralLedger" => "Accounting.FinancialReports.GeneralLedger",
        "Accounting.BalanceSheet" => "Accounting.FinancialReports.BalanceSheet",
        "Accounting.CustomerDebts" => "Accounting.FinancialReports.CustomerDebts",
        "Accounting.SupplierPayables" => "Accounting.FinancialReports.SupplierPayables",
        "Accounting.PartyBalances" => "Accounting.FinancialReports.PartyBalances",
        "Accounting.Aging" => "Accounting.FinancialReports.Aging",
        "Accounting.VatReport" => "Accounting.FinancialReports.VatReport",
        "Accounting.CostCenterProfit" => "Accounting.FinancialReports.CostCenterProfit",
        "Invoices.Sales" or "Invoices.SalesReturn" => "Sales.SalesInvoices",
        "POS.Returns" => "Sales.PointOfSale.Returns",
        "POS.Exchanges" => "Sales.PointOfSale.Exchanges",
        "POS.Discounts" => "Sales.PointOfSale.Discounts",
        "POS.CreditSales" => "Sales.PointOfSale.CreditSales",
        "POS.HoldResume" => "Sales.PointOfSale.HoldResume",
        "POS.PaymentMethods" => "Sales.PointOfSale.PaymentMethods",
        "POS.CashOperations" => "Sales.PointOfSale.CashOperations",
        "POS.InsuranceSales" => "Sales.PointOfSale.InsuranceSales",
        "POS.RetailSales" => "Sales.PointOfSale.RetailSales",
        "Reports.Sales" => "Sales.SalesReports.Sales",
        "Reports.CreditSales" => "Sales.SalesReports.CreditSales",
        "Reports.InvoiceProfit" => "Sales.SalesReports.InvoiceProfit",
        "Reports.ShiftSummary" => "Sales.SalesReports.ShiftSummary",
        "Reports.PaymentsReceipts" => "Sales.SalesReports.PaymentsReceipts",
        "Reports.InvoicePaymentMethods" => "Sales.SalesReports.InvoicePaymentMethods",
        "Customers.Create" or "Customers.List" => "Customers.CustomerProfiles",
        "CustomerRequests.List" or "customer-requests-report" => "Customers.CustomerRequests",
        "LostCustomers.List" or "lost-customers-report" => "Customers.LostCustomers",
        "Insurance.Claims" or "Insurance.Companies" or "Insurance.Settlements" or "Insurance.Setup" or "Insurance.Reports.Sales" or "Insurance.Reports.Companies" or "Insurance.Reports.Aging" or "Insurance.Reports.Rejections" or "Insurance.Reports.Payments" => "Insurance.Management",
        "Orders.Import" => "Sales.SalesInvoices",
        "Users.Create" or "Users.List" => "Users.UserManagement",
        "Delegates.List" or "Delegates.Customers" or "Delegates.Regions" or "Delegates.Profiles"
            or "Delegates.Orders" or "Delegates.Collections" or "Delegates.Returns" or "Delegates.Van" or "Delegates.Board" or "Delegates.Performance" or "Delegates.VisitsReport" or "Delegates.SalesReport" => "Users.Delegates",
        "Settings.Delegates" => "Settings.SystemConfiguration",
        "Settings.Permissions" => "Settings.PermissionManagement",
        "Settings.Employees" or "Settings.Hr" or "Settings.Accounting" or "Accounting.Settings" or "Settings.InventoryCosting" or "Settings.RefundCode" or "Settings.DocumentBranding" or "Settings.DashboardAppearance" or "Settings.JoFotara" or "Settings.PosRowColors" or "Settings.Language" or "Settings.Notifications" => "Settings.SystemConfiguration",
        "Settings.AuditLogs" => "Settings.AuditLogs",
        "Settings.SwitchDatabase" or "Settings.BusinessProfile" or "Settings.Warehouses" => "Settings.ModuleManagement",
        "GoalsTasks.Goals" => "GoalsTasks.Goals",
        "GoalsTasks.TeamTasks" => "GoalsTasks.TeamTasks",
        "GoalsTasks.MyTasks" => "GoalsTasks.MyTasks",
        "Settings.GoalsTasks" => "Settings.ModuleManagement",
        "Employees.List" => "Employees.EmployeeProfiles",
        "Employees.Shifts" => "Employees.ShiftManagement",
        "HR.Dashboard" => "HR.HRReports",
        "Reports.HR.Attendance" => "HR.HRReports.Attendance",
        "Reports.HR.Absence" => "HR.HRReports.Absence",
        "Reports.HR.Leaves" => "HR.HRReports.Leaves",
        "Reports.HR.Sessions" => "HR.HRReports.Sessions",
        "HR.Attendance" or "HR.Leaves" or "HR.Payroll" or "HR.Reports" => "HR",
        _ => null
    };

    private static PermissionArea Category(string key, string ar, string en, bool moduleBound = false, string? moduleKey = null)
        => new(key, ar, en, moduleBound, moduleKey);

    private static PermissionArea Child(string key, string ar, string en, string parent, bool moduleBound = false, string? moduleKey = null)
        => new(key, ar, en, moduleBound, moduleKey, parent);

    private static PermissionArea Legacy(string key, string ar, string en, bool moduleBound = false, string? moduleKey = null)
        => new(key, ar, en, moduleBound, moduleKey, null, true);
}
