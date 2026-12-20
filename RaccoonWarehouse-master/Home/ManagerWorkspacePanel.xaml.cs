using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Application.Service.Invoices;
using RaccoonWarehouse.Application.Service.Stocks;
using RaccoonWarehouse.Application.Service.Employees;
using RaccoonWarehouse.Application.Service.PurchaseRequests;
using RaccoonWarehouse.Application.Service.PurchaseOrders;
using RaccoonWarehouse.PurchaseRequests;
using RaccoonWarehouse.PurchaseOrders;
using RaccoonWarehouse.Domain.Reports.Financial.Filters;
using CommunityToolkit.Mvvm.Input;
using RaccoonWarehouse.Core.GoalsTasks;
using RaccoonWarehouse.Core.Modules;
using RaccoonWarehouse.Core.Permissions;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.GoalsTasks;
using RaccoonWarehouse.GoalsTasks;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Navigation;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace RaccoonWarehouse;

public partial class ManagerWorkspacePanel : UserControl
{
    public sealed record Metric(string Label, string Value, string Context, string Glyph,
        string Accent, ICommand? Command)
    {
        public bool Available => Command != null;
    }
    public sealed record ActionItem(string Title, string Subtitle, string IconGlyph, ICommand Command, string Status = "",
        ICommand? Increase = null, ICommand? Decrease = null, string CounterText = "", ICommand? EditCounter = null)
    {
        public Visibility CounterVisibility => Increase != null ? Visibility.Visible : Visibility.Collapsed;
        public string Tint => IconGlyph switch { "\uE823" => "#FDECEC", "\uE7BA" => "#FFF5E6", "\uE716" or "\uE73A" => "#E9FBF7", "\uE9D2" => "#F2EEFB", _ => "#EAF8FE" };
        public string Ink => IconGlyph switch { "\uE823" => "#AD3030", "\uE7BA" => "#986619", "\uE716" or "\uE73A" => "#087E72", "\uE9D2" => "#7154AA", _ => "#007CA9" };
    }
    public sealed record Activity(string Title, string Context);
    public sealed record WorkspaceModel(string Eyebrow, string HeadingTitle, string HeadingSubtitle,
        string PrimaryActionTitle, ICommand PrimaryActionCommand, string SectionAHeading, string SectionBHeading,
        string ActivityHeading, IReadOnlyList<Metric> Metrics, IReadOnlyList<ActionItem> PriorityItems,
        IReadOnlyList<ActionItem> QuickActions, IReadOnlyList<Activity> ActivityItems,
        string PriorityEmptyText, string ActivityEmptyText, string Breadcrumb, string Branch, string CountText,
        string AllText, ICommand AllCommand, ICommand RefreshCommand, string RefreshText, string ShiftLabel, string Hours, string LocalTimeLabel,
        string MyTasksHeading, IReadOnlyList<ActionItem> MyTasks, string MyTasksEmptyText,
        string PosTitle, string PosSubtitle, string PosOpenText, ICommand PosCommand, Visibility PosVisibility);

    private readonly IUserSession _session;
    private readonly IServiceScopeFactory _scopes;

    private readonly IGoalsTasksService _service;
    private readonly IPermissionService _permissions;
    private readonly IModuleStateStore _modules;
    private bool _refreshing;
    public static readonly DependencyProperty IsCompactProperty = DependencyProperty.Register(
        nameof(IsCompact), typeof(bool), typeof(ManagerWorkspacePanel), new PropertyMetadata(false));
    public bool IsCompact { get => (bool)GetValue(IsCompactProperty); set => SetValue(IsCompactProperty, value); }

    public ManagerWorkspacePanel(IGoalsTasksService service, IPermissionService permissions, IModuleStateStore modules, IUserSession session, IServiceScopeFactory scopes)
    {
        _service = service;
        _permissions = permissions;
        _modules = modules;
        _session = session;
        _scopes = scopes;
        InitializeComponent();
        AdminBrandHeader.Visibility = Visibility.Collapsed;
        WorkspaceContent.SizeChanged += (_, e) => IsCompact = e.NewSize.Width < 850;
        var clock = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        clock.Tick += (_, _) => UpdateHeaderClock();
        Loaded += (_, _) => { UpdateHeaderClock(); clock.Start(); };
        Unloaded += (_, _) => clock.Stop();
    }

    public sealed record ClockDisplay(string Time, string Period, string Date);
    public static readonly DependencyProperty ClockProperty = DependencyProperty.Register(
        nameof(Clock), typeof(ClockDisplay), typeof(ManagerWorkspacePanel));
    public ClockDisplay? Clock => (ClockDisplay?)GetValue(ClockProperty);

    private void UpdateHeaderClock()
    {
        var now = DateTime.Now;
        var culture = CultureInfo.GetCultureInfo(UiText.IsEnglish ? "en-US" : "ar-JO");
        var display = new ClockDisplay(now.ToString("hh:mm", CultureInfo.InvariantCulture), now.Hour < 12 ? UiText.T("صباحاً", "AM") : UiText.T("مساءً", "PM"), now.ToString(UiText.IsEnglish ? "dddd, d MMMM yyyy" : "dddd، d MMMM yyyy", culture));
        if (Clock != display) SetValue(ClockProperty, display);
    }

    private bool Can(string area, string module, PermissionLevel level = PermissionLevel.View) =>
        _modules.IsEnabled(module) && _permissions.HasPermission(module, PermissionLevel.View)
        && _permissions.HasPermission(area, level);

    public async Task RefreshAsync()
    {
        if (_refreshing) return;
        _refreshing = true;
        LoadingText.Text = UiText.T("جارٍ تحميل مساحة الإدارة...", "Loading management workspace...");
        RetryButton.Content = UiText.T("إعادة المحاولة", "Retry");
        LoadingPanel.Visibility = Visibility.Visible;
        ErrorPanel.Visibility = Visibility.Collapsed;
        // Clear previous data before querying so a failed refresh never leaves stale metrics visible.
        WorkspaceContent.Content = null;
        try
        {
            bool team = Can("GoalsTasks.TeamTasks", "GoalsTasks");
            bool mine = Can("GoalsTasks.MyTasks", "GoalsTasks");
            string area = team ? "GoalsTasks.TeamTasks" : "GoalsTasks.MyTasks";
            var sessionId = _session.SessionId;
            bool Active() => _session.IsLoggedIn && sessionId == _session.SessionId
                && _session.CurrentRole is UserRole.Admin or UserRole.Manager;
            if (!Active()) return;
            var unavailable = UiText.T("غير متاح", "Unavailable");
            var failed = UiText.T("تعذّر التحميل", "Could not load");
            var branch = "";
            try
            {
                using var scope = _scopes.CreateScope();
                branch = await scope.ServiceProvider.GetRequiredService<IEmployeeWorkspaceService>()
                    .GetMyBranchAsync(UiText.IsEnglish) ?? "";
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }

            IReadOnlyList<WorkTask> tasks = Array.Empty<WorkTask>();
            IReadOnlyList<TaskNotificationView> notifications = Array.Empty<TaskNotificationView>();
            bool tasksLoaded = false, activityFailed = false;
            if (Active() && (team || mine))
            {
                try
                {
                    tasks = await _service.GetTasksAsync(team ? TaskViewScope.Team : TaskViewScope.MyAll);
                    tasksLoaded = true;
                    notifications = await _service.GetNotificationsAsync();
                }
                catch (Exception ex) { activityFailed = true; System.Diagnostics.Debug.WriteLine(ex); }
            }
            var reviews = tasks.Where(t => t.Status == WorkStatus.PendingReview).ToList();
            IReadOnlyList<WorkTask> myTasks = Array.Empty<WorkTask>();
            bool myTasksLoaded = false;
            if (mine && Active())
            {
                try
                {
                    myTasks = await _service.GetTasksAsync(TaskViewScope.MyAssigned);
                    myTasksLoaded = true;
                }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
            }
            var sales = "—";
            var salesNote = unavailable;
            if (Active() && Can("Sales.SalesReports.Sales", "Sales"))
            {
                salesNote = failed;
                try
                {
                    using var scope = _scopes.CreateScope();
                    var today = DateTime.Today;
                    var result = await scope.ServiceProvider.GetRequiredService<IInvoiceService>()
                        .GetSalesReportAsync(new FinancialSummaryFilterDto
                        {
                            From = today, To = today.AddDays(1).AddTicks(-1), IncludeReturns = true
                        });
                    if (result.Success && result.Data.rows != null)
                    {
                        // Same gross sales and completed endpoint orders as SalesReport.
                        var rows = result.Data.rows.Where(x =>
                            string.Equals(x.InvoiceType, nameof(InvoiceType.Sale), StringComparison.OrdinalIgnoreCase)
                            || (string.Equals(x.InvoiceType, nameof(InvoiceType.EndpointOrder), StringComparison.OrdinalIgnoreCase)
                            && (string.Equals(x.Status, nameof(InvoiceStatus.Completed), StringComparison.OrdinalIgnoreCase)
                            || string.Equals(x.Status, nameof(InvoiceStatus.Posted), StringComparison.OrdinalIgnoreCase)))).ToList();
                        sales = rows.Sum(x => x.Total).ToString("N3");
                        salesNote = rows.Count + UiText.T(" فاتورة · حسب عملة النظام", " invoices · system currency");
                    }
                }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
            }
            int? stock = null;
            var stockNote = unavailable;
            if (Active() && Can("Inventory.StockReports.LowStock", "Inventory"))
            {
                stockNote = failed;
                try
                {
                    using var scope = _scopes.CreateScope();
                    var rows = await scope.ServiceProvider.GetRequiredService<IStockReportService>().GetLowStockAsync();
                    stock = rows.Select(x => x.ProductId).Distinct().Count();
                    stockNote = UiText.T("أصناف تحت الحد الأدنى", "Items below minimum stock");
                }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
            }
            if (!Active()) return;
            var metrics = new[]
            {
                new Metric(UiText.T("مبيعات اليوم", "Today’s sales"), sales, salesNote, "\uE719", "#087E72",
                    Can("Sales.SalesReports.Sales", "Sales") ? Report("sales", "Sales.SalesReports.Sales", "Sales") : null),
                new Metric(UiText.T("بانتظار المراجعة", "Pending review"), tasksLoaded ? reviews.Count.ToString() : "—",
                    tasksLoaded ? UiText.T("أعمال أُرسلت للاعتماد", "Submitted for approval") : team || mine ? failed : unavailable, "\uE9D5", "#986619",
                    team || mine ? TaskCommand(area) : null),
                new Metric(UiText.T("تنبيهات المخزون", "Stock alerts"), stock?.ToString() ?? "—", stockNote, "\uE7BA", stock > 0 ? "#BA4040" : "#087E72",
                    Can("Inventory.StockReports.LowStock", "Inventory") ? Report("stock", "Inventory.StockReports.LowStock", "Inventory") : null)
            };
            ICommand Report(string action, string permission, string module) => new RelayCommand(() =>
            {
                if (Active() && Can(permission, module))
                    (Window.GetWindow(this) as Dashboard)?.OpenManagerWorkspaceAction(action);
            });
            var priority = reviews.OrderBy(x => x.DueDate ?? DateTime.MaxValue)
                .Select(x => new ActionItem(x.Title, x.AssignedEmployee?.FullName ?? WorkUi.Status(x.Status),
                    "\uE73A", new AsyncRelayCommand(() => ReviewAsync(x.Id, area)), UiText.T("مراجعة", "Review"))).ToList();
            if (stock > 0)
                priority.Insert(Math.Min(1, priority.Count), new ActionItem(stockNote,
                    UiText.T("متابعة تقرير النواقص", "Open low stock report"), "\uE7BA",
                    Report("stock", "Inventory.StockReports.LowStock", "Inventory"), UiText.T("مخزون", "Stock")));
            bool purchaseLoadFailed = false;
            if (Active() && Can("Purchasing.PurchaseRequests", "Purchasing", PermissionLevel.Manage))
            {
                try
                {
                    using var scope = _scopes.CreateScope();
                    var result = await scope.ServiceProvider.GetRequiredService<IPurchaseRequestService>().GetAllAsync();
                    if (!result.Success) purchaseLoadFailed = true;
                    else foreach (var request in result.Data.Where(x => x.Status == PurchaseRequestStatus.Submitted))
                        priority.Add(new ActionItem(request.RequestNumber, UiText.T("طلب شراء بانتظار الاعتماد", "Purchase request awaiting approval"),
                            "\uE9D2", new RelayCommand(() => SafeOpen(() =>
                            {
                                if (Active() && Can("Purchasing.PurchaseRequests", "Purchasing", PermissionLevel.Manage))
                                    WindowManager.Show<PurchaseRequestApprovalWindow>(WindowSizeType.LargeRectangle, window => window.InitializeForApproval(request.Id));
                            })), UiText.T("مراجعة", "Review")));
                }
                catch (Exception ex) { purchaseLoadFailed = true; System.Diagnostics.Debug.WriteLine(ex); }
            }
            if (Active() && Can("Purchasing.PurchaseOrders", "Purchasing", PermissionLevel.Manage))
            {
                try
                {
                    using var scope = _scopes.CreateScope();
                    var result = await scope.ServiceProvider.GetRequiredService<IPurchaseOrderService>().GetAllAsync();
                    if (!result.Success) purchaseLoadFailed = true;
                    else foreach (var order in result.Data.Where(x => x.Status == PurchaseOrderStatus.Submitted))
                        priority.Add(new ActionItem(order.OrderNumber, UiText.T("أمر شراء بانتظار الاعتماد", "Purchase order awaiting approval"),
                            "\uE9D2", new RelayCommand(() => SafeOpen(() =>
                            {
                                if (Active() && Can("Purchasing.PurchaseOrders", "Purchasing", PermissionLevel.Manage))
                                    WindowManager.Show<PurchaseOrdersWindow>(WindowSizeType.LargeRectangle, window => window.SelectOrder(order.Id));
                            })), UiText.T("مراجعة", "Review")));
                }
                catch (Exception ex) { purchaseLoadFailed = true; System.Diagnostics.Debug.WriteLine(ex); }
            }
            var personalItems = myTasks.Where(x => x.Status is not (WorkStatus.Done or WorkStatus.Cancelled))
                .OrderBy(x => x.DueDate ?? DateTime.MaxValue)
                .Select(x => new ActionItem(x.Title, string.Join(" · ", new[] { WorkUi.Status(x.Status), x.DueDate?.ToString("d") }.Where(s => !string.IsNullOrWhiteSpace(s))),
                    x.DueDate < DateTime.Today ? "\uE823" : "\uE716", new AsyncRelayCommand(() => ReviewAsync(x.Id, "GoalsTasks.MyTasks")), UiText.T("فتح", "Open"),
                    x.IsGoalCounter && x.Goal != null ? new AsyncRelayCommand(() => AdjustCounterAsync(x, 1)) : null,
                    x.IsGoalCounter && x.Goal != null ? new AsyncRelayCommand(() => AdjustCounterAsync(x, -1)) : null,
                    x.IsGoalCounter && x.Goal != null ? $"{x.Goal.CurrentValue:0.##} / {x.Goal.TargetValue:0.##}" : "",
                    x.IsGoalCounter && x.Goal != null ? new AsyncRelayCommand(() => EditCounterAsync(x)) : null)).ToList();
            var actions = new List<ActionItem>();
            var canOpenPos = Can("Sales.PointOfSale", "Sales", PermissionLevel.Manage);
            var posCommand = new RelayCommand(() => (Window.GetWindow(this) as Dashboard)?.OpenManagerWorkspaceAction("pos"),
                () => Active() && Can("Sales.PointOfSale", "Sales", PermissionLevel.Manage));
            if (team || mine) actions.Add(new(team ? UiText.T("مهام الفريق", "Team tasks") : UiText.T("مهامي", "My tasks"),
                "", "\uE716", TaskCommand(area)));
            if (Can("Sales.SalesReports.Sales", "Sales"))
                actions.Add(new(UiText.T("تقارير المبيعات", "Sales reports"), "", "\uE9D2",
                    Report("sales", "Sales.SalesReports.Sales", "Sales")));
            if (Can("Purchasing.PurchaseReports.Purchase", "Purchasing"))
                actions.Add(new(UiText.T("تقرير المشتريات", "Purchase Report"), "", "\uE7BF",
                    Report("purchase-report", "Purchasing.PurchaseReports.Purchase", "Purchasing")));
            if (Can("Sales.SalesReports", "Sales"))
                actions.Add(new(UiText.T("البحث في الورديات", "Search shifts"), "", "\uE917",
                    Report("shift-search", "Sales.SalesReports", "Sales")));
            if (Can("Inventory.StockReports.Balances", "Inventory"))
                actions.Add(new(UiText.T("المخزون الحالي", "Current stock"), "", "\uE8B7",
                    Report("current-stock", "Inventory.StockReports.Balances", "Inventory")));
            var activity = notifications.Take(2).Select(x => new Activity(WorkUi.Message(x.Message),
                x.CreatedDate.ToLocalTime().ToString("dd/MM/yyyy hh:mm tt", System.Globalization.CultureInfo.InvariantCulture))).ToList();
            var refresh = new AsyncRelayCommand(RefreshAsync);
            var assign = Can("GoalsTasks.TeamTasks", "GoalsTasks", PermissionLevel.Manage);
            var shiftLabel = UiText.T("تعذر تحميل الوردية", "Shift unavailable");
            var hours = "";
            try
            {
                using var scope = _scopes.CreateScope();
                var shift = await scope.ServiceProvider.GetRequiredService<IEmployeeWorkspaceService>()
                    .GetMyShiftAsync(DateTime.Now, CancellationToken.None);
                shiftLabel = shift?.ShiftName ?? UiText.T("لا توجد وردية محددة اليوم", "No shift assigned today");
                hours = shift == null ? "" : $"{shift.StartTime:hh\\:mm} – {shift.EndTime:hh\\:mm}";
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
            if (!Active()) return;
            var refreshText = UiText.T("تحديث", "Refresh");
            var appearance = (Window.GetWindow(this) as Dashboard)?.WelcomeAppearance ?? new RaccoonWarehouse.Domain.Settings.DashboardAppearance();
            WorkspaceContent.Content = new WorkspaceModel(
                UiText.T("مساحة عملي", "My Work"),
                UiText.T(appearance.WelcomeTitleArabic, appearance.WelcomeTitleEnglish)
            .Replace("{0}", _session.CurrentUser?.Name ?? UiText.T("زميلنا", "colleague")),
                UiText.T(appearance.WelcomeSubtitleArabic, appearance.WelcomeSubtitleEnglish)
                    .Replace("{0}", _session.CurrentUser?.Name ?? UiText.T("زميلنا", "colleague")),
                assign ? UiText.T("＋  إسناد مهمة", "＋  Assign task") : refreshText,
                assign ? new AsyncRelayCommand(AssignAsync) : refresh,
                UiText.T("يحتاج قرارك", "Needs your decision"), UiText.T("روابطك السريعة", "Quick links"),
                UiText.T("آخر مستجدات الفريق", "Latest team updates"), metrics, priority, actions, activity,
                purchaseLoadFailed ? UiText.T("تعذر تحميل بعض طلبات أو أوامر الشراء.", "Some purchase requests or orders could not be loaded.") : priority.Count > 0 ? "" : tasksLoaded ? UiText.T("لا توجد مراجعات معلقة.", "No pending reviews.") : team || mine ? failed : unavailable,
                activity.Count > 0 ? "" : activityFailed ? failed : UiText.T("لا توجد تنبيهات غير مقروءة.", "There are no unread notifications."),
                UiText.T("الرئيسية   /   نظرة عامة", "Home   /   Overview"), branch,
                priority.Count.ToString("00"),
                "", TaskCommand(area), refresh, refreshText, shiftLabel, hours, UiText.T("الوقت الآن", "Local time"),
                UiText.T("مهامي", "My tasks"), personalItems,
                !mine ? unavailable : !myTasksLoaded ? failed : personalItems.Count == 0 ? UiText.T("لا توجد مهام مفتوحة مسندة إليك.", "No open tasks assigned to you.") : "",
                UiText.T("بوينت أوف سيل", "Point of Sale"),
                UiText.T("شاشة البيع جاهزة، ابدأ من هون.", "Your sales screen is one click away."),
                UiText.T("افتح شاشة البيع", "Open point of sale"), posCommand,
                canOpenPos ? Visibility.Visible : Visibility.Collapsed);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            ErrorText.Text = UiText.T("تعذر تحميل مساحة الإدارة. حاول مرة أخرى.", "Could not load the management workspace. Please try again.");
            ErrorPanel.Visibility = Visibility.Visible;
        }
        finally
        {
            LoadingPanel.Visibility = Visibility.Collapsed;
            _refreshing = false;
        }
    }

    private async Task ReviewAsync(int taskId, string area)
    {
        if (Window.GetWindow(this) is not Dashboard owner || !Can(area, "GoalsTasks")) return;
        var id = _session.SessionId;
        await WorkUi.Run(owner, async () =>
        {
            var task = await _service.GetTaskAsync(taskId);
            if (id != _session.SessionId || !owner.IsVisible) return;
            new TaskDetailsWindow(_service, _permissions, _session, task, EditAsync) { Owner = owner }.ShowDialog();
            await RefreshAsync();
        });
    }
    private async Task AdjustCounterAsync(WorkTask task, int delta)
    {
        if (task.Goal == null || Window.GetWindow(this) is not Window owner) return;
        await WorkUi.Run(owner, async () =>
        {
            await _service.AdjustGoalCounterAsync(task.Id, task.Goal.Version, delta);
            await RefreshAsync();
        });
    }
    private async Task EditCounterAsync(WorkTask task)
    {
        if (task.Goal == null || Window.GetWindow(this) is not Window owner) return;
        var value = WorkUi.ReadCounterValue(owner, task.Goal.CurrentValue ?? 0);
        if (!value.HasValue) return;
        await WorkUi.Run(owner, async () =>
        {
            await _service.SetGoalCounterAsync(task.Id, task.Goal.Version, value.Value);
            await RefreshAsync();
        });
    }

    private Task AssignAsync() => EditAsync(null, null);

    private async Task EditAsync(WorkTask? task, WorkTask? parent)
    {
        if (Window.GetWindow(this) is not Dashboard owner || !_session.IsLoggedIn
            || !Can("GoalsTasks.TeamTasks", "GoalsTasks", PermissionLevel.Manage)) return;
        var id = _session.SessionId;
        await WorkUi.Run(owner, async () =>
        {
            var employees = await _service.GetEmployeesAsync();
            var goals = Can("GoalsTasks.Goals", "GoalsTasks") ? await _service.GetGoalsAsync() : Array.Empty<GoalProgress>();
            var tasks = await _service.GetTasksAsync(TaskViewScope.Team);
            if (id != _session.SessionId || !owner.IsVisible) return;
            new TaskEditorWindow(_service, employees, goals, tasks, task, parent) { Owner = owner }.ShowDialog();
            if (task == null && parent == null) await RefreshAsync();
        });
    }

    private ICommand TaskCommand(string area) => new RelayCommand(() => SafeOpen(() =>
        WindowManager.Show<TasksWindow>(WindowSizeType.LargeRectangle, window => window.ShowForView(area))),
        () => Can(area, "GoalsTasks"));

    private void SafeOpen(Action action)
    {
        try { action(); }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            MessageBox.Show(UiText.T("تعذر فتح الشاشة. حاول مرة أخرى.", "Could not open the screen. Please try again."), UiText.T("تنبيه", "Notice"));
        }
    }

    private async void Retry_Click(object sender, RoutedEventArgs e) => await RefreshAsync();
}
