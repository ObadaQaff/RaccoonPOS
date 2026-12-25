using RaccoonWarehouse.Core.Permissions;
using RaccoonWarehouse.Domain.Enums;

namespace RaccoonWarehouse.Application.Service.Permissions;

public sealed class PermissionActionResolver : IPermissionActionResolver
{
    public string? GetArea(string actionKey) => PermissionAreaRegistry.AreaForAction(actionKey);

    public PermissionLevel GetRequiredLevel(string actionKey) => actionKey switch
    {
        "Settings.GoalsTasks" => PermissionLevel.Admin,
        "GoalsTasks.Goals" or "GoalsTasks.TeamTasks" or "GoalsTasks.MyTasks" => PermissionLevel.View,
        "Users.Create" or "Users.List" or "Settings.Permissions" or "Settings.SwitchDatabase" or "Settings.BusinessProfile" or "Settings.Warehouses" => PermissionLevel.Admin,
        "Vouchers.Receipt" or "Vouchers.Payment" or "Invoices.SalesReturn" or "Stocks.Adjustment" or "Accounting.JournalEntry.Create" or "Accounting.OpeningBalances" or "Accounting.Operations" or "Accounting.FiscalYears" => PermissionLevel.Admin,
        "Invoices.Sales" or "Invoices.Purchase" or "Products.List" or "Categories.List" or "SubCategories.List" or "Brands.List" or "Warehouses.List" or "Units.List" or "Stocks.Lots" or "PurchaseOrders.List" or "PurchaseRequests.List" or "GoodsReceipts.List" or "Reports.Purchase" or "Customers.List" or "CustomerRequests.List" or "LostCustomers.List" or "Insurance.Companies" or "Insurance.Claims" or "Insurance.Settlements" or "Insurance.Setup" or "Insurance.Reports.Sales" or "Insurance.Reports.Companies" or "Insurance.Reports.Aging" or "Insurance.Reports.Rejections" or "Insurance.Reports.Payments" or "Delegates.List" or "Delegates.Board" or "Delegates.Performance" or "Delegates.VisitsReport" or "Delegates.SalesReport" or "Employees.List" or "Employees.Shifts" or "HR.Dashboard" or "HR.Attendance" or "HR.Leaves" or "HR.Payroll" or "HR.Reports" or "Reports.HR.Attendance" or "Reports.HR.Absence" or "Reports.HR.Leaves" or "Reports.HR.Sessions" => PermissionLevel.View,
        "Products.PriceList" or "Products.ItemCostDetails" or "stock-valuation" or "Products.ProfitReport" or "Products.InactiveReport" or "Stocks.BalancesReport" or "Stocks.StockMovementsReport" or "Stocks.StockBalanceByDateReport" or "Stocks.InventoryMovementSummary" or "Stocks.LowStockReport" or "Stocks.ExpiringStockReport" or "Stocks.MaterialMovementsReport" or "below-min-stock" or "product-sales-average" or "customer-requests-report" or "lost-customers-report" or "purchase-report" or "Reports.Sales" or "Reports.CreditSales" or "Reports.InvoiceProfit" or "Reports.ShiftSummary" or "Reports.PaymentsReceipts" or "Reports.InvoicePaymentMethods" or "Accounting.TrialBalance" or "Accounting.GeneralLedger" or "Accounting.BalanceSheet" or "Accounting.CustomerDebts" or "Accounting.SupplierPayables" or "Accounting.PartyBalances" or "Accounting.Aging" or "Accounting.VatReport" or "Accounting.CostCenterProfit" or "Accounting.Accounts" or "Accounting.JournalEntries" or "Accounting.CostCenters" or "Accounting.Checks" or "Accounting.BankReconciliation" => PermissionLevel.View,
        _ => PermissionLevel.Manage
    };
}
