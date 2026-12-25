using RaccoonWarehouse.Accounting;
using RaccoonWarehouse.Application.Service.Settings;
using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Brands;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Delegates;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Navigation;
using RaccoonWarehouse.Settings;
using RaccoonWarehouse.Employees;
using RaccoonWarehouse.Permissions;
using RaccoonWarehouse.Units;
using RaccoonWarehouse.Warehouses;
using System.Windows;

namespace RaccoonWarehouse.Navigation.Modules
{
    public sealed class WarehousesDashboardActionHandler : IDashboardActionHandler
    {
        public bool CanHandle(string actionKey) => actionKey is "Warehouses.Create" or "Warehouses.List";

        public Task ExecuteAsync(string actionKey, DashboardActionContext context)
        {
            switch (actionKey)
            {
                case "Warehouses.Create":
                    WindowManager.Show<CreateWarehouse>();
                    break;
                case "Warehouses.List":
                    WindowManager.Show<WarehousesTable>();
                    break;
            }

            return Task.CompletedTask;
        }
    }

    public sealed class BrandsDashboardActionHandler : IDashboardActionHandler
    {
        public bool CanHandle(string actionKey) => actionKey is "Brands.Create" or "Brands.List";

        public Task ExecuteAsync(string actionKey, DashboardActionContext context)
        {
            switch (actionKey)
            {
                case "Brands.Create":
                    WindowManager.Show<CreateBrand>(WindowSizeType.MediumRectangle);
                    break;
                case "Brands.List":
                    WindowManager.Show<BrandsTable>(WindowSizeType.MediumRectangle);
                    break;
            }

            return Task.CompletedTask;
        }
    }

    public sealed class SettingsDashboardActionHandler : IDashboardActionHandler
    {
        public SettingsDashboardActionHandler(
            IUserSession userSession)
        {
            }

        public bool CanHandle(string actionKey)
        {
            return actionKey is
                "Units.Create" or
                "Units.List" or
                "Settings.AuditLogs" or
                "Settings.Delegates" or
                "Settings.Accounting" or
                "Accounting.Settings" or
                "Settings.Employees" or
                "Settings.Hr" or
                "Settings.Permissions" or
                "Settings.Language" or
                "Settings.Notifications" or
                "Settings.InventoryCosting" or
                "Settings.RefundCode" or
                "Settings.DocumentBranding" or
                "Settings.DashboardAppearance" or
                "Settings.JoFotara" or
                "Settings.PosRowColors" or
                "Settings.BusinessProfile" or
                "Settings.Warehouses" or
                "Settings.SwitchDatabase";
        }

        public async Task ExecuteAsync(string actionKey, DashboardActionContext context)
        {
            switch (actionKey)
            {
                case "Units.Create":
                    WindowManager.Show<CreateUnit>();
                    return;
                case "Units.List":
                    WindowManager.Show<UnitsTable>();
                    return;
                case "Settings.AuditLogs":WindowManager.Show<AuditLogsWindow>(WindowSizeType.LargeRectangle);
                    return;
                case "Settings.Delegates":WindowManager.ShowDialog<DelegateFeatureSettingsWindow>(WindowSizeType.MediumRectangle);
                    await context.RefreshDelegatesNavigationAsync();
                    return;
                case "Settings.Accounting":WindowManager.ShowDialog<AccountingFeatureSettingsWindow>(WindowSizeType.MediumRectangle);
                    await context.RefreshAccountingNavigationAsync();
                    return;
                case "Accounting.Settings":
                    // From the accounting menu: settings only, the on/off switch stays in the general settings page.
                    WindowManager.ShowDialog<AccountingFeatureSettingsWindow>(WindowSizeType.MediumRectangle, w => w.HideEnableOption());
                    return;
                case "Settings.Employees":
                    WindowManager.ShowDialog<EmployeeFeatureSettingsWindow>(WindowSizeType.SmallSquare);
                    await context.RefreshEmployeesNavigationAsync();
                    await context.RefreshHrNavigationAsync();
                    return;
                case "Settings.Hr":WindowManager.ShowDialog<HrFeatureSettingsWindow>(WindowSizeType.SmallSquare);
                    await context.RefreshHrNavigationAsync();
                    return;
                case "Settings.Permissions":
                    WindowManager.Show<PermissionGroupsWindow>(WindowSizeType.LargeRectangle);
                    return;
                case "Settings.InventoryCosting":WindowManager.ShowDialog<InventoryCostingSettingsWindow>(WindowSizeType.SmallSquare);
                    return;
                case "Settings.RefundCode":WindowManager.ShowDialog<RefundCodeSettingsWindow>(WindowSizeType.SmallSquare);
                    return;
                case "Settings.DocumentBranding":
                    WindowManager.ShowDialog<RaccoonWarehouse.Settings.DocumentBrandingWindow>(WindowSizeType.LargeRectangle);
                    return;
                case "Settings.DashboardAppearance":
                    WindowManager.ShowDialog<RaccoonWarehouse.Settings.DashboardAppearanceWindow>(WindowSizeType.LargeRectangle);
                    return;
                case "Settings.JoFotara":
                    WindowManager.ShowDialog<JordanEInvoiceSettingsWindow>(WindowSizeType.MediumRectangle);
                    return;
                case "Settings.PosRowColors":WindowManager.ShowDialog<PosRowColorSettingsWindow>(WindowSizeType.LargeRectangle);
                    return;
                case "Settings.Notifications":
                    WindowManager.ShowDialog<RaccoonWarehouse.Notifications.NotificationSettingsWindow>(WindowSizeType.SmallSquare);
                    return;
                case "Settings.Warehouses":
                    WindowManager.ShowDialog<RaccoonWarehouse.Settings.WarehouseSettingsWindow>(WindowSizeType.MediumRectangle);
                    return;
                case "Settings.BusinessProfile":
                    WindowManager.ShowDialog<RaccoonWarehouse.Settings.BusinessProfileWindow>(WindowSizeType.MediumRectangle);
                    return;
                case "Settings.Language":WindowManager.ShowDialog<LanguageSettingsWindow>(WindowSizeType.SmallSquare);
                    return;
                case "Settings.SwitchDatabase":var currentProfile = DatabaseConnectionStringProvider.GetActiveProfile();
                    var targetProfile = string.Equals(currentProfile, "Raccoon", StringComparison.OrdinalIgnoreCase)
                        ? "Pharmacy"
                        : "Raccoon";
                    var switchResult = MessageBox.Show(
                        UiText.T(
                            $"قاعدة البيانات الحالية: {currentProfile}\nهل تريد التبديل إلى: {targetProfile}؟ يجب إعادة تشغيل التطبيق.",
                            $"Current database: {currentProfile}\nSwitch to {targetProfile}? The application must be restarted."),
                        UiText.T("تبديل قاعدة البيانات", "Notice"),
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Warning);
                    if (switchResult != MessageBoxResult.Yes)
                    {
                        return;
                    }

                    DatabaseConnectionStringProvider.SwitchProfile(targetProfile);
                    MessageBox.Show(
                        UiText.T(
                            $"تم اختيار قاعدة بيانات {targetProfile}. أغلق التطبيق وأعد تشغيله لتطبيق التغيير.",
                            $"Database {targetProfile} selected. Close and restart the application to apply the change."),
                        UiText.T("تم الحفظ", "Notice"),
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                    return;
            }
        }}

    public sealed class AccountingDashboardActionHandler : IDashboardActionHandler
    {
        public bool CanHandle(string actionKey)
        {
            return actionKey is
                "Accounting.Checks" or
                "Accounting.Accounts" or
                "Accounting.JournalEntry.Create" or
                "Accounting.OpeningBalances" or
                "Accounting.JournalEntries" or
                "Accounting.Operations" or
                "Accounting.FiscalYears" or
                "Accounting.TrialBalance" or
                "Accounting.GeneralLedger" or
                "Accounting.BalanceSheet" or
                "Accounting.CustomerDebts" or
                "Accounting.SupplierPayables" or
                "Accounting.PartyBalances" or
                "Accounting.Aging" or
                "Accounting.VatReport" or
                "Accounting.CostCenters" or
                "Accounting.CostCenterProfit" or
                "Accounting.BankReconciliation";
        }

        public Task ExecuteAsync(string actionKey, DashboardActionContext context)
        {
            switch (actionKey)
            {
                case "Accounting.Checks":
                    WindowManager.Show<ChecksDashboard>(WindowSizeType.LargeRectangle);
                    break;
                case "Accounting.Accounts":
                    WindowManager.Show<AccountsTable>(WindowSizeType.LargeRectangle);
                    break;
                case "Accounting.JournalEntry.Create":
                    WindowManager.Show<CreateJournalEntry>(WindowSizeType.LargeRectangle);
                    break;
                case "Accounting.OpeningBalances":
                    WindowManager.Show<OpeningBalancesWindow>(WindowSizeType.LargeRectangle);
                    break;
                case "Accounting.JournalEntries":
                    WindowManager.Show<JournalEntriesBrowser>(WindowSizeType.LargeRectangle);
                    break;
                case "Accounting.Operations":
                    WindowManager.Show<AccountingOperationsBrowser>(WindowSizeType.LargeRectangle);
                    break;
                case "Accounting.FiscalYears":
                    WindowManager.Show<FiscalYearsWindow>(WindowSizeType.LargeRectangle);
                    break;
                case "Accounting.TrialBalance":
                    context.OpenReportWindow(() => WindowManager.Show<TrialBalanceReport>(WindowSizeType.LargeRectangle));
                    break;
                case "Accounting.GeneralLedger":
                    context.OpenReportWindow(() => WindowManager.Show<GeneralLedgerReport>(WindowSizeType.LargeRectangle));
                    break;
                case "Accounting.BalanceSheet":
                    context.OpenReportWindow(() => WindowManager.Show<BalanceSheetReport>(WindowSizeType.LargeRectangle));
                    break;
                case "Accounting.CustomerDebts":
                    context.OpenReportWindow(() => WindowManager.Show<PartyBalanceReport>(WindowSizeType.LargeRectangle, window => window.Initialize(RaccoonWarehouse.Domain.Enums.UserRole.Customer)));
                    break;
                case "Accounting.SupplierPayables":
                    context.OpenReportWindow(() => WindowManager.Show<PartyBalanceReport>(WindowSizeType.LargeRectangle, window => window.Initialize(RaccoonWarehouse.Domain.Enums.UserRole.Supplier)));
                    break;
                case "Accounting.PartyBalances":
                    context.OpenReportWindow(() => WindowManager.Show<PartyBalanceReport>(WindowSizeType.LargeRectangle, window => window.InitializeCombined()));
                    break;
                case "Accounting.Aging":
                    context.OpenReportWindow(() => WindowManager.Show<AgingReportWindow>(WindowSizeType.LargeRectangle));
                    break;
                case "Accounting.VatReport":
                    context.OpenReportWindow(() => WindowManager.Show<VatReportWindow>(WindowSizeType.LargeRectangle));
                    break;
                case "Accounting.CostCenters":
                    WindowManager.Show<CostCentersWindow>(WindowSizeType.LargeRectangle);
                    break;
                case "Accounting.CostCenterProfit":
                    context.OpenReportWindow(() => WindowManager.Show<CostCenterProfitReportWindow>(WindowSizeType.LargeRectangle));
                    break;
                case "Accounting.BankReconciliation":
                    WindowManager.Show<BankReconciliationWindow>(WindowSizeType.LargeRectangle);
                    break;
            }

            return Task.CompletedTask;
        }
    }
}
