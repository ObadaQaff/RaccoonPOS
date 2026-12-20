using RaccoonWarehouse.Application.Service.Settings;
using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Delegates;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Navigation;
using System.Windows;

namespace RaccoonWarehouse.Navigation.Modules
{
    public sealed class UsersDashboardActionHandler : IDashboardActionHandler
    {
        private readonly IDelegateFeatureService _delegateFeatureService;

        public UsersDashboardActionHandler(
            IUserSession userSession,
            IDelegateFeatureService delegateFeatureService)
        {
            _delegateFeatureService = delegateFeatureService;
        }

        public bool CanHandle(string actionKey)
            => actionKey is "Users.Create" or "Users.List"
                or "Delegates.List" or "Delegates.Customers" or "Delegates.Regions" or "Delegates.Profiles"
                or "Delegates.Orders" or "Delegates.Collections" or "Delegates.Returns" or "Delegates.Van"
                or "Delegates.Board" or "Delegates.Performance"
                or "Delegates.VisitsReport" or "Delegates.SalesReport";

        public async Task ExecuteAsync(string actionKey, DashboardActionContext context)
        {
            switch (actionKey)
            {
                case "Users.Create":
                    WindowManager.Show<CreateUser>();
                    return;
                case "Users.List":
                    WindowManager.Show<UsersTable>();
                    return;
                case "Delegates.List":
                    if (!await EnsureDelegatesEnabledAsync()) return;
                    WindowManager.Show<DelegatesTable>();
                    return;
                case "Delegates.Customers":
                    if (!await EnsureDelegatesEnabledAsync()) return;
                    WindowManager.ShowDialog<DelegateCustomersWindow>(WindowSizeType.LargeRectangle, w => w.Initialize(null));
                    return;
                case "Delegates.Regions":
                    if (!await EnsureDelegatesEnabledAsync()) return;
                    WindowManager.ShowDialog<SalesRegionsWindow>(WindowSizeType.LargeRectangle);
                    return;
                case "Delegates.Profiles":
                    if (!await EnsureDelegatesEnabledAsync()) return;
                    WindowManager.ShowDialog<DelegateProfilesWindow>(WindowSizeType.LargeRectangle);
                    return;
                case "Delegates.Orders":
                    if (!await EnsureDelegatesEnabledAsync()) return;
                    WindowManager.Show<DelegateOrdersWindow>(WindowSizeType.FullScreen);   // not modal: order windows open beside it
                    return;
                case "Delegates.Collections":
                    if (!await EnsureDelegatesEnabledAsync()) return;
                    WindowManager.ShowDialog<DelegateCashWindow>(WindowSizeType.FullScreen);
                    return;
                case "Delegates.Returns":
                    if (!await EnsureDelegatesEnabledAsync()) return;
                    WindowManager.ShowDialog<DelegateReturnsWindow>(WindowSizeType.LargeRectangle);
                    return;
                case "Delegates.Van":
                    if (!await EnsureDelegatesEnabledAsync()) return;
                    WindowManager.ShowDialog<DelegateVanStockWindow>(WindowSizeType.LargeRectangle);
                    return;
                case "Delegates.Board":
                    if (!await EnsureDelegatesEnabledAsync()) return;
                    WindowManager.ShowDialog<DelegateBoardWindow>(WindowSizeType.LargeRectangle);
                    return;
                case "Delegates.Performance":
                    if (!await EnsureDelegatesEnabledAsync()) return;
                    WindowManager.ShowDialog<DelegatePerformanceWindow>(WindowSizeType.FullScreen);
                    return;
                case "Delegates.VisitsReport":
                    if (!await EnsureDelegatesEnabledAsync()) return;
                    WindowManager.ShowDialog<DelegateVisitsReportWindow>(WindowSizeType.LargeRectangle);
                    return;
                case "Delegates.SalesReport":
                    if (!await EnsureDelegatesEnabledAsync()) return;
                    WindowManager.ShowDialog<DelegateSalesReportWindow>(WindowSizeType.LargeRectangle);
                    return;
            }
        }

        private async Task<bool> EnsureDelegatesEnabledAsync()
        {
            if (await _delegateFeatureService.IsEnabledAsync()) return true;
            MessageBox.Show(UiText.T("نظام المندوبين غير مفعل حالياً.", "The module is currently disabled."));
            return false;
        }
    }
}
