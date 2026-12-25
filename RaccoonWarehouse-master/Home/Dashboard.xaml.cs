using Microsoft.EntityFrameworkCore.Storage.Json;
using Microsoft.Extensions.DependencyInjection;
using RaccoonWarehouse.Application.Service.Settings;
using RaccoonWarehouse.Application.Service.Modules;
using RaccoonWarehouse.Application.Service.Notifications;
using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Application.Service.HR;
using RaccoonWarehouse.Accounting;
using RaccoonWarehouse.Auth;
using RaccoonWarehouse.Brands;
using RaccoonWarehouse.Categories;
using RaccoonWarehouse.Delegates;
using RaccoonWarehouse.Employees;
using RaccoonWarehouse.Invoices;
using RaccoonWarehouse.Orders;
using RaccoonWarehouse.Products;
using RaccoonWarehouse.POS;
using RaccoonWarehouse.Reports;
using RaccoonWarehouse.Stocks;
using RaccoonWarehouse.SubCategories;
using RaccoonWarehouse.Units;
using RaccoonWarehouse.Vouchers;
using RaccoonWarehouse.Warehouses;
using RaccoonWarehouse.ChatAssistant;
using RaccoonWarehouse.ChatAssistant.ViewModels;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;       // لـ Button, StackPanel, ContentControl
using System.Windows.Controls.Primitives;
using System.Windows.Input;          // لـ Cursors
using System.Windows.Media;          // لـ Brushes, Color, Solid    ColorBrush
using RaccoonWarehouse.Navigation;
using RaccoonWarehouse.Invoices.Reports;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Stocks.Reports;
using RaccoonWarehouse.Products.Reports;
using RaccoonWarehouse.FinancialTransactions.Reports;
using RaccoonWarehouse.FinancialTransactions;
using RaccoonWarehouse.Settings;
using System.Linq;
using RaccoonWarehouse.Common.Loading;
using RaccoonWarehouse.Core.Modules;
using RaccoonWarehouse.Insurance;
using RaccoonWarehouse.Navigation.Modules;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.Settings;
using RaccoonWarehouse.Core.Permissions;
using RaccoonWarehouse.Domain.Notifications;
using RaccoonWarehouse.Application.Service.Orders;
using RaccoonWarehouse.Application.Service.Stocks;
using System.Windows.Threading;
using System.IO;





namespace RaccoonWarehouse
{
    /// <summary>
    /// Interaction logic for Dashboard.xaml
    /// </summary>
    public partial class Dashboard : Window
    {
        private readonly IUserSession _userSession;
        private readonly IHrService _hrService;
        private readonly RaccoonWarehouse.Core.Audit.IAuditLogService _auditLogService;
        private readonly IDelegateFeatureService _delegateFeatureService;
        private readonly IAccountingFeatureService _accountingFeatureService;
        private readonly INotificationService _notificationService;
        private readonly IBoxCartApiService _boxCartApiService;
        private readonly ILoadingService _loadingService;
        private readonly DashboardModuleRegistry _dashboardModules;
        private readonly DashboardActionRegistry _dashboardActions;
        private readonly IStockService _stockService;
        private readonly IModuleStateStore _moduleState;
        private readonly DashboardAppearanceService _appearanceService;
        internal DashboardAppearance WelcomeAppearance { get; private set; } = new();
        private readonly MyWorkPanel _myWorkPanel;
        private readonly EmployeeWorkspacePanel _employeeWorkspace;
        private bool UsesEmployeeWorkspace => !WorkspaceAccessPolicy.UsesManagementWorkspace(_userSession.CurrentRole);
        private bool _expiredLotsAlertShown;
        private bool _isLoadingReports;
        private bool _isOpeningReport;
        private bool _isSidebarNavigationActive;
        private bool _isPollingPendingOrders;
        private bool _pendingSnapshotInitialized;
        private bool _allowDashboardClose;
        private bool _dashboardClosePromptOpen;
        private readonly HashSet<int> _knownPendingCartIds = new();
        private readonly HashSet<int> _unreadPendingCartIds = new();
        private readonly DispatcherTimer _pendingOrdersTimer = new()
        {
            Interval = TimeSpan.FromSeconds(10)
        };
        private const bool BoxPendingOrdersPollingEnabled = false;
        private const string OrderReceivedNotificationCategory = "OrderReceived";

        public Dashboard()
            : this(
                ((App)System.Windows.Application.Current).ServiceProvider.GetRequiredService<IUserSession>(),
                ((App)System.Windows.Application.Current).ServiceProvider.GetRequiredService<IHrService>(),
                ((App)System.Windows.Application.Current).ServiceProvider.GetRequiredService<RaccoonWarehouse.Core.Audit.IAuditLogService>(),
                ((App)System.Windows.Application.Current).ServiceProvider.GetRequiredService<IDelegateFeatureService>(),
                ((App)System.Windows.Application.Current).ServiceProvider.GetRequiredService<IAccountingFeatureService>(),
                ((App)System.Windows.Application.Current).ServiceProvider.GetRequiredService<INotificationService>(),
                ((App)System.Windows.Application.Current).ServiceProvider.GetRequiredService<IBoxCartApiService>(),
                ((App)System.Windows.Application.Current).ServiceProvider.GetRequiredService<ILoadingService>(),
                ((App)System.Windows.Application.Current).ServiceProvider.GetRequiredService<DashboardModuleRegistry>(),
                ((App)System.Windows.Application.Current).ServiceProvider.GetRequiredService<DashboardActionRegistry>(),
                ((App)System.Windows.Application.Current).ServiceProvider.GetRequiredService<IStockService>(),
                ((App)System.Windows.Application.Current).ServiceProvider.GetRequiredService<IModuleStateStore>(),
                ((App)System.Windows.Application.Current).ServiceProvider.GetRequiredService<DashboardAppearanceService>(),
                ((App)System.Windows.Application.Current).ServiceProvider.GetRequiredService<MyWorkPanel>(),
                ((App)System.Windows.Application.Current).ServiceProvider.GetRequiredService<EmployeeWorkspacePanel>())
        {
        }

        public Dashboard(
            IUserSession userSession,
            IHrService hrService,
            RaccoonWarehouse.Core.Audit.IAuditLogService auditLogService,
            IDelegateFeatureService delegateFeatureService,
            IAccountingFeatureService accountingFeatureService,
            INotificationService notificationService,
            IBoxCartApiService boxCartApiService,
            ILoadingService loadingService,
            DashboardModuleRegistry dashboardModules,
            DashboardActionRegistry dashboardActions,
            IStockService stockService,
            IModuleStateStore moduleState,
            DashboardAppearanceService appearanceService,
            MyWorkPanel myWorkPanel,
            EmployeeWorkspacePanel employeeWorkspace)
        {

            InitializeComponent();
            AssistantExpander.Visibility = Visibility.Visible;
            ChatAssistantButton.Visibility = Visibility.Collapsed;
            ApplySidebarOrder();
            _userSession = userSession;
            _hrService = hrService;
            _auditLogService = auditLogService;
            _delegateFeatureService = delegateFeatureService;
            _accountingFeatureService = accountingFeatureService;
            _notificationService = notificationService;
            _boxCartApiService = boxCartApiService;
            _loadingService = loadingService;
            _dashboardModules = dashboardModules;
            _dashboardActions = dashboardActions ?? throw new ArgumentNullException(nameof(dashboardActions));
            _stockService = stockService ?? throw new ArgumentNullException(nameof(stockService));
            _moduleState = moduleState ?? throw new ArgumentNullException(nameof(moduleState));
            _appearanceService = appearanceService ?? throw new ArgumentNullException(nameof(appearanceService));
            _myWorkPanel = myWorkPanel ?? throw new ArgumentNullException(nameof(myWorkPanel));
            _employeeWorkspace = employeeWorkspace ?? throw new ArgumentNullException(nameof(employeeWorkspace));
            ApplyEmployeeWorkspaceLayout();
            if (_userSession.CurrentRole is UserRole.Manager or UserRole.Admin)
            {
                MainLayout.Margin = new Thickness(0);
                ContentSurface.CornerRadius = new CornerRadius(0);
                ContentSurface.BorderThickness = new Thickness(0);
                DashboardHero.Visibility = Visibility.Collapsed;
                DashboardHeroRow.Height = new GridLength(0);
                ContentSurface.Padding = new Thickness(0);
                ContentSurface.Background = Brushes.White;
            }
            _pendingOrdersTimer.Tick += PendingOrdersTimer_Tick;
            Closing += Dashboard_Closing;
            Closed += Dashboard_Closed;
            Loaded += Dashboard_Loaded;
            PreviewKeyDown += Dashboard_ChatShortcut;
            FooterLogoutWarning.ToolTip = new System.Windows.Controls.TextBlock { Text = LogoutWarningText(), TextWrapping = TextWrapping.Wrap, MaxWidth = 340 };
        }

        // Logout ends the employee's shift (attendance check-out); closing the app without logout does not.
        private static string LogoutWarningText() => UiText.T(
            "تسجيل الخروج ينهي دوامك: ستفتح شاشة المطابقة لإغلاق الجلسة، ويُسجَّل انصرافك وتُحتسب ساعاتك حتى الآن.\n\nإذا أردت ترك الجهاز لزميل دون إنهاء دوامك، أغلق البرنامج بدون تسجيل خروج.",
            "Logging out ends your shift: the reconciliation screen opens to close the session, your check-out is recorded and your hours are counted up to now.\n\nTo hand the device to a colleague without ending your shift, close the application without logging out.");

        private void ApplySidebarOrder()
        {
            if (AdminNavItems == null || AccountingExpander == null)
                return;

            // Keep Accounting first in the administration group.
            if (AccountingExpander.Parent == AdminNavItems)
                return;

            if (AccountingExpander.Parent is Panel currentParent)
                currentParent.Children.Remove(AccountingExpander);

            AdminNavItems.Children.Insert(0, AccountingExpander);
        }

        private bool _sidebarFolded;
        private Button? _selectedLink;
        private readonly System.Collections.Generic.HashSet<FrameworkElement> _filteredLinks = new();

        private System.Collections.Generic.IEnumerable<FrameworkElement> SidebarNavItems() =>
            new[] { QuickNavItems, MainNavItems, AdminNavItems }
                .SelectMany(panel => panel.Children.OfType<FrameworkElement>())
                .Append(PosShortcut);

        private void UpdateSidebarGroupVisibility()
        {
            foreach (var (group, items) in new[] { (QuickNavGroup, QuickNavItems), (MainNavGroup, MainNavItems), (AdminNavGroup, AdminNavItems) })
                group.Visibility = items.Children.OfType<FrameworkElement>().Any(child => child.Visibility == Visibility.Visible)
                    ? Visibility.Visible
                    : Visibility.Collapsed;
            AdminNavLabel.Visibility = _sidebarFolded ? Visibility.Collapsed : AdminNavGroup.Visibility;
        }

        private void AccountCard_Click(object sender, RoutedEventArgs e)
        {
            ProfileItem.Visibility = MyProfileNavButton.Visibility;
            var menu = AccountCard.ContextMenu!;
            menu.PlacementTarget = AccountCard;
            menu.Placement = PlacementMode.Top;
            menu.FlowDirection = SidebarNavStack.FlowDirection;
            menu.IsOpen = true;
        }

        private void Navigation_Click(object sender, RoutedEventArgs e)
        {
            if (e.OriginalSource is not Button link || link == MyProfileNavButton || link == PosShortcut) return;
            Selector.SetIsSelected(_selectedLink ?? MyWorkNavButton, false);
            Selector.SetIsSelected(link, true);
            _selectedLink = link;
        }

        private void Navigation_Expanded(object sender, RoutedEventArgs e)
        {
            if (!_sidebarFolded || e.OriginalSource is not Expander group) return;
            SetSidebarFolded(false);
            group.BringIntoView();
        }

        private void ToggleSidebar_Click(object sender, RoutedEventArgs e) =>
            SetSidebarFolded(!_sidebarFolded);

        private void SetSidebarFolded(bool folded)
        {
            if (folded) SidebarSearchBox.Clear();
            _sidebarFolded = folded;
            SidebarColumn.Width = new GridLength(folded ? 72 : 268);
            SidebarContainer.Padding = folded ? new Thickness(6, 14, 0, 12) : new Thickness(16, 16, 0, 14);
            BrandCard.Visibility = folded ? Visibility.Collapsed : Visibility.Visible;
            DockPanel.SetDock(FoldSidebar, folded ? Dock.Top : Dock.Right);
            AccountCard.Padding = new Thickness(folded ? 4 : 6);
            var visible = folded ? Visibility.Collapsed : Visibility.Visible;
            FooterLogoutLabel.Visibility = visible;
            FooterLogoutWarning.Visibility = visible;
            FooterLogoutContent.HorizontalAlignment = folded ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
            FooterLogoutIcon.Margin = folded ? new Thickness(0) : new Thickness(0, 0, 10, 0);
            FooterLogout.ToolTip = folded ? FooterLogoutLabel.Text : null;
            AccountDetails.Visibility = NavLabel.Visibility = SidebarSearchPanel.Visibility = visible;
            SidebarTitleText.Visibility = string.IsNullOrWhiteSpace(SidebarTitleText.Text) ? Visibility.Collapsed : visible;
            FoldSidebar.ToolTip = folded ? UiText.T("توسيع القائمة", "Expand menu") : UiText.T("طي القائمة", "Collapse menu");
            System.Windows.Automation.AutomationProperties.SetName(FoldSidebar, (string)FoldSidebar.ToolTip);
            foreach (var item in SidebarNavItems())
            {
                if (item is Expander group)
                {
                    if (folded) group.IsExpanded = false;
                    group.Tag = folded ? "folded" : null;
                }
                var panel = (item as Expander)?.Header as DockPanel ?? (item as Button)?.Content as DockPanel;
                if (panel == null || panel.Children.Count < 2 || panel.Children[1] is not TextBlock label) continue;
                label.Visibility = visible;
                panel.HorizontalAlignment = folded ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
                if (panel.Children[0] is FrameworkElement icon)
                    icon.Margin = folded ? new Thickness(0) : new Thickness(0, 0, 10, 0);
                item.ToolTip = folded ? label.Text : null;
            }
            UpdateSidebarGroupVisibility();
        }

        private void SidebarSearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            foreach (var hidden in _filteredLinks) hidden.Visibility = Visibility.Visible;
            _filteredLinks.Clear();
            var query = SidebarSearchBox.Text.Trim();
            foreach (var child in SidebarNavItems().ToList())
            {
                var matches = string.IsNullOrWhiteSpace(query) || ContainsNavigationText(child, query);
                if (child.Visibility != Visibility.Visible) continue;
                if (!matches)
                {
                    _filteredLinks.Add(child);
                    child.Visibility = Visibility.Collapsed;
                }
                if (child is Expander expander)
                    expander.IsExpanded = !string.IsNullOrWhiteSpace(query) && matches;
            }
            UpdateSidebarGroupVisibility();
        }

        private static bool ContainsNavigationText(DependencyObject element, string query)
        {
            if (element is TextBlock textBlock && textBlock.Text.Contains(query, StringComparison.CurrentCultureIgnoreCase))
                return true;

            if (element is Expander group && group.Content is Panel links &&
                links.Children.OfType<Button>().Any(link => link.Visibility == Visibility.Visible &&
                    link.Content is DependencyObject content && ContainsNavigationText(content, query)))
                return true;

            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
            {
                if (ContainsNavigationText(VisualTreeHelper.GetChild(element, i), query))
                    return true;
            }

            return false;
        }

        private void ApplyEmployeeWorkspaceLayout()
        {
            if (!UsesEmployeeWorkspace) return;
            SidebarColumn.Width = new GridLength(0);
            SidebarContainer.Visibility = Visibility.Collapsed;
            DashboardHero.Visibility = Visibility.Collapsed;
            DashboardHeroRow.Height = new GridLength(0);
            MainLayout.Margin = new Thickness(0);
            ContentSurface.Padding = new Thickness(0);
            ContentSurface.BorderThickness = new Thickness(0);
            ContentSurface.CornerRadius = new CornerRadius(0);
            Background = DashboardLayout.Background = ContentSurface.Background = Brushes.White;
            // This is the permanent root content, not a closable tab/window.
            MainContent.Content = _employeeWorkspace;
        }

        internal async void OpenManagerWorkspaceAction(string action)
        {
            if (_userSession.CurrentRole is not (UserRole.Manager or UserRole.Admin)) return;
            if (action == "pos") POSBtn_Click(this, new RoutedEventArgs());
            else if (action == "stock") await ExecuteDashboardActionAsync("Stocks.LowStockReport");
            else if (action == "current-stock") await ExecuteDashboardActionAsync("Stocks.BalancesReport");
            else if (action == "sales") await ExecuteDashboardActionAsync("Reports.Sales");
            else if (action == "purchase-report") await ExecuteDashboardActionAsync("Reports.Purchase");
            else if (action == "shift-search") WindowManager.Show<ShiftSearchWindow>(WindowSizeType.LargeRectangle);
            else if (action == "reports") Reports_Click(this, new RoutedEventArgs());
        }

        public void LogoutFromEmployeeWorkspace() => LogoutBtn_Click(this, new RoutedEventArgs());

        internal async Task<bool> CanOpenEmployeePurchasingAsync()
        {
            if (!_userSession.IsLoggedIn) return false;
            var definition = await _dashboardModules.GetDefinitionAsync("PurchaseOrders");
            return definition.Groups.Any(group => group.Actions.Count > 0);
        }

        internal async Task OpenEmployeePurchasingAsync()
        {
            if (!UsesEmployeeWorkspace || !_userSession.IsLoggedIn) return;
            var definition = await _dashboardModules.GetDefinitionAsync("PurchaseOrders");
            if (!definition.Groups.Any(group => group.Actions.Count > 0)) return;
            var sessionId = _userSession.SessionId;
            var dialog = new EmployeePurchasingWindow(definition, async actionKey =>
            {
                // Session ended or switched: close the launcher.
                if (!_userSession.IsLoggedIn || _userSession.SessionId != sessionId) return false;
                // Re-check permissions on every click (they may have changed since opening).
                var current = await _dashboardModules.GetDefinitionAsync("PurchaseOrders");
                if (!current.Groups.SelectMany(x => x.Actions).Any(x => x.Key == actionKey)) return true;
                await ExecuteDashboardActionAsync(actionKey);
                return true;
            })
            {
                Owner = this
            };
            dialog.ShowDialog();
        }

        private async void Dashboard_Loaded(object sender, RoutedEventArgs e)
        {
            try
            {
                _loadingService.Show();
                UiText.ApplyWindow(this);
                ApplyAppearance(await _appearanceService.GetAsync());
                StartChatHint();
                if (UsesEmployeeWorkspace)
                {
                    await _employeeWorkspace.RefreshAsync();
                    _loadingService.Hide();
                    await ShowExpiredLotsAlertAsync();
                    // No check reminders here: this workspace does not have the checks screen.
                    await StartTaskNotificationsAsync();
                    await StartAnnouncementsAsync();
                    return;
                }
                PurchaseManagementText.Text = UiText.T("إدارة المشتريات", "Purchase Management");
                await Task.Yield();

                AccountingNavButton.Visibility = await _accountingFeatureService.IsEnabledAsync()
                    ? Visibility.Visible
                    : Visibility.Collapsed;
                await RefreshEmployeesHrNavigationAsync();
                await RefreshDelegatesNavigationAsync();
                RefreshMyProfileNavigation();
                RefreshInsuranceNavigation();
                WarehousesNavButton.Visibility = RaccoonWarehouse.Domain.Settings.WarehouseProfile.MultiWarehouse
                    ? Visibility.Visible
                    : Visibility.Collapsed;

                _knownPendingCartIds.Clear();
                _unreadPendingCartIds.Clear();
                _pendingSnapshotInitialized = false;
                UpdateOrdersBadge();
                MyWorkNavButton.Tag = "active";
                MainContent.Content = _myWorkPanel;
                MyWorkNavText.Text = _userSession.CurrentRole == UserRole.HR ? UiText.T("مساحة عملي", "My Work") : UiText.T("نظرة عامة", "Overview");
                NavLabel.Text = UiText.T("مساحة الإدارة", "Management workspace");
                TradeLabel.Text = UiText.T("المبيعات والمشتريات", "Sales and purchases");
                StockLabel.Text = UiText.T("المخزون", "Inventory");
                InsuranceLabel.Text = UiText.T("التأمين", "Insurance");
                TeamLabel.Text = UiText.T("الفريق والمهام", "Team and tasks");
                DelegatesLabel.Text = UiText.T("المندوبون", "Delegates");
                EmployeesHrGroupLabel.Text = UiText.T("الموظفون والموارد البشرية", "Employees & HR");
                SettingsLabel.Text = UiText.T("الإعدادات", "Settings");
                AccountName.Text = _userSession.CurrentUser?.Name ?? "";
                Initial.Text = string.Concat(AccountName.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                    .Take(2).Select(part => System.Globalization.StringInfo.GetNextTextElement(part)));
                AccountCard.ToolTip = AccountName.Text;
                ProfileItem.Header = UiText.T("ملفي الشخصي", "My Profile");
                LogoutItem.Header = UiText.T("تسجيل خروج", "Log out");
                if (!UsesEmployeeWorkspace) SetSidebarFolded(_sidebarFolded);
                RoleLabel.Text = _userSession.CurrentRole switch
                {
                    global::RaccoonWarehouse.Domain.Enums.UserRole.Casher => global::RaccoonWarehouse.Localization.UserRoleDisplayConverter.PharmacistLabel,
                    UserRole.Admin => UiText.T("أدمن", "Admin"),
                    UserRole.Manager => UiText.T("مدير", "Manager"),
                    _ => UiText.T("الموارد البشرية", "Human resources")
                };
                MyProfileNavText.Text = UiText.T("ملفي الشخصي", "My Profile");
                await _myWorkPanel.RefreshAsync();
            }
            finally
            {
                _loadingService.Hide();
            }

            await ShowExpiredLotsAlertAsync();
            await StartCheckRemindersAsync();
            await StartTaskNotificationsAsync();
            await StartAnnouncementsAsync();

            if (BoxPendingOrdersPollingEnabled)
            {
                _pendingOrdersTimer.Start();
                await PollPendingOrdersAsync();
            }
        }

        public void ApplyAppearance(DashboardAppearance value)
        {
            DashboardAppearanceService.NormalizeAndValidate(value);
            WelcomeAppearance = value;
            _employeeWorkspace.ApplyWelcome(value);
            SetBrushColor("AppSidebarBrush", value.SidebarColor);
            SetBrushColor("AppSidebarHoverBrush", value.SidebarHoverColor);
            SetBrushColor("AppSidebarPressedBrush", value.SidebarPressedColor);
            SetBrushColor("AppPrimaryBrush", value.PrimaryButtonColor);
            SetBrushColor("AppPrimaryDarkBrush", value.PrimaryButtonHoverColor);
            SetGradient("AppDashboardHeroBrush", value.HeaderStartColor, value.HeaderMiddleColor, value.HeaderEndColor);
            // The admin sidebar uses a fixed navy theme defined in Dashboard.xaml.
            BrandCard.ToolTip = value.SidebarTitle;
            SidebarTitleText.Text = value.SidebarTitle;
            SidebarTitleText.ToolTip = value.SidebarTitle;
            SidebarTitleText.Visibility = _sidebarFolded || string.IsNullOrWhiteSpace(value.SidebarTitle)
                ? Visibility.Collapsed
                : Visibility.Visible;
            SidebarLogo.Source = null;
            LogoFallback.Visibility = Visibility.Visible;
            SidebarLogo.Visibility = Visibility.Collapsed;
            if (string.IsNullOrWhiteSpace(value.LogoBase64)) return;
            using var stream = new MemoryStream(Convert.FromBase64String(value.LogoBase64));
            var image = new System.Windows.Media.Imaging.BitmapImage();
            image.BeginInit(); image.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad; image.StreamSource = stream; image.EndInit(); image.Freeze();
            LogoFallback.Visibility = Visibility.Collapsed;
            SidebarLogo.Source = image;
            SidebarLogo.Visibility = Visibility.Visible;
        }

        public async Task RefreshWelcomeAsync()
        {
            if (!UsesEmployeeWorkspace)
                await _myWorkPanel.RefreshAsync();
        }

        private static void SetBrushColor(string key, string value)
        {
            var color = (Color)ColorConverter.ConvertFromString(value)!;
            System.Windows.Application.Current.Resources[key] = new SolidColorBrush(color);
        }

        private static void SetGradient(string key, string start, string middle, string end)
        {
            if (System.Windows.Application.Current.Resources[key] is not LinearGradientBrush existing || existing.GradientStops.Count < 3)
                return;

            var gradient = new LinearGradientBrush
            {
                StartPoint = existing.StartPoint,
                EndPoint = existing.EndPoint,
                MappingMode = existing.MappingMode,
                SpreadMethod = existing.SpreadMethod
            };
            gradient.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(start)!, existing.GradientStops[0].Offset));
            gradient.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(middle)!, existing.GradientStops[1].Offset));
            gradient.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(end)!, existing.GradientStops[2].Offset));
            System.Windows.Application.Current.Resources[key] = gradient;
        }

        private async Task ShowExpiredLotsAlertAsync()
        {
            if (_expiredLotsAlertShown)
                return;

            _expiredLotsAlertShown = true;

            try
            {
                // The alert follows the expiring-stock report permission, not the user's role.
                var permissions = ((App)System.Windows.Application.Current).ServiceProvider.GetRequiredService<IPermissionService>();
                if (!permissions.HasPermission("Inventory.StockReports.ExpiringStock", PermissionLevel.View))
                    return;

                if (!await _stockService.HasExpiredStockAsync())
                    return;

                WindowManager.ShowDialog<StockLotsWindow>(WindowSizeType.LargeRectangle, window =>
                {
                    window.ShowExpiredOnly = true;
                });
            }
            catch (Exception ex)
            {
                await _auditLogService.WriteAsync(new RaccoonWarehouse.Core.Audit.AuditEvent(
                    "ExpiredStockAlertFailed",
                    "StockLots.View",
                    Succeeded: false,
                    ErrorMessage: ex.Message));
            }
        }

        private static string? GetActionKey(object? sender)
        {
            return sender is Button button
                ? button.Tag?.ToString() ?? button.Content?.ToString()
                : null;
        }

        private async void OpenReportWindow(Action openAction)
        {
            if (_isOpeningReport)
                return;

            try
            {
                _isOpeningReport = true;
                _loadingService.Show();
                await Task.Delay(100);
                openAction();
            }
            finally
            {
                _loadingService.Hide();
                _isOpeningReport = false;
            }
        }

        private ScrollViewer CreateDashboardScrollViewer()
        {
            return new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Background = new SolidColorBrush(Color.FromRgb(245, 245, 245)),
                Padding = new Thickness(20)
            };
        }

        private Border CreateDashboardCard()
        {
            return new Border
            {
                Background = Brushes.White,
                CornerRadius = new CornerRadius(12),
                Margin = new Thickness(0, 10, 0, 10),
                Padding = new Thickness(15),
                BorderBrush = new SolidColorBrush(Color.FromRgb(220, 220, 220)),
                BorderThickness = new Thickness(1),
                Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    Color = Colors.Gray,
                    Direction = 270,
                    ShadowDepth = 2,
                    BlurRadius = 5,
                    Opacity = 0.2
                }
            };
        }

        private static TextBlock CreateDashboardHeader(string title)
        {
            return new TextBlock
            {
                Text = UiText.Translate(title.Trim()),
                FontSize = 20,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 0, 0, 10),
                Foreground = new SolidColorBrush(Color.FromRgb(51, 51, 51))
            };
        }

        // Section color and icon for the dashboard tiles, matched by group title / action label.
        private static readonly (string[] Keys, string Tint, string Ink)[] DashboardGroupAccents =
        {
            // Accounting page sections (must stay before the general rows below).
            (new[] { "القيود والعمليات", "Daily entries" }, "#E1F3FA", "#087BA8"),
            (new[] { "التأسيس والإعداد", "Accounting setup" }, "#EEEDFE", "#534AB7"),
            (new[] { "الإقفال والمطابقة", "Closing & reconciliation" }, "#FDF1DC", "#9A5B00"),
            (new[] { "مالي", "محاسب", "مدفوعات", "مقبوضات", "ذمم", "Financ", "Account", "Payment" }, "#EAF3DE", "#3B6D11"),
            (new[] { "مخزون", "أصناف", "مستودع", "فئات", "علامات", "Inventor", "Product", "Warehouse", "Categor", "Brand" }, "#E1F5EE", "#0F6E56"),
            (new[] { "مبيعات", "مشتريات", "فواتير", "طلبيات", "Sales", "Purchas", "Invoice", "Order" }, "#E6F1FB", "#185FA5"),
            (new[] { "موظف", "مستخدم", "موارد", "العمل", "متنوع", "عملاء", "موردين", "Employee", "User", "HR", "Work", "Customer", "Supplier" }, "#EEEDFE", "#534AB7"),
            (new[] { "إعداد", "قاعدة", "Setting", "Database" }, "#EFF2F4", "#4A5A66"),
        };

        private static readonly (string[] Keys, string Glyph)[] DashboardActionGlyphs =
        {
            (new[] { "إضافة", "جديد", "Add", "New" }, ""),
            (new[] { "تقرير", "تقارير", "Report" }, ""),
            (new[] { "فاتور", "سند", "Invoice", "Voucher" }, ""),
            (new[] { "صنف", "أصناف", "مخزون", "بضا", "جرد", "Stock", "Item", "Product" }, ""),
            (new[] { "عميل", "عملاء", "مورد", "موظف", "مستخدم", "Customer", "Supplier", "Employee", "User" }, ""),
            (new[] { "إعداد", "Setting" }, ""),
        };

        private static bool MatchesAny(string text, string[] keys) =>
            keys.Any(key => text.Contains(key, StringComparison.OrdinalIgnoreCase));

        private Button CreateDashboardButton(ModuleActionDefinition option, RoutedEventHandler clickHandler, string groupTitle,
            string? description = null, UIElement? extra = null)
        {
            var accent = DashboardGroupAccents.FirstOrDefault(a => MatchesAny(groupTitle, a.Keys));
            var tint = (Color)ColorConverter.ConvertFromString(accent.Tint ?? "#E1F3FA");
            var ink = (Color)ColorConverter.ConvertFromString(accent.Ink ?? "#087BA8");
            var glyph = DashboardActionGlyphs.FirstOrDefault(g => MatchesAny(option.DisplayLabel, g.Keys)).Glyph ?? "";
            var rtl = FindResource("CurrentFlowDirection") is FlowDirection.RightToLeft;
            var icons = new FontFamily("Segoe MDL2 Assets");

            var chip = new Border
            {
                Width = 32,
                Height = 32,
                CornerRadius = new CornerRadius(8),
                Margin = new Thickness(0, 0, 10, 0),
                Background = new SolidColorBrush(tint),
                Child = new TextBlock
                {
                    Text = glyph,
                    FontFamily = icons,
                    FontSize = 15,
                    Foreground = new SolidColorBrush(ink),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            var chevron = new TextBlock
            {
                Text = rtl ? "" : "",
                FontFamily = icons,
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromRgb(154, 176, 184)),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0)
            };
            DockPanel.SetDock(chip, Dock.Left);
            DockPanel.SetDock(chevron, Dock.Right);

            var content = new DockPanel();
            content.Children.Add(chip);
            content.Children.Add(chevron);
            if (extra != null)
            {
                DockPanel.SetDock(extra, Dock.Right);
                content.Children.Add(extra);
            }

            var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            labels.Children.Add(new TextBlock
            {
                Text = option.DisplayLabel,
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(19, 48, 58)),
                TextWrapping = TextWrapping.Wrap
            });
            if (!string.IsNullOrWhiteSpace(description))
            {
                labels.Children.Add(new TextBlock
                {
                    Text = description,
                    FontSize = 12,
                    Foreground = new SolidColorBrush(Color.FromRgb(107, 135, 146)),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 2, 0, 0)
                });
            }
            content.Children.Add(labels);

            var button = new Button
            {
                Content = content,
                Tag = option.Key,
                Style = (Style)FindResource("DashboardTileButton")
            };
            button.Click += clickHandler;
            return button;
        }

        private void ShowDashboardGroups(IEnumerable<ModuleGroupDefinition> groups, RoutedEventHandler clickHandler, int maxColumns = 2)
        {
            var groupList = groups.ToArray();
            var scrollViewer = CreateDashboardScrollViewer();
            var mainPanel = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(0) };
            scrollViewer.Content = mainPanel;

            var filterCard = CreateDashboardCard();
            var filterPanel = new Grid();
            filterPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
            filterPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var searchBox = new TextBox
            {
                Margin = new Thickness(5),
                Height = 42,
                Padding = new Thickness(12, 8, 12, 8),
                FontSize = 16,
                ToolTip = UiText.T("ابحث في هذه الصفحة", "Search this page")
            };

            var groupFilter = new ComboBox
            {
                Margin = new Thickness(5),
                Height = 42,
                FontSize = 16,
                Padding = new Thickness(10, 6, 10, 6)
            };
            groupFilter.Items.Add(new ReportGroupFilterOption(
                UiText.T("كل المجموعات", "All groups"), null));

            foreach (var group in groupList)
            {
                if (!groupFilter.Items.OfType<ReportGroupFilterOption>().Any(x => x.Title == group.Title))
                    groupFilter.Items.Add(new ReportGroupFilterOption(group.Title, group.Title));
            }

            groupFilter.SelectedIndex = 0;
            Grid.SetColumn(searchBox, 0);
            Grid.SetColumn(groupFilter, 1);
            filterPanel.Children.Add(searchBox);
            filterPanel.Children.Add(groupFilter);
            filterCard.Child = filterPanel;
            mainPanel.Children.Add(filterCard);

            var resultsPanel = new StackPanel { Orientation = Orientation.Vertical };
            mainPanel.Children.Add(resultsPanel);

            void RefreshResults()
            {
                resultsPanel.Children.Clear();
                var searchText = searchBox.Text?.Trim() ?? string.Empty;
                var selectedGroup = (groupFilter.SelectedItem as ReportGroupFilterOption)?.GroupTitle;

                foreach (var group in groupList)
                {
                    if (selectedGroup != null && !string.Equals(selectedGroup, group.Title, StringComparison.Ordinal))
                        continue;

                    var matchingActions = group.Actions
                        .Where(action => string.IsNullOrWhiteSpace(searchText)
                            || action.DisplayLabel.Contains(searchText, StringComparison.CurrentCultureIgnoreCase)
                            || (action.Description?.Contains(searchText, StringComparison.CurrentCultureIgnoreCase) ?? false)
                            || group.Title.Contains(searchText, StringComparison.CurrentCultureIgnoreCase))
                        .ToArray();
                    if (matchingActions.Length == 0)
                        continue;

                    var card = CreateDashboardCard();
                    var cardPanel = new StackPanel { Orientation = Orientation.Vertical };
                    cardPanel.Children.Add(CreateDashboardHeader(group.Title));
                    var grid = new UniformGrid
                    {
                        Columns = Math.Max(1, Math.Min(maxColumns, matchingActions.Length)),
                        HorizontalAlignment = HorizontalAlignment.Stretch
                    };

                    foreach (var option in matchingActions)
                    {
                        grid.Children.Add(CreateDashboardButton(option, clickHandler, group.Title, option.Description));
                    }

                    cardPanel.Children.Add(grid);
                    card.Child = cardPanel;
                    resultsPanel.Children.Add(card);
                }

                if (resultsPanel.Children.Count == 0)
                {
                    resultsPanel.Children.Add(new TextBlock
                    {
                        Text = UiText.T("لا توجد نتائج مطابقة.", "No matching items found."),
                        FontSize = 18,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Margin = new Thickness(20),
                        Foreground = Brushes.Gray
                    });
                }
            }

            searchBox.TextChanged += (_, _) => RefreshResults();
            groupFilter.SelectionChanged += (_, _) => RefreshResults();
            RefreshResults();

            MyWorkNavButton.Tag = null;
            MainContent.Content = scrollViewer;
            UiText.ApplyTranslations(scrollViewer);
        }

        private void ShowReportsPage(IReadOnlyList<ModuleGroupDefinition> groups, string? initialCategory = null)
        {
            var scrollViewer = CreateDashboardScrollViewer();
            var mainPanel = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(0) };
            scrollViewer.Content = mainPanel;

            var filterCard = CreateDashboardCard();
            var filterPanel = new StackPanel();

            var searchBox = new TextBox
            {
                Margin = new Thickness(5),
                Height = 42,
                Padding = new Thickness(12, 8, 12, 8),
                FontSize = 16,
                ToolTip = UiText.T("ابحث عن اسم التقرير", "Search by report name")
            };

            filterPanel.Children.Add(searchBox);

            var resultsPanel = new StackPanel { Orientation = Orientation.Vertical };
            // Internal filter value for the favorites tab; cannot clash with a category title.
            const string FavoritesFilter = "\u0001favorites";
            string? selectedGroup = groups.Any(group => group.Title == initialCategory) ? initialCategory : null;
            var prefs = ReportPreferencesStore.Load(_userSession.CurrentUserId ?? 0);
            var reportIndex = new Dictionary<string, (ModuleActionDefinition Action, string GroupTitle)>(StringComparer.Ordinal);
            foreach (var group in groups)
                foreach (var action in group.Actions)
                    reportIndex.TryAdd(GetCanonicalReportKey(action.Key), (action, group.Title));

            Button CreateReportTile(ModuleActionDefinition action, string groupTitle)
            {
                var key = GetCanonicalReportKey(action.Key);
                var isFavorite = prefs.IsFavorite(key);
                var star = new Button
                {
                    Style = (Style)FindResource("ReportStarButton"),
                    ToolTip = isFavorite
                        ? UiText.T("إزالة من المفضلة", "Remove from favorites")
                        : UiText.T("إضافة للمفضلة", "Add to favorites"),
                    Content = new TextBlock
                    {
                        Text = isFavorite ? "" : "",
                        FontFamily = new FontFamily("Segoe MDL2 Assets"),
                        FontSize = 15,
                        Foreground = new SolidColorBrush(isFavorite ? Color.FromRgb(242, 161, 0) : Color.FromRgb(154, 176, 184))
                    }
                };
                star.Click += (_, e) =>
                {
                    // Keep the star click from opening the report.
                    e.Handled = true;
                    prefs.ToggleFavorite(key);
                    RefreshResults();
                };

                return CreateDashboardButton(action, (sender, e) =>
                {
                    prefs.MarkOpened(key);
                    DashboardActionButton_Click(sender, e);
                }, groupTitle, ReportDescription(key), star);
            }

            void AddSection(string title, IEnumerable<(ModuleActionDefinition Action, string GroupTitle)> items)
            {
                var list = items.ToArray();
                if (list.Length == 0)
                    return;

                var card = CreateDashboardCard();
                var cardPanel = new StackPanel { Orientation = Orientation.Vertical };
                cardPanel.Children.Add(CreateDashboardHeader(title));
                var grid = new UniformGrid
                {
                    Columns = Math.Max(1, Math.Min(3, list.Length)),
                    HorizontalAlignment = HorizontalAlignment.Stretch
                };
                foreach (var item in list)
                    grid.Children.Add(CreateReportTile(item.Action, item.GroupTitle));
                cardPanel.Children.Add(grid);
                card.Child = cardPanel;
                resultsPanel.Children.Add(card);
            }

            var chips = new WrapPanel();
            void AddChip(string title, string? groupTitle)
            {
                var chip = new RadioButton
                {
                    Content = title,
                    GroupName = "ReportCategories",
                    Style = (Style)FindResource("ReportFilterChip"),
                    IsChecked = groupTitle == selectedGroup
                };
                chip.Checked += (_, _) =>
                {
                    selectedGroup = groupTitle;
                    RefreshResults();
                };
                chips.Children.Add(chip);
            }

            AddChip(UiText.T("الكل", "All"), null);
            AddChip("★ " + UiText.T("المفضلة", "Favorites"), FavoritesFilter);
            foreach (var group in groups)
                AddChip(group.Title, group.Title);
            filterPanel.Children.Add(chips);
            filterCard.Child = filterPanel;
            mainPanel.Children.Add(filterCard);
            mainPanel.Children.Add(resultsPanel);

            void RefreshResults()
            {
                resultsPanel.Children.Clear();

                var searchText = searchBox.Text?.Trim() ?? string.Empty;

                if (selectedGroup == FavoritesFilter)
                {
                    AddSection(UiText.T("المفضلة", "Favorites"), prefs.Favorites
                        .Where(reportIndex.ContainsKey)
                        .Select(key => reportIndex[key])
                        .Where(item => string.IsNullOrWhiteSpace(searchText)
                            || item.Action.DisplayLabel.Contains(searchText, StringComparison.CurrentCultureIgnoreCase)));
                    if (resultsPanel.Children.Count == 0)
                    {
                        resultsPanel.Children.Add(new TextBlock
                        {
                            Text = UiText.T("ما في تقارير بالمفضلة. اضغط النجمة على أي تقرير عشان يطلع هون.",
                                "No favorite reports yet. Click the star on any report to add it here."),
                            FontSize = 16,
                            HorizontalAlignment = HorizontalAlignment.Center,
                            Margin = new Thickness(20),
                            Foreground = Brushes.Gray
                        });
                    }
                    return;
                }

                if (selectedGroup == null && string.IsNullOrWhiteSpace(searchText))
                {
                    AddSection(UiText.T("آخر التقارير المفتوحة", "Recently opened"),
                        prefs.Recent.Where(reportIndex.ContainsKey).Select(key => reportIndex[key]));
                }

                foreach (var group in groups)
                {
                    if (selectedGroup != null && !string.Equals(selectedGroup, group.Title, StringComparison.Ordinal))
                        continue;

                    var matchingActions = group.Actions
                        .Where(action => string.IsNullOrWhiteSpace(searchText)
                            || action.DisplayLabel.Contains(searchText, StringComparison.CurrentCultureIgnoreCase)
                            || group.Title.Contains(searchText, StringComparison.CurrentCultureIgnoreCase))
                        .Select(action => (action, group.Title));

                    AddSection(group.Title, matchingActions);
                }

                if (resultsPanel.Children.Count == 0)
                {
                    resultsPanel.Children.Add(new TextBlock
                    {
                        Text = UiText.T("لا توجد تقارير مطابقة.", "No matching reports found."),
                        FontSize = 18,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Margin = new Thickness(20),
                        Foreground = Brushes.Gray
                    });
                }
            }

            searchBox.TextChanged += (_, _) => RefreshResults();
            RefreshResults();

            MyWorkNavButton.Tag = null;
            MainContent.Content = scrollViewer;
            UiText.ApplyTranslations(scrollViewer);
        }

        private sealed record ReportGroupFilterOption(string Title, string? GroupTitle)
        {
            public override string ToString() => Title;
        }

        private async Task ShowDashboardModuleAsync(string moduleKey, RoutedEventHandler clickHandler, int maxColumns = 2)
        {
            _chatScreenKey = moduleKey;
            _chatViewModel?.SetScreenContext(moduleKey);
            var moduleDefinition = await _dashboardModules.GetDefinitionAsync(moduleKey);
            var visibleGroups = new List<ModuleGroupDefinition>();
            foreach (var sourceGroup in moduleDefinition.Groups)
            {
                var group = sourceGroup;
                if (!string.Equals(moduleKey, ReportsDashboardModule.Key, StringComparison.Ordinal))
                {
                    var nonReportActions = group.Actions.Where(action =>
                        !IsReportAction(action.Key) ||
                        string.Equals(moduleKey, DelegatesDashboardModule.Key, StringComparison.Ordinal) || // delegate reports also stay in their own tab
                        (string.Equals(moduleKey, "PurchaseOrders", StringComparison.Ordinal) &&
                         action.Key is "product-sales-average" or "below-min-stock" or "Reports.Purchase") ||
                        (string.Equals(moduleKey, AccountingDashboardModule.Key, StringComparison.Ordinal) &&
                         action.Key == "Accounting.JournalEntries")).ToArray();
                    if (nonReportActions.Length == 0)
                        continue;

                    group = new ModuleGroupDefinition(group.Title, nonReportActions);
                }
                visibleGroups.Add(group);
            }

            ShowDashboardGroups(visibleGroups, clickHandler, maxColumns);
        }

        private async Task<IReadOnlyList<ModuleGroupDefinition>> BuildReportsGroupsAsync()
        {
            var reports = new List<ModuleActionDefinition>();
            var moduleKeys = new[]
            {
                ReportsDashboardModule.Key,
                ProductsDashboardModule.Key,
                SalesDashboardModule.Key,
                AccountingDashboardModule.Key,
                HrDashboardModule.Key, // empty when HR is disabled or not permitted
                "Insurance", // empty when insurance is not permitted
                DelegatesDashboardModule.Key // empty when the delegate system is off or not permitted
            };

            foreach (var moduleKey in moduleKeys)
            {
                var module = await _dashboardModules.GetDefinitionAsync(moduleKey);
                foreach (var group in module.Groups)
                    reports.AddRange(group.Actions.Where(action => IsReportAction(action.Key)));
            }

            // Each report appears once, under its fixed category.
            return reports
                .GroupBy(action => GetCanonicalReportKey(action.Key), StringComparer.Ordinal)
                .Select(same => same.First())
                .GroupBy(action => GetReportCategoryId(GetCanonicalReportKey(action.Key)))
                .OrderBy(category => Array.IndexOf(ReportCategoryOrder, category.Key))
                .Select(category => new ModuleGroupDefinition(ReportCategoryTitle(category.Key), category.ToArray()))
                .ToArray();
        }

        // One-line description under each report tile, by canonical report key.
        private static readonly Dictionary<string, (string Arabic, string English)> ReportDescriptions = new(StringComparer.Ordinal)
        {
            ["cashier-board"] = ("مبيعات ونقدية كل كاشير ووردية", "Sales and cash per cashier and shift"),
            ["current-stock"] = ("الكميات الحالية لكل صنف بالمستودعات", "Current quantity of each item per warehouse"),
            ["stock-movements"] = ("كل حركة دخول وخروج لصنف خلال فترة", "Every in and out movement of an item over a period"),
            ["stock-balance-by-date"] = ("رصيد المخزون كما كان بتاريخ تختاره", "Stock balance as of a date you choose"),
            ["below-min-stock"] = ("الأصناف اللي رصيدها أقل من الحد الأدنى", "Items whose stock is below the minimum"),
            ["inventory-movement-summary"] = ("إجمالي الداخل والخارج لكل صنف خلال فترة", "Total in and out per item over a period"),
            ["stock-valuation"] = ("قيمة المخزون الحالي بسعر التكلفة", "Value of current stock at cost"),
            ["inactive-products"] = ("أصناف ما انباعت من فترة طويلة", "Items not sold for a long time"),
            ["sales-report"] = ("المبيعات خلال فترة حسب الفاتورة", "Sales over a period by invoice"),
            ["product-sales-average"] = ("معدل بيع كل صنف لتقدير الطلب", "Average sales per item to estimate demand"),
            ["purchase-report"] = ("المشتريات خلال فترة حسب المورد والفاتورة", "Purchases over a period by supplier and invoice"),
            ["customer-requests-report"] = ("الأصناف اللي طلبها العملاء ومش متوفرة", "Items customers asked for that were unavailable"),
            ["lost-customers-report"] = ("عملاء ما رجعوا يشتروا من فترة", "Customers who stopped buying"),
            ["invoices-profit"] = ("ربح كل فاتورة بعد التكلفة", "Profit of each invoice after cost"),
            ["product-profit"] = ("ربح كل صنف من المبيعات", "Profit per item from sales"),
            ["cash-flow"] = ("المقبوضات والمدفوعات خلال فترة", "Receipts and payments over a period"),
            ["profit-loss"] = ("الإيرادات والمصاريف وصافي الربح", "Revenue, expenses and net profit"),
            ["credit-sales"] = ("مبيعات الآجل والمبالغ المستحقة", "Credit sales and amounts due"),
            ["discount-summary"] = ("الخصومات اللي انعطت على الفواتير", "Discounts given on invoices"),
            ["item-cost-detail"] = ("تكلفة شراء كل صنف وتغيّرها", "Purchase cost of each item and its changes"),
            ["price-list"] = ("أسعار البيع الحالية لكل الأصناف", "Current selling prices of all items"),
            ["stock-balances"] = ("الفرق بين الجرد الفعلي ورصيد النظام", "Difference between counted and system stock"),
            ["material-movements"] = ("تسويات الزيادة والنقص على المخزون", "Stock increase and decrease adjustments"),
            ["inactive-items"] = ("أصناف راكدة بدون حركة مخزون", "Stagnant items with no stock movement"),
            ["invoice-payment-methods"] = ("توزيع الفواتير حسب طريقة الدفع", "Invoices split by payment method"),
            ["Accounting.TrialBalance"] = ("أرصدة كل الحسابات المدينة والدائنة", "Debit and credit balances of all accounts"),
            ["Accounting.GeneralLedger"] = ("كل القيود على حساب معيّن", "All entries on a selected account"),
            ["Accounting.BalanceSheet"] = ("الأصول والالتزامات وحقوق الملكية", "Assets, liabilities and equity"),
            ["Accounting.CustomerDebts"] = ("المبالغ المستحقة على العملاء", "Amounts owed by customers"),
            ["Accounting.SupplierPayables"] = ("المبالغ المستحقة للموردين", "Amounts owed to suppliers"),
            ["Accounting.PartyBalances"] = ("أرصدة العملاء والموردين", "Customer and supplier balances"),
            ["Accounting.Aging"] = ("المستحق على العملاء وللموردين موزّع حسب عمره بالأيام", "Receivables and payables split by age in days"),
            ["Accounting.VatReport"] = ("ضريبة المبيعات والمشتريات وصافي المستحق للفترة", "Output and input tax and net payable for the period"),
            ["Accounting.CostCenterProfit"] = ("إيرادات ومصاريف وربح كل مركز تكلفة", "Revenue, expenses and profit per cost center"),
            ["Accounting.JournalEntries"] = ("كل القيود المحاسبية مع البحث والعكس", "All journal entries with search and reversal"),
            ["hr-attendance"] = ("سجلات دخول وخروج الموظفين خلال فترة", "Employee check-in and check-out records over a period"),
            ["hr-absence"] = ("الغياب والتأخير والإضافي لكل موظف مقارنة بشفته", "Absence, lateness and overtime per employee against the shift"),
            ["hr-leaves"] = ("الإجازات وأيامها وحالتها خلال فترة", "Leaves, their days and status over a period"),
            ["Delegates.Board"] = ("نشاط كل مندوب في يوم: زيارات، طلبيات، تحصيل، وعهدة", "Each delegate's day: visits, orders, collections and custody"),
            ["Delegates.Performance"] = ("المبيعات والتحصيل مقابل الأهداف والعمولة المحسوبة لفترة", "Sales and collections against targets, with commission, over a period"),
            ["Delegates.VisitsReport"] = ("كل زيارة: الوقت، العميل، النتيجة، والملاحظات", "Every visit: time, customer, outcome and notes"),
            ["Delegates.SalesReport"] = ("فواتير ومرتجعات كل مندوب خلال فترة مع الصافي", "Each delegate's invoices and returns over a period, with the net"),
            ["Insurance.Reports.Sales"] = ("فواتير التأمين وحصة المريض وحصة الشركة", "Insurance invoices with patient and insurer shares"),
            ["Insurance.Reports.Companies"] = ("المقدم والمعتمد والمرفوض والمتبقي لكل شركة", "Submitted, approved, rejected and outstanding per company"),
            ["Insurance.Reports.Aging"] = ("المستحق على كل شركة تأمين حسب عمره بالأيام", "What each insurer owes, split by age in days"),
            ["Insurance.Reports.Rejections"] = ("المطالبات المرفوضة أو المخصوم منها مع السبب", "Rejected or reduced claims with the reason"),
            ["Insurance.Reports.Payments"] = ("دفعات شركات التأمين المسجلة على المطالبات", "Insurer payments recorded against claims"),
            ["hr-sessions"] = ("عدد الجلسات والساعات وفروق الجرد لكل موظف", "Sessions, hours and count differences per employee")
        };

        private static string? ReportDescription(string canonicalKey) =>
            ReportDescriptions.TryGetValue(canonicalKey, out var text) ? UiText.T(text.Arabic, text.English) : null;

        // Fixed report categories, in display order.
        private static readonly string[] ReportCategoryOrder = { "trade", "stock", "finance", "hr", "parties", "insurance", "delegates" };

        private static string ReportCategoryTitle(string categoryId) => categoryId switch
        {
            "trade" => UiText.T("المبيعات والمشتريات", "Sales and purchases"),
            "stock" => UiText.T("المخزون والأصناف", "Inventory and items"),
            "finance" => UiText.T("المالية والمحاسبة", "Finance and accounting"),
            "hr" => UiText.T("الموارد البشرية", "Human resources"),
            "delegates" => UiText.T("المندوبون والموزعون", "Delegates and distributors"),
            "insurance" => UiText.T("التأمين", "Insurance"),
            _ => UiText.T("العملاء والموردين", "Customers and suppliers")
        };

        private static string GetReportCategoryId(string canonicalKey) => canonicalKey switch
        {
            "sales-report" or "purchase-report" or "credit-sales" or "invoices-profit" or "discount-summary"
                or "cashier-board" or "product-sales-average" or "invoice-payment-methods" => "trade",
            "product-profit" or "cash-flow" or "profit-loss" => "finance",
            "hr-attendance" or "hr-absence" or "hr-leaves" or "hr-sessions" => "hr",
            "Delegates.Board" or "Delegates.Performance" or "Delegates.VisitsReport" or "Delegates.SalesReport" => "delegates",
            _ when InsuranceReportKeys.IsReport(canonicalKey) => "insurance",
            "customer-requests-report" or "lost-customers-report" or "Accounting.CustomerDebts"
                or "Accounting.SupplierPayables" or "Accounting.PartyBalances" or "Accounting.Aging" => "parties",
            _ when canonicalKey.StartsWith("Accounting.", StringComparison.Ordinal) => "finance",
            _ when canonicalKey.StartsWith("Reports.", StringComparison.Ordinal) => "trade",
            _ => "stock"
        };

        private static bool IsReportAction(string actionKey)
        {
            return ReportCatalog.All.Any(report =>
                       string.Equals(report.Key, actionKey, StringComparison.Ordinal))
                || actionKey.StartsWith("Reports.", StringComparison.Ordinal)
                || InsuranceReportKeys.IsReport(actionKey)
                || actionKey is
                    "Products.PriceList"
                    or "Products.ItemCostDetails"
                    or "Products.ProfitReport"
                    or "Products.InactiveReport"
                    or "Stocks.BalancesReport"
                    or "Stocks.StockMovementsReport"
                    or "Stocks.StockBalanceByDateReport"
                    or "Stocks.InventoryMovementSummary"
                    or "Stocks.LowStockReport"
                    or "Stocks.ExpiringStockReport"
                    or "Stocks.MaterialMovementsReport"
                    or "Accounting.TrialBalance"
                    or "Accounting.GeneralLedger"
                    or "Accounting.BalanceSheet"
                    or "Accounting.CustomerDebts"
                    or "Accounting.SupplierPayables"
                    or "Accounting.PartyBalances"
                    or "Accounting.Aging"
                    or "Accounting.VatReport"
                    or "Accounting.CostCenterProfit"
                    or "Accounting.JournalEntries"
                    or "Delegates.Board"
                    or "Delegates.Performance"
                    or "Delegates.VisitsReport"
                    or "Delegates.SalesReport";
        }

        private static string GetCanonicalReportKey(string actionKey)
        {
            return actionKey switch
            {
                "Products.PriceList" => "price-list",
                "Products.ItemCostDetails" => "item-cost-detail",
                "Products.ProfitReport" => "product-profit",
                "Products.InactiveReport" => "inactive-products",
                "Stocks.BalancesReport" => "current-stock",
                "Stocks.StockMovementsReport" => "stock-movements",
                "Stocks.StockBalanceByDateReport" => "stock-balance-by-date",
                "Stocks.InventoryMovementSummary" => "inventory-movement-summary",
                "Stocks.LowStockReport" => "below-min-stock",
                "Stocks.ExpiringStockReport" => "expiring-stock",
                "Stocks.MaterialMovementsReport" => "material-movements",
                "Reports.Sales" => "sales-report",
                "Reports.Purchase" => "purchase-report",
                "Reports.CreditSales" => "credit-sales",
                "Reports.InvoiceProfit" => "invoices-profit",
                "Reports.ShiftSummary" => "cashier-board",
                "Reports.PaymentsReceipts" => "cash-flow",
                "Reports.InvoicePaymentMethods" => "invoice-payment-methods",
                HrReportKeys.Attendance => "hr-attendance",
                HrReportKeys.Absence => "hr-absence",
                HrReportKeys.Leaves => "hr-leaves",
                HrReportKeys.Sessions => "hr-sessions",
                _ => actionKey
            };
        }
        private async Task RunSidebarNavigationAsync(Func<Task> navigation)
        {
            if (_isSidebarNavigationActive)
                return;

            _isSidebarNavigationActive = true;
            try
            {
                _loadingService.Show();
                await Task.Yield();
                await navigation();
            }
            finally
            {
                _loadingService.Hide();
                _isSidebarNavigationActive = false;
            }
        }

        private async Task RefreshAccountingNavigationAsync()
        {
            AccountingNavButton.Visibility = await _accountingFeatureService.IsEnabledAsync()
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        private async Task RefreshDelegatesNavigationAsync()
        {
            try
            {
                var permissions = ((App)System.Windows.Application.Current).ServiceProvider.GetRequiredService<IPermissionService>();
                DelegatesExpander.Visibility = await _delegateFeatureService.IsEnabledAsync()
                    && permissions.HasPermission("Users.Delegates", PermissionLevel.View)
                    ? Visibility.Visible
                    : Visibility.Collapsed;
            }
            catch
            {
                DelegatesExpander.Visibility = Visibility.Collapsed;
            }
        }

        private async void Delegates_Click(object sender, RoutedEventArgs e) =>
            await RunSidebarNavigationAsync(() => ShowDashboardModuleAsync(DelegatesDashboardModule.Key, DashboardActionButton_Click, 3));

        private Task RefreshEmployeesHrNavigationAsync()
        {
            var permissions = ((App)System.Windows.Application.Current).ServiceProvider.GetRequiredService<IPermissionService>();
            var canAccessGoalsTasks = permissions.HasPermission("GoalsTasks.MyTasks", PermissionLevel.View)
                || permissions.HasPermission("GoalsTasks.TeamTasks", PermissionLevel.View)
                || permissions.HasPermission("GoalsTasks.Goals", PermissionLevel.View);
            GoalsTasksNavButton.Visibility = _moduleState.IsEnabled(GoalsTasksDashboardModule.Key) && canAccessGoalsTasks
                ? Visibility.Visible : Visibility.Collapsed;
            var employeesEnabled = _moduleState.IsEnabled(EmployeesDashboardModule.Key);
            var hrEnabled = _moduleState.IsEnabled(HrDashboardModule.Key);
            EmployeesHrExpander.Visibility = employeesEnabled || hrEnabled
                ? Visibility.Visible
                : Visibility.Collapsed;
            EmployeesListNavButton.Visibility = employeesEnabled ? Visibility.Visible : Visibility.Collapsed;
            HrAttendanceNavButton.Visibility = hrEnabled ? Visibility.Visible : Visibility.Collapsed;
            HrDashboardNavButton.Visibility = hrEnabled ? Visibility.Visible : Visibility.Collapsed;
            HrReportsNavButton.Visibility = hrEnabled ? Visibility.Visible : Visibility.Collapsed;
            return Task.CompletedTask;
        }

        private void RefreshMyProfileNavigation()
        {
            var permissions = ((App)System.Windows.Application.Current).ServiceProvider.GetRequiredService<IPermissionService>();
            MyProfileNavButton.Visibility = _userSession.CurrentUserId is int
                && permissions.HasPermission("Employees.EmployeeProfiles", PermissionLevel.View)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        private DashboardActionContext CreateDashboardActionContext()
        {
            return new DashboardActionContext
            {
                OpenReportWindow = OpenReportWindow,
                RefreshAccountingNavigationAsync = RefreshAccountingNavigationAsync,
                RefreshEmployeesNavigationAsync = RefreshEmployeesHrNavigationAsync
                ,RefreshHrNavigationAsync = RefreshEmployeesHrNavigationAsync
                ,RefreshDelegatesNavigationAsync = RefreshDelegatesNavigationAsync
            };
        }

        private async Task ExecuteDashboardActionAsync(string? actionKey)
        {
            if (string.IsNullOrWhiteSpace(actionKey))
            {
                return;
            }

            try
            {
                if (!_dashboardActions.CanHandle(actionKey))
                {
                    throw new InvalidOperationException($"No dashboard action handler is registered for '{actionKey}'.");
                }

                await _dashboardActions.ExecuteAsync(actionKey, CreateDashboardActionContext());
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"{UiText.T("تعذر تنفيذ الإجراء", "Failed to execute action")} ({actionKey}): {ex.Message}",
                    UiText.T("خطأ", "Error"));
            }
        }

        private async void DashboardActionButton_Click(object sender, RoutedEventArgs e)
        {
            await ExecuteDashboardActionAsync(GetActionKey(sender));
        }

        private void ShowDashboardEmptyState(string message)
        {
            MyWorkNavButton.Tag = null;
            MainContent.Content = new Border
            {
                Background = Brushes.White,
                CornerRadius = new CornerRadius(12),
                Margin = new Thickness(20),
                Padding = new Thickness(30),
                BorderBrush = new SolidColorBrush(Color.FromRgb(220, 220, 220)),
                BorderThickness = new Thickness(1),
                Child = new TextBlock
                {
                    Text = message,
                    FontSize = 22,
                    FontWeight = FontWeights.Bold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
        }

        private async void LogoutBtn_Click(object sender, RoutedEventArgs e)
        {

            var confirmLogout = System.Windows.MessageBox.Show(
                LogoutWarningText() + "\n\n" + UiText.T("هل تريد المتابعة؟", "Do you want to continue?"),
                UiText.T("تسجيل الخروج", "Log out"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning,
                MessageBoxResult.No);
            if (confirmLogout != MessageBoxResult.Yes)
                return;

            if (_userSession.CurrentCashierSession != null)
            {
                var closeSessionWindow = ScopedWindowFactory.Create<CloseCashierSessionWindow>();
                var closeSessionResult = closeSessionWindow.ShowDialog();

                if (closeSessionResult != true)
                    return;
            }

            await CompleteLogoutAndReturnToLoginAsync();
        }

        public async void LogoutAfterSessionClosed()
        {
            await CompleteLogoutAndReturnToLoginAsync();
        }

        private async Task CompleteLogoutAndReturnToLoginAsync()
        {
            var app = (App)System.Windows.Application.Current;
            if (!CloseOtherWindowsForLogout())
            {
                System.Windows.MessageBox.Show(
                    UiText.T("تعذر إغلاق بعض الشاشات لأن فيها عملية جارية. انتظر انتهاءها ثم سجّل الخروج مرة أخرى.",
                             "Some windows could not be closed because an operation is still running. Wait for it to finish, then log out again."),
                    UiText.T("تسجيل الخروج", "Log out"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            if (_userSession.CurrentUserId is int userId)
            {
                try
                {
                    // Own scope = own DbContext, so the check-out never collides with another running query.
                    await using var attendanceScope = app.ServiceProvider.CreateAsyncScope();
                    await attendanceScope.ServiceProvider.GetRequiredService<IHrService>().RecordLogoutAttendanceAsync(userId);
                }
                catch (Exception attendanceException)
                {
                    System.Diagnostics.Debug.WriteLine($"Automatic logout attendance failed: {attendanceException.Message}");
                    System.Windows.MessageBox.Show(
                        UiText.T("تعذر تسجيل الانصراف: ", "Check-out could not be recorded: ") + attendanceException.Message,
                        UiText.T("تنبيه الحضور", "Attendance warning"),
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                }
            }
            _userSession.EndSession();
            // Logout is an intentional dashboard transition. Do not run the
            // application-exit cashier-session prompt while replacing windows.
            _allowDashboardClose = true;
            Hide();

            var login = ScopedWindowFactory.Create<LoginWindow>();
            var loginResult = login.ShowDialog();

            if (loginResult == true)
            {
                var dashboard = ScopedWindowFactory.Create<Dashboard>();
                System.Windows.Application.Current.MainWindow = dashboard;
                dashboard.Show();
                Close();
                return;
            }

            app.Shutdown();
        }

        // Logout must not leave the previous user's windows open for the next user.
        // Returns false when a visible window refused to close (an operation is still running in it).
        private bool CloseOtherWindowsForLogout()
        {
            var appAssembly = typeof(Dashboard).Assembly;
            bool IsOtherAppWindow(Window window) => !ReferenceEquals(window, this) && window.GetType().Assembly == appAssembly;

            foreach (var window in System.Windows.Application.Current.Windows.OfType<Window>().Where(IsOtherAppWindow).ToList())
            {
                try { window.Close(); } catch (InvalidOperationException) { }
            }

            return !System.Windows.Application.Current.Windows.OfType<Window>().Any(window => IsOtherAppWindow(window) && window.IsVisible);
        }

        private async void UsersTableBtn_Click(object sender, RoutedEventArgs e)
        {
            WindowManager.Show<UsersTable>();
        }

        private void CategoriesTableBtn_Click(object sender, RoutedEventArgs e)
        {
            WindowManager.Show<CategoriesTable>();

        }

        private void Button_Click(object sender, RoutedEventArgs e)
        {
            WindowManager.Show<StockIn>();

        }


        private void Button_Click_1(object sender, RoutedEventArgs e)
        {
            WindowManager.Show<CategoriesTable>();

        }
        public async void StocksBtn_Click(object sender, RoutedEventArgs e) =>
            await RunSidebarNavigationAsync(() => ShowDashboardModuleAsync(ProductsDashboardModule.Key, DashboardActionButton_Click));

        private async void POSBtn_Click(object sender, RoutedEventArgs e) =>
            await RunSidebarNavigationAsync(() =>
            {
                var permissions = ((App)System.Windows.Application.Current).ServiceProvider.GetRequiredService<IPermissionService>();
                if (!permissions.HasPermission("Sales.PointOfSale", PermissionLevel.Manage))
                {
                    MessageBox.Show(UiText.T("لا تملك صلاحية تشغيل نقطة البيع.", "You do not have permission to use the point of sale."));
                    return Task.CompletedTask;
                }
                WindowManager.Show<RaccoonWarehouse.Invoices.POS>(WindowSizeType.FullScreen);
                return Task.CompletedTask;
            });

        private async void Button_Click_3(object sender, RoutedEventArgs e) =>
            await RunSidebarNavigationAsync(() => ShowDashboardModuleAsync(CategoriesDashboardModule.Key, DashboardActionButton_Click));


        private void Button_Click_4(object sender, RoutedEventArgs e)
        {
            WindowManager.Show<SubCategoryTable>();
        }

        private async void Receipt_Click(object sender, RoutedEventArgs e)
        {
            await RunSidebarNavigationAsync(() =>
                ShowDashboardModuleAsync(SalesDashboardModule.Key, DashboardActionButton_Click));
        }

        private async void PurchaseOrders_Click(object sender, RoutedEventArgs e) =>
            await RunSidebarNavigationAsync(() => ShowDashboardModuleAsync("PurchaseOrders", DashboardActionButton_Click));

        private void RefreshInsuranceNavigation()
        {
            var permissions = ((App)System.Windows.Application.Current).ServiceProvider.GetRequiredService<IPermissionService>();
            InsuranceExpander.Visibility = RaccoonWarehouse.Domain.Settings.BusinessProfile.OffersInsurance
                && permissions.HasPermission("Insurance.Management", PermissionLevel.View)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        private async void Orders_Click(object sender, RoutedEventArgs e) =>
            await RunSidebarNavigationAsync(() =>
            {
                _unreadPendingCartIds.Clear();
                UpdateOrdersBadge();
                WindowManager.Show<OrdersTable>(WindowSizeType.LargeRectangle);
                return Task.CompletedTask;
            });

        private void Reports_Click(object sender, RoutedEventArgs e) => OpenReports(null);

        private void ReportsCategory_Click(object sender, RoutedEventArgs e) =>
            OpenReports((sender as FrameworkElement)?.Tag as string);

        private async void OpenReports(string? categoryId)
        {
            if (_isLoadingReports)
                return;

            try
            {
                _isLoadingReports = true;
                await RunSidebarNavigationAsync(async () =>
                {
                    var reportGroups = await BuildReportsGroupsAsync();
                    if (reportGroups.Count == 0)
                    {
                        ShowDashboardEmptyState(UiText.T("لا توجد تقارير متاحة لهذا المستخدم.", "There are no reports available for this user."));
                        return;
                    }

                    ShowReportsPage(reportGroups, categoryId == null ? null : ReportCategoryTitle(categoryId));
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show($"{UiText.T("تعذر تحميل قائمة التقارير", "Failed to load report list")}: {ex.Message}", UiText.T("خطأ", "Error"));
            }
            finally
            {
                _isLoadingReports = false;
            }
        }


        private async void Button_Click_6(object sender, RoutedEventArgs e) =>
            await RunSidebarNavigationAsync(() => ShowDashboardModuleAsync(WarehousesDashboardModule.Key, DashboardActionButton_Click));
        private async void Button_Click_2(object sender, RoutedEventArgs e) =>
            await RunSidebarNavigationAsync(() => ShowDashboardModuleAsync(BrandsDashboardModule.Key, DashboardActionButton_Click));

        private async void Button_Click_5(object sender, RoutedEventArgs e) =>
            await RunSidebarNavigationAsync(() => ShowDashboardModuleAsync(SettingsDashboardModule.Key, DashboardActionButton_Click));

        private async void Customers_Click(object sender, RoutedEventArgs e) =>
            await RunSidebarNavigationAsync(() => ShowDashboardModuleAsync(CustomersDashboardModule.Key, DashboardActionButton_Click));

        private async void EmployeesHr_Click(object sender, RoutedEventArgs e)
        {
            await RunSidebarNavigationAsync(() =>
            {
                if (!_moduleState.IsEnabled(EmployeesDashboardModule.Key))
                {
                    MessageBox.Show(UiText.T("نظام الموظفين متوقف حالياً.", "The employees module is currently disabled."));
                    return Task.CompletedTask;
                }

                WindowManager.Show<HrDashboardWindow>(WindowSizeType.LargeRectangle);
                return Task.CompletedTask;
            });
        }

        private async void GoalsTasks_Click(object sender, RoutedEventArgs e)
        {
            await RunSidebarNavigationAsync(async () =>
            {
                if (!_moduleState.IsEnabled(GoalsTasksDashboardModule.Key))
                {
                    MessageBox.Show(UiText.T("وحدة الأهداف والمهام متوقفة حالياً.", "The Goals & Tasks module is currently disabled."));
                    return;
                }

                var permissions = ((App)System.Windows.Application.Current).ServiceProvider.GetRequiredService<IPermissionService>();
                if (permissions.HasPermission("GoalsTasks.TeamTasks", PermissionLevel.View)
                    || permissions.HasPermission("GoalsTasks.MyTasks", PermissionLevel.View))
                {
                    var view = permissions.HasPermission("GoalsTasks.TeamTasks", PermissionLevel.View)
                        ? "GoalsTasks.TeamTasks" : "GoalsTasks.MyTasks";
                    WindowManager.Show<RaccoonWarehouse.GoalsTasks.TasksWindow>(
                        WindowSizeType.LargeRectangle, window => window.ShowForView(view));
                }
                else if (permissions.HasPermission("GoalsTasks.Goals", PermissionLevel.View))
                {
                    WindowManager.Show<RaccoonWarehouse.GoalsTasks.GoalsWindow>(WindowSizeType.LargeRectangle);
                }
            });
        }

        private async void MyWork_Click(object sender, RoutedEventArgs e)
        {
            await RunSidebarNavigationAsync(async () =>
            {
                MyWorkNavButton.Tag = "active";
                MainContent.Content = _myWorkPanel;
                await _myWorkPanel.RefreshAsync();
            });
        }

        private async void MyProfile_Click(object sender, RoutedEventArgs e)
        {
            if (_isSidebarNavigationActive)
                return;

            _isSidebarNavigationActive = true;
            try
            {
                await WindowManager.ShowDialogAsync<EmployeeProfileWindow>(
                    WindowSizeType.LargeRectangle,
                    window => window.InitializeForCurrentUserAsync());
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"{UiText.T("تعذر فتح الملف الشخصي", "Could not open the profile")}: {ex.Message}",
                    UiText.T("خطأ", "Error"));
            }
            finally
            {
                _isSidebarNavigationActive = false;
            }
        }

    private async void Hr_Click(object sender, RoutedEventArgs e) =>
            await RunSidebarNavigationAsync(() =>
            {
                WindowManager.Show<HrDashboardWindow>(WindowSizeType.LargeRectangle);
                return Task.CompletedTask;
            });

        private async void NotificationTest_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var delivered = await _notificationService.PublishAsync(new AppNotificationDto
                {
                    Title = UiText.T("تنبيه تجريبي", "Test notification"),
                    Message = UiText.T("هذا اختبار لعرض التنبيه داخل التطبيق.", "This is a test notification shown inside the app."),
                    Severity = NotificationSeverity.Warning,
                    RecipientRole = UserRole.Admin,
                    CreatedAt = DateTime.Now
                });

                if (!delivered)
                {
                    MessageBox.Show(UiText.T("لا يوجد مستخدم إداري نشط لعرض التنبيه.", "No active admin user is available to receive the notification."), UiText.T("تنبيه", "Alert"));
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"{UiText.T("تعذر إرسال التنبيه التجريبي", "Failed to send the test notification")}: {ex.Message}", UiText.T("خطأ", "Error"));
            }
        }

        private void ChatAssistant_Click(object sender, RoutedEventArgs e) => ToggleChatPanel();

        // ===== Assistant side panel (phase 5A) =====
        private IServiceScope? _chatScope;
        private ChatViewModel? _chatViewModel;
        private ChatPanelPreferences? _chatPreferences;
        private ChatAssistantWindow? _chatWindow;
        private string? _chatScreenKey;

        private ChatPanelPreferences ChatPreferences => _chatPreferences ??= ChatPanelPreferences.Load(_userSession.CurrentUserId);

        // Created on first use, in its own scope (the guard and the assistant service are scoped).
        private ChatViewModel EnsureChatViewModel()
        {
            if (_chatViewModel != null) return _chatViewModel;
            _chatScope = ((App)System.Windows.Application.Current).ServiceProvider.CreateScope();
            _chatViewModel = _chatScope.ServiceProvider.GetRequiredService<ChatViewModel>();
            _chatViewModel.SetScreenContext(_chatScreenKey);
            ChatPanel.DataContext = _chatViewModel;
            return _chatViewModel;
        }

        private bool IsChatPanelOpen => ChatPanelHost.Visibility == Visibility.Visible;

        // ===== Assistant invitation: the panel starts closed, so the floating button pulses and a small
        // bubble invites the user to ask. It stops for this run once the assistant is opened or the bubble is closed.
        private System.Windows.Threading.DispatcherTimer? _chatHintTimer;
        private int _chatHintSeconds;
        private const int ChatHintShowAt = 3, ChatHintHideAt = 13, ChatHintPulseEvery = 60;

        private void StartChatHint()
        {
            if (_chatHintTimer != null) return;
            ChatMotion.Reduce = ChatPreferences.ReduceMotion;
            ChatHintText.Text = UiText.T("عندك سؤال؟ اسألني", "Have a question? Ask me");
            ChatHintCloseButton.ToolTip = UiText.T("إخفاء", "Hide");
            _chatHintTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _chatHintTimer.Tick += (_, _) =>
            {
                _chatHintSeconds++;
                if (ChatFloatingButton.Visibility != Visibility.Visible) return;
                if (_chatHintSeconds == ChatHintShowAt)
                {
                    ChatMotion.Fade(ChatHintBubble, show: true);
                    ChatMotion.Pulse(ChatFloatingButton, beats: 3);
                }
                else if (_chatHintSeconds == ChatHintHideAt)
                {
                    ChatMotion.Fade(ChatHintBubble, show: false);
                }
                else if (_chatHintSeconds > ChatHintHideAt && (_chatHintSeconds - ChatHintHideAt) % ChatHintPulseEvery == 0)
                {
                    ChatMotion.Pulse(ChatFloatingButton, beats: 2);
                }
            };
            _chatHintTimer.Start();
        }

        private void StopChatHint()
        {
            _chatHintTimer?.Stop();
            ChatHintBubble.Visibility = Visibility.Collapsed;
        }

        private void ChatHintBubble_Click(object sender, MouseButtonEventArgs e) => ToggleChatPanel();

        private void ChatHintClose_Click(object sender, RoutedEventArgs e) => StopChatHint();

        private void ToggleChatPanel()
        {
            if (_chatWindow != null) { _chatWindow.Activate(); return; }
            SetChatPanelOpen(!IsChatPanelOpen, save: true);
        }

        private void SetChatPanelOpen(bool open, bool save)
        {
            if (open) EnsureChatViewModel();
            if (open) StopChatHint();
            ChatPanelHost.Visibility = ChatSplitter.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            ChatSplitterColumn.Width = new GridLength(open ? 6 : 0);
            ChatPanelColumn.MinWidth = open ? ChatPanelPreferences.MinWidth : 0;
            ChatPanelColumn.Width = new GridLength(open ? ChatPreferences.Width : 0);
            ChatFloatingButton.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
            if (open) ChatPanel.FocusInput();
            if (save) ChatPreferences.SetOpen(open);
        }

        private void Dashboard_ChatShortcut(object sender, KeyEventArgs e)
        {
            var ctrlSlash = (Keyboard.Modifiers & ModifierKeys.Control) != 0 && e.Key is Key.Oem2 or Key.Divide;
            if (e.Key != Key.F1 && !ctrlSlash) return;
            e.Handled = true;
            ToggleChatPanel();
        }

        private void ChatSplitter_DragCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
        {
            if (IsChatPanelOpen) ChatPreferences.SetWidth(ChatPanelColumn.ActualWidth);
        }

        private void ChatPanel_CloseRequested(object? sender, EventArgs e) => SetChatPanelOpen(false, save: true);

        // Moves the same conversation into a separate window and hides the panel.
        private void ChatPanel_PopOutRequested(object? sender, EventArgs e)
        {
            var viewModel = EnsureChatViewModel();
            SetChatPanelOpen(false, save: true);
            WindowManager.Show<ChatAssistantWindow>(WindowSizeType.MediumRectangle, window =>
            {
                window.Attach(viewModel);
                if (_chatWindow == window) return;
                _chatWindow = window;
                window.Owner ??= this;
                window.Closed += (_, _) => _chatWindow = null;
            });
        }

        private async void PendingOrdersTimer_Tick(object? sender, EventArgs e)
        {
            await PollPendingOrdersAsync();
        }

        private async Task PollPendingOrdersAsync()
        {
            if (_isPollingPendingOrders)
                return;

            _isPollingPendingOrders = true;
            try
            {
                var result = await _boxCartApiService.GetPendingOrdersAsync();
                if (!result.Success || result.Data == null)
                    return;

                var pendingCartIds = result.Data.Orders
                    .Select(order => order.CartId)
                    .ToHashSet();

                if (!_pendingSnapshotInitialized)
                {
                    _knownPendingCartIds.Clear();
                    foreach (var cartId in pendingCartIds)
                    {
                        _knownPendingCartIds.Add(cartId);
                        _unreadPendingCartIds.Add(cartId);
                    }

                    _pendingSnapshotInitialized = true;
                    if (_unreadPendingCartIds.Count > 0)
                    {
                        UpdateOrdersBadge();
                        await PublishPendingOrdersNotificationAsync(_unreadPendingCartIds.Count);
                    }
                    return;
                }

                foreach (var removedCartId in _knownPendingCartIds.Except(pendingCartIds).ToList())
                {
                    _knownPendingCartIds.Remove(removedCartId);
                    _unreadPendingCartIds.Remove(removedCartId);
                }

                var newCartIds = pendingCartIds
                    .Where(cartId => !_knownPendingCartIds.Contains(cartId))
                    .ToList();

                foreach (var cartId in newCartIds)
                {
                    _knownPendingCartIds.Add(cartId);
                    _unreadPendingCartIds.Add(cartId);
                }

                if (newCartIds.Count > 0)
                {
                    UpdateOrdersBadge();
                    await PublishPendingOrdersNotificationAsync(newCartIds.Count);
                }
                else
                {
                    UpdateOrdersBadge();
                }
            }
            finally
            {
                _isPollingPendingOrders = false;
            }
        }

        private async Task PublishPendingOrdersNotificationAsync(int count)
        {
            await _notificationService.PublishAsync(new AppNotificationDto
            {
                Title = UiText.T("طلب جديد", "New order"),
                Message = count == 1
                    ? UiText.T("تم استلام طلب جديد من Panda.", "A new Panda order was received.")
                    : string.Format(
                        UiText.T("تم استلام {0} طلبات جديدة من Panda.", "{0} new Panda orders were received."),
                        count),
                Category = OrderReceivedNotificationCategory,
                Severity = NotificationSeverity.Info,
                CreatedAt = DateTime.Now
            });
        }

        private void UpdateOrdersBadge()
        {
            if (OrdersBadgeBorder == null || OrdersBadgeText == null)
                return;

            var count = _unreadPendingCartIds.Count;
            OrdersBadgeText.Text = count > 99 ? "99+" : count.ToString();
            OrdersBadgeBorder.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void Dashboard_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
        {
            if (_allowDashboardClose || _userSession.CurrentCashierSession == null || _dashboardClosePromptOpen)
                return;

            e.Cancel = true;
            _dashboardClosePromptOpen = true;
            Dispatcher.BeginInvoke(
                new Action(HandleDashboardCloseChoice),
                DispatcherPriority.Background);
        }

        private void HandleDashboardCloseChoice()
        {
            var choice = MessageBox.Show(
                UiText.T(
                    "توجد جلسة الصيدلي مفتوحة. هل تريد إنهاء الجلسة قبل إغلاق البرنامج؟\n\nاختر Yes لإنهاء الجلسة، أو No للإغلاق مع إبقائها مفتوحة.",
                    "There is an open pharmacist session. Do you want to finish the session before closing the application?\n\nChoose Yes to finish the session, or No to close and leave it open."),
                UiText.T("إغلاق البرنامج", "Close application"),
                MessageBoxButton.YesNoCancel,
                MessageBoxImage.Question);

            if (choice == MessageBoxResult.Cancel)
            {
                _dashboardClosePromptOpen = false;
                return;
            }

            if (choice == MessageBoxResult.Yes)
            {
                var closeSessionWindow = ScopedWindowFactory.Create<CloseCashierSessionWindow>();
                if (closeSessionWindow.ShowDialog() != true)
                {
                    _dashboardClosePromptOpen = false;
                    return;
                }
            }

            _allowDashboardClose = true;
            Close();
        }

        private void Dashboard_Closed(object? sender, EventArgs e)
        {
            _pendingOrdersTimer.Stop();
            _pendingOrdersTimer.Tick -= PendingOrdersTimer_Tick;
            StopCheckReminders();
            StopTaskNotifications();
            Closing -= Dashboard_Closing;
            Closed -= Dashboard_Closed;
            PreviewKeyDown -= Dashboard_ChatShortcut;
            _chatWindow?.Close();
            _chatScope?.Dispose();
        }

        private async void Accounting_Click(object sender, RoutedEventArgs e)
        {
            if (!await _accountingFeatureService.IsEnabledAsync())
            {
                MessageBox.Show(UiText.T("نظام المحاسبة متوقف حالياً.", "Accounting is currently disabled."));
                return;
            }

            await RunSidebarNavigationAsync(async () =>
            {
                var moduleDefinition = await _dashboardModules.GetDefinitionAsync(AccountingDashboardModule.Key);
                await ShowDashboardModuleAsync(AccountingDashboardModule.Key, DashboardActionButton_Click);
            });
        }
    }
}
