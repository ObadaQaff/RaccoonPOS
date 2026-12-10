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
using RaccoonWarehouse.Reports;
using RaccoonWarehouse.Stocks;
using RaccoonWarehouse.SubCategories;
using RaccoonWarehouse.Units;
using RaccoonWarehouse.Vouchers;
using RaccoonWarehouse.Warehouses;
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
        private readonly MyWorkPanel _myWorkPanel;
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
                ((App)System.Windows.Application.Current).ServiceProvider.GetRequiredService<MyWorkPanel>())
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
            MyWorkPanel myWorkPanel)
        {

            InitializeComponent();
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
            _pendingOrdersTimer.Tick += PendingOrdersTimer_Tick;
            Closing += Dashboard_Closing;
            Closed += Dashboard_Closed;
            Loaded += Dashboard_Loaded;
        }

        private async void Dashboard_Loaded(object sender, RoutedEventArgs e)
        {
            try
            {
                _loadingService.Show();
                UiText.ApplyWindow(this);
                ApplyAppearance(await _appearanceService.GetAsync());
                UpdateEmployeesHrNavigationText();
                PurchaseManagementText.Text = UiText.T("إدارة المشتريات", "Purchase Management");
                await Task.Yield();

                AccountingNavButton.Visibility = await _accountingFeatureService.IsEnabledAsync()
                    ? Visibility.Visible
                    : Visibility.Collapsed;
                await RefreshEmployeesHrNavigationAsync();
                RefreshMyProfileNavigation();

                _knownPendingCartIds.Clear();
                _unreadPendingCartIds.Clear();
                _pendingSnapshotInitialized = false;
                UpdateOrdersBadge();
                MainContent.Content = _myWorkPanel;
                MyWorkNavText.Text = UiText.T("مساحة عملي", "My Work");
                MyProfileNavText.Text = UiText.T("ملفي الشخصي", "My Profile");
                await _myWorkPanel.RefreshAsync();
            }
            finally
            {
                _loadingService.Hide();
            }

            await ShowExpiredLotsAlertAsync();

            if (BoxPendingOrdersPollingEnabled)
            {
                _pendingOrdersTimer.Start();
                await PollPendingOrdersAsync();
            }
        }

        public void ApplyAppearance(DashboardAppearance value)
        {
            DashboardAppearanceService.NormalizeAndValidate(value);
            SetBrushColor("AppSidebarBrush", value.SidebarColor);
            SetBrushColor("AppSidebarHoverBrush", value.SidebarHoverColor);
            SetBrushColor("AppSidebarPressedBrush", value.SidebarPressedColor);
            SetBrushColor("AppPrimaryBrush", value.PrimaryButtonColor);
            SetBrushColor("AppPrimaryDarkBrush", value.PrimaryButtonHoverColor);
            SetGradient("AppDashboardHeroBrush", value.HeaderStartColor, value.HeaderMiddleColor, value.HeaderEndColor);
            SidebarTitleText.Text = value.SidebarTitle;
            SidebarLogo.Source = null;
            SidebarLogo.Visibility = Visibility.Collapsed;
            if (string.IsNullOrWhiteSpace(value.LogoBase64)) return;
            using var stream = new MemoryStream(Convert.FromBase64String(value.LogoBase64));
            var image = new System.Windows.Media.Imaging.BitmapImage();
            image.BeginInit(); image.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad; image.StreamSource = stream; image.EndInit(); image.Freeze();
            SidebarLogo.Source = image;
            SidebarLogo.Visibility = Visibility.Visible;
        }

        private static void SetBrushColor(string key, string value)
        {
            var color = (Color)ColorConverter.ConvertFromString(value)!;
            System.Windows.Application.Current.Resources[key] = new SolidColorBrush(color);
        }

        private void UpdateEmployeesHrNavigationText()
        {
            if (EmployeesHrNavButton.Content is not StackPanel panel)
                return;

            var textBlock = panel.Children.OfType<TextBlock>().FirstOrDefault();
            if (textBlock != null)
                textBlock.Text = UiText.T("الموظفون والموارد البشرية", "Employees & HR");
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
                var role = _userSession.CurrentUser?.Role;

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

        private static Border CreateDashboardButtonContainer()
        {
            return new Border
            {
                CornerRadius = new CornerRadius(8),
                Margin = new Thickness(5),
                Background = (SolidColorBrush)System.Windows.Application.Current.FindResource("AppPrimaryBrush")
            };
        }

        private Button CreateDashboardButton(ModuleActionDefinition option, RoutedEventHandler clickHandler, Border container)
        {
            var button = new Button
            {
                Content = option.DisplayLabel,
                Tag = option.Key,
                Style = (Style)System.Windows.Application.Current.FindResource("PrimaryButtonStyle")
            };

            button.MouseEnter += (s, ev) => container.Background = (SolidColorBrush)System.Windows.Application.Current.FindResource("AppPrimaryDarkBrush");
            button.MouseLeave += (s, ev) => container.Background = (SolidColorBrush)System.Windows.Application.Current.FindResource("AppPrimaryBrush");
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
                        var container = CreateDashboardButtonContainer();
                        container.Child = CreateDashboardButton(option, clickHandler, container);
                        grid.Children.Add(container);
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

            MainContent.Content = scrollViewer;
            UiText.ApplyTranslations(scrollViewer);
        }

        private void ShowReportsPage(IReadOnlyList<ModuleGroupDefinition> groups)
        {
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
                ToolTip = UiText.T("ابحث عن اسم التقرير", "Search by report name")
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

            foreach (var group in groups)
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

                foreach (var group in groups)
                {
                    if (selectedGroup != null && !string.Equals(selectedGroup, group.Title, StringComparison.Ordinal))
                        continue;

                    var matchingActions = group.Actions
                        .Where(action => string.IsNullOrWhiteSpace(searchText)
                            || action.DisplayLabel.Contains(searchText, StringComparison.CurrentCultureIgnoreCase)
                            || group.Title.Contains(searchText, StringComparison.CurrentCultureIgnoreCase))
                        .ToArray();

                    if (matchingActions.Length == 0)
                        continue;

                    var card = CreateDashboardCard();
                    var cardPanel = new StackPanel { Orientation = Orientation.Vertical };
                    cardPanel.Children.Add(CreateDashboardHeader(group.Title));

                    var grid = new UniformGrid
                    {
                        Columns = Math.Max(1, Math.Min(3, matchingActions.Length)),
                        HorizontalAlignment = HorizontalAlignment.Stretch
                    };

                    foreach (var option in matchingActions)
                    {
                        var container = CreateDashboardButtonContainer();
                        container.Child = CreateDashboardButton(option, DashboardActionButton_Click, container);
                        grid.Children.Add(container);
                    }

                    cardPanel.Children.Add(grid);
                    card.Child = cardPanel;
                    resultsPanel.Children.Add(card);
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
            groupFilter.SelectionChanged += (_, _) => RefreshResults();
            RefreshResults();

            MainContent.Content = scrollViewer;
            UiText.ApplyTranslations(scrollViewer);
        }

        private sealed record ReportGroupFilterOption(string Title, string? GroupTitle)
        {
            public override string ToString() => Title;
        }

        private async Task ShowDashboardModuleAsync(string moduleKey, RoutedEventHandler clickHandler, int maxColumns = 2)
        {
            var moduleDefinition = await _dashboardModules.GetDefinitionAsync(moduleKey);
            var visibleGroups = new List<ModuleGroupDefinition>();
            foreach (var sourceGroup in moduleDefinition.Groups)
            {
                var group = sourceGroup;
                if (!string.Equals(moduleKey, ReportsDashboardModule.Key, StringComparison.Ordinal))
                {
                    var nonReportActions = group.Actions.Where(action =>
                        !IsReportAction(action.Key) ||
                        (string.Equals(moduleKey, "PurchaseOrders", StringComparison.Ordinal) &&
                         action.Key is "product-sales-average" or "below-min-stock")).ToArray();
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
            var allGroups = new List<ModuleGroupDefinition>();
            var moduleKeys = new[]
            {
                ReportsDashboardModule.Key,
                ProductsDashboardModule.Key,
                SalesDashboardModule.Key,
                AccountingDashboardModule.Key
            };

            foreach (var moduleKey in moduleKeys)
            {
                var module = await _dashboardModules.GetDefinitionAsync(moduleKey);
                foreach (var group in module.Groups)
                {
                    var reportActions = group.Actions.Where(action => IsReportAction(action.Key)).ToArray();
                    if (reportActions.Length > 0)
                        allGroups.Add(new ModuleGroupDefinition(group.Title, reportActions));
                }
            }

            var deduplicatedGroups = allGroups
                .GroupBy(group => group.Title, StringComparer.Ordinal)
                .Select(group => new ModuleGroupDefinition(
                    group.Key,
                    group.SelectMany(item => item.Actions)
                        .GroupBy(action => GetCanonicalReportKey(action.Key), StringComparer.Ordinal)
                        .Select(actionGroup => actionGroup.First())
                        .ToArray()))
                .Where(group => group.Actions.Count > 0)
                .ToArray();

            var visibleGroups = new List<ModuleGroupDefinition>();
            foreach (var group in deduplicatedGroups)
            {
                visibleGroups.Add(group);
            }

            return visibleGroups;
        }

        private static bool IsReportAction(string actionKey)
        {
            return ReportCatalog.All.Any(report =>
                       string.Equals(report.Key, actionKey, StringComparison.Ordinal))
                || actionKey.StartsWith("Reports.", StringComparison.Ordinal)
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
                    or "Accounting.PartyBalances";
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
                "Reports.CreditSales" => "credit-sales",
                "Reports.InvoiceProfit" => "invoices-profit",
                "Reports.ShiftSummary" => "cashier-board",
                "Reports.PaymentsReceipts" => "cash-flow",
                "Reports.InvoicePaymentMethods" => "invoice-payment-methods",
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

        private Task RefreshEmployeesHrNavigationAsync()
        {
            GoalsTasksNavButton.Visibility = _moduleState.IsEnabled(GoalsTasksDashboardModule.Key)
                ? Visibility.Visible : Visibility.Collapsed;
            EmployeesHrNavButton.Visibility = _moduleState.IsEnabled(EmployeesDashboardModule.Key)
                ? Visibility.Visible
                : Visibility.Collapsed;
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
            var app = (App)System.Windows.Application.Current;

            if (_userSession.CurrentCashierSession != null)
            {
                var closeSessionWindow = app.ServiceProvider.GetRequiredService<CloseCashierSessionWindow>();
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
            if (_userSession.CurrentUserId is int userId)
            {
                try { await _hrService.RecordLogoutAttendanceAsync(userId); } catch (Exception attendanceException) { System.Diagnostics.Debug.WriteLine($"Automatic logout attendance failed: {attendanceException.Message}"); }
            }
            _userSession.EndSession();
            Hide();

            var login = app.ServiceProvider.GetRequiredService<LoginWindow>();
            var loginResult = login.ShowDialog();

            if (loginResult == true)
            {
                var dashboard = app.ServiceProvider.GetRequiredService<Dashboard>();
                System.Windows.Application.Current.MainWindow = dashboard;
                dashboard.Show();
                Close();
                return;
            }

            app.Shutdown();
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

        private async void Insurance_Click(object sender, RoutedEventArgs e) =>
            await RunSidebarNavigationAsync(() => ShowDashboardModuleAsync("Insurance", DashboardActionButton_Click));

        private async void Orders_Click(object sender, RoutedEventArgs e) =>
            await RunSidebarNavigationAsync(() =>
            {
                _unreadPendingCartIds.Clear();
                UpdateOrdersBadge();
                WindowManager.Show<OrdersTable>(WindowSizeType.LargeRectangle);
                return Task.CompletedTask;
            });

        private async void Reports_Click(object sender, RoutedEventArgs e)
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

                    ShowReportsPage(reportGroups);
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

                WindowManager.Show<RaccoonWarehouse.GoalsTasks.TasksWindow>(
                    WindowSizeType.LargeRectangle,
                    window => window.ShowForView("GoalsTasks.MyTasks"));
            });
        }

        private async void MyWork_Click(object sender, RoutedEventArgs e)
        {
            await RunSidebarNavigationAsync(async () =>
            {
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

        private void ChatAssistant_Click(object sender, RoutedEventArgs e)
        {
            WindowManager.Show<RaccoonWarehouse.ChatAssistant.ChatAssistantWindow>(WindowSizeType.MediumRectangle);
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
                    "توجد جلسة كاشير مفتوحة. هل تريد إنهاء الجلسة قبل إغلاق البرنامج؟\n\nاختر Yes لإنهاء الجلسة، أو No للإغلاق مع إبقائها مفتوحة.",
                    "There is an open cashier session. Do you want to finish the session before closing the application?\n\nChoose Yes to finish the session, or No to close and leave it open."),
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
                var app = (App)System.Windows.Application.Current;
                var closeSessionWindow = app.ServiceProvider.GetRequiredService<CloseCashierSessionWindow>();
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
            Closing -= Dashboard_Closing;
            Closed -= Dashboard_Closed;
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
