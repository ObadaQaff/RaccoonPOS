using RaccoonWarehouse.Core.Modules;
using RaccoonWarehouse.Helpers.Localization;

namespace RaccoonWarehouse.Navigation.Modules
{
    public sealed class PurchaseOrdersDashboardModule : IModuleDefinitionProvider
    {
        public string ModuleKey => "PurchaseOrders";

        public Task<ModuleDefinition> GetDefinitionAsync()
        {
            return Task.FromResult(new ModuleDefinition(
                ModuleKey,
                UiText.T("أوامر الشراء", "Purchase Orders"),
                new[]
                {
                    new ModuleGroupDefinition(
                        UiText.T("المشتريات", "Purchasing"),
                        new[]
                        {
                            new ModuleActionDefinition("Invoices.PurchaseReturn", UiText.T("مرتجع المشتريات", "Purchase Return")),
                            new ModuleActionDefinition("PurchaseRequests.List", UiText.T("طلبات الشراء", "PR List")),
                            new ModuleActionDefinition("PurchaseOrders.Create", UiText.T("إنشاء أمر شراء", "Create PO")),
                            new ModuleActionDefinition("PurchaseOrders.List", UiText.T("أوامر الشراء والاعتماد", "PO List")),
                            new ModuleActionDefinition("GoodsReceipts.List", UiText.T("استلام البضاعة", "Goods Receipts")),
                            new ModuleActionDefinition("Invoices.Purchase", UiText.T("إنشاء فاتورة مشتريات", "Create PI")),
                            new ModuleActionDefinition("CustomerRequests.List", UiText.T("إدارة طلبات العملاء", "Customer Requests")),
                            new ModuleActionDefinition("LostCustomers.List", UiText.T("إدارة العملاء المفقودين", "Lost Customers"))
                        }),
                    new ModuleGroupDefinition(
                        UiText.T("التقارير", "Reports"),
                        new[]
                        {
                            new ModuleActionDefinition("Reports.Purchase", UiText.T("تقرير المشتريات", "Purchase Report")),
                            new ModuleActionDefinition("product-sales-average", UiText.T("متوسط مبيعات الأصناف", "Product Sales Average")),
                            new ModuleActionDefinition("below-min-stock", UiText.T("بضائع تحت الحد الأدنى", "Below minimum stock")),
                            new ModuleActionDefinition("customer-requests-report", UiText.T("تقرير طلبات العملاء", "Customer Requests"))
                            ,new ModuleActionDefinition("lost-customers-report", UiText.T("تقرير العملاء المفقودين", "Lost Customers Report"))
                            // Shown in the employee purchasing launcher only (the manager dashboard lists them in its Reports tab).
                            // Each one still needs its own report permission.
                            ,new ModuleActionDefinition("Reports.Sales", UiText.T("تقرير المبيعات", "Sales Report"))
                            ,new ModuleActionDefinition("Stocks.StockMovementsReport", UiText.T("تفصيل حركة المخزون", "Stock Movements"))
                            ,new ModuleActionDefinition("Stocks.InventoryMovementSummary", UiText.T("ملخص حركة الأصناف", "Inventory Movement Summary"))
                            ,new ModuleActionDefinition("Products.ProfitReport", UiText.T("أرباح الأصناف", "Product Profit"))
                        })
                }));
        }
    }
}
