using RaccoonWarehouse.Application.Service.Permissions;
using RaccoonWarehouse.Core.Permissions;
using RaccoonWarehouse.Domain.Enums;

namespace RaccoonWarehouse.Application.Service.ChatAssistant;

// The assistant shows exactly what the sidebar would show: same areas, same levels.
public sealed class ChatAssistantPermissionGuard
{
    public const string CostArea = "Inventory.Products.Cost";

    // Report keys used by the help file -> the dashboard action they open (reverse of Dashboard.GetCanonicalReportKey).
    private static readonly IReadOnlyDictionary<string, string> CanonicalActions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["price-list"] = "Products.PriceList",
        ["item-cost-detail"] = "Products.ItemCostDetails",
        ["product-profit"] = "Products.ProfitReport",
        ["inactive-products"] = "Products.InactiveReport",
        ["current-stock"] = "Stocks.BalancesReport",
        ["stock-movements"] = "Stocks.StockMovementsReport",
        ["stock-balance-by-date"] = "Stocks.StockBalanceByDateReport",
        ["inventory-movement-summary"] = "Stocks.InventoryMovementSummary",
        ["expiring-stock"] = "Stocks.ExpiringStockReport",
        ["material-movements"] = "Stocks.MaterialMovementsReport",
        ["sales-report"] = "Reports.Sales",
        ["credit-sales"] = "Reports.CreditSales",
        ["invoices-profit"] = "Reports.InvoiceProfit",
        ["cashier-board"] = "Reports.ShiftSummary",
        ["cash-flow"] = "Reports.PaymentsReceipts",
        ["invoice-payment-methods"] = "Reports.InvoicePaymentMethods",
        ["accounting-operations"] = "Accounting.Operations"
    };

    // Keys the permission registry does not know; any one of the listed grants is enough.
    private static readonly IReadOnlyDictionary<string, (string Area, PermissionOperation Operation)[]> ExtraKeys =
        new Dictionary<string, (string, PermissionOperation)[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["pos"] = new[] { ("Sales.PointOfSale", PermissionOperation.Use) },
            ["invoice-search"] = new[] { ("Sales.SalesInvoices", PermissionOperation.View) },
            ["orders"] = new[] { ("Sales.SalesInvoices", PermissionOperation.View) },
            ["vouchers-search"] = new[] { ("Accounting.Receipts", PermissionOperation.View), ("Accounting.Payments", PermissionOperation.View) },
            ["discount-summary"] = new[] { ("Sales.SalesReports", PermissionOperation.View) },
            ["profit-loss"] = new[] { ("Accounting.FinancialReports", PermissionOperation.View) },
            ["stock-valuation"] = new[] { (CostArea, PermissionOperation.View) },
            ["stock-balances"] = new[] { ("Inventory.StockReports", PermissionOperation.View) },
            ["inactive-items"] = new[] { ("Inventory.StockReports", PermissionOperation.View) }
        };

    private readonly IPermissionService _permissions;
    private readonly IPermissionActionResolver _resolver;

    public ChatAssistantPermissionGuard(IPermissionService permissions, IPermissionActionResolver resolver)
    {
        _permissions = permissions;
        _resolver = resolver;
    }

    public bool CanOpen(string? actionKey)
    {
        if (string.IsNullOrWhiteSpace(actionKey)) return false;
        var key = CanonicalActions.TryGetValue(actionKey, out var mapped) ? mapped : actionKey;
        if (ExtraKeys.TryGetValue(key, out var grants))
            return grants.Any(grant => _permissions.Can(grant.Area, grant.Operation));

        var area = _resolver.GetArea(key);
        return area != null && _permissions.HasPermission(area, _resolver.GetRequiredLevel(key));
    }

    public bool CanView(string areaKey) => _permissions.Can(areaKey, PermissionOperation.View);

    public bool CanSeeCost => CanView(CostArea);

    // Oldest date the user may see in a report ("longest period" permission); null = no limit.
    public DateTime? ReportMinDate(string areaKey)
        => _permissions.GetLimit(areaKey, PermissionLimitRegistry.ReportMaxDays) is int days ? DateTime.Today.AddDays(-days) : null;
}
