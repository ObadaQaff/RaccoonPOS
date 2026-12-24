using RaccoonWarehouse.Application.Service.Employees;
using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Core.GoalsTasks;
using RaccoonWarehouse.Core.Modules;
using RaccoonWarehouse.Core.Permissions;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.GoalsTasks;
using RaccoonWarehouse.Employees;
using RaccoonWarehouse.GoalsTasks;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Navigation;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace RaccoonWarehouse;

public partial class EmployeeWorkspacePanel : UserControl
{
    private sealed record TaskItem(int Id, string Title, string Description, string StatusText,
        string DueText, Brush Tint, Brush Soft, string OpenText, WorkTask Task)
    {
        public Visibility CounterVisibility => Task.IsGoalCounter && Task.Goal != null ? Visibility.Visible : Visibility.Collapsed;
        public string CounterText => $"{Task.Goal?.CurrentValue:0.##} / {Task.Goal?.TargetValue:0.##}";
    }
    private readonly IGoalsTasksService _tasks;
    private readonly IPermissionService _permissions;
    private readonly IUserSession _session;
    private readonly IModuleStateStore _modules;
    private readonly IEmployeeWorkspaceService _workspace;
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(1) };
    private Window? _host;
    private bool _refreshing;
    private bool _opening;
    private bool _refreshed;
    private DateTime _shiftDate;
    private CancellationTokenSource _lifetime = new();

    public EmployeeWorkspacePanel(IGoalsTasksService tasks, IPermissionService permissions,
        IUserSession session, IModuleStateStore modules, IEmployeeWorkspaceService workspace)
    {
        _tasks = tasks; _permissions = permissions; _session = session; _modules = modules; _workspace = workspace;
        InitializeComponent();
        ApplyText();
        SizeChanged += (_, _) => ApplyLayout();
        _clock.Tick += Clock_Tick;
        Loaded += Panel_Loaded;
        Unloaded += Panel_Unloaded;
    }

    private bool CanReadTasks => _session.IsLoggedIn && _modules.IsEnabled("GoalsTasks")
        && _permissions.HasPermission("GoalsTasks", PermissionLevel.View)
        && _permissions.HasPermission("GoalsTasks.MyTasks", PermissionLevel.View);

    private void ApplyText()
    {
        TitleText.Text = UiText.T("مساحة عملي", "My Work");
        ApplyWelcome((Window.GetWindow(this) as Dashboard)?.WelcomeAppearance ?? new RaccoonWarehouse.Domain.Settings.DashboardAppearance());
        TimeLabel.Text = UiText.T("الوقت الآن", "Local time");
        PosTitle.Text = UiText.T("بوينت أوف سيل", "Point of sale");
        PosSubtitle.Text = UiText.T("شاشة البيع جاهزة، ابدأ من هون.", "Your sales screen is one click away.");
        PosOpenText.Text = UiText.T("افتح شاشة البيع", "Open point of sale");
        PosKicker.Text = UiText.T("نقطة البيع", "POINT OF SALE");
        TasksTitle.Text = UiText.T("إدارة مهامي", "Manage my tasks");
        PurchasingTitle.Text = UiText.T("العمليات والتقارير", "Operations & Reports");
        TasksSubtitle.Text = UiText.T("رتّب أولوياتك وتابع إنجازك", "Organize priorities and track your work");
        ProfileTitle.Text = UiText.T("ملفي الشخصي", "My profile");
        ProfileSubtitle.Text = UiText.T("بياناتك وكل ما يخص حسابك", "Your details and account information");
        OpenTasksTitle.Text = UiText.T("مهامك المفتوحة", "Your open tasks");
        OpenTasksSubtitle.Text = UiText.T("كل مهمة بتخلّصها، خطوة لقدّام.", "Every completed task is a step forward.");
        AllTasksButton.Content = UiText.T("كل المهام", "All tasks");
        RefreshButton.ToolTip = UiText.T("تحديث", "Refresh");
        System.Windows.Automation.AutomationProperties.SetName(RefreshButton, UiText.T("تحديث", "Refresh"));
        LogoutText.Text = UiText.T("تسجيل خروج", "Log out");
        LoadingText.Text = UiText.T("جارٍ تحميل المهام...", "Loading work items...");
        RetryButton.Content = UiText.T("إعادة المحاولة", "Retry");
        TaskHint.Text = UiText.T("اضغط على المهمة لعرض تفاصيلها", "Select a task to see its details");
        ShiftText.Text = UiText.T("لا توجد وردية محددة اليوم", "No shift assigned today");
        PosButton.ToolTip = UiText.T("لا تملك صلاحية تشغيل نقطة البيع.", "You do not have permission to use the point of sale.");
        UpdateAccess();
        UpdateClock();
    }

    internal void ApplyWelcome(RaccoonWarehouse.Domain.Settings.DashboardAppearance appearance)
    {
        GreetingText.Text = UiText.T(appearance.EmployeeWelcomeTitleArabic ?? appearance.WelcomeTitleArabic, appearance.EmployeeWelcomeTitleEnglish ?? appearance.WelcomeTitleEnglish)
            .Replace("{0}", _session.CurrentUser?.Name ?? UiText.T("زميلنا", "colleague"));
        SubtitleText.Text = UiText.T(appearance.EmployeeWelcomeSubtitleArabic ?? appearance.WelcomeSubtitleArabic, appearance.EmployeeWelcomeSubtitleEnglish ?? appearance.WelcomeSubtitleEnglish)
            .Replace("{0}", _session.CurrentUser?.Name ?? UiText.T("زميلنا", "colleague"));
    }

    private void UpdateAccess()
    {
        PosButton.IsEnabled = !_opening && _session.IsLoggedIn
            && _permissions.HasPermission("Sales.PointOfSale", PermissionLevel.Manage);
        TasksButton.IsEnabled = AllTasksButton.IsEnabled = !_opening && CanReadTasks;
        ProfileButton.IsEnabled = !_opening && _session.IsLoggedIn;
        PurchasingButton.IsEnabled = !_opening && _session.IsLoggedIn;
        if (PosButton.IsEnabled) PosButton.ToolTip = null;
    }

    private async void Panel_Loaded(object sender, RoutedEventArgs e)
    {
        if (_lifetime.IsCancellationRequested) { _lifetime.Dispose(); _lifetime = new(); }
        _host = Window.GetWindow(this);
        if (_host is Dashboard dashboard)
        {
            var canOpenPurchasing = await dashboard.CanOpenEmployeePurchasingAsync();
            PurchasingButton.Visibility = canOpenPurchasing ? Visibility.Visible : Visibility.Collapsed;
            PurchasingRow.Height = canOpenPurchasing ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            PurchasingGap.Height = new GridLength(canOpenPurchasing ? 8 : 0);
        }
        if (_host != null) _host.Activated += Host_Activated;
        _session.Changed += Session_Changed;
        _clock.Start();
        UpdateClock();
        if (!_refreshed) await RefreshAsync();
    }

    private void Panel_Unloaded(object sender, RoutedEventArgs e)
    {
        _clock.Stop();
        _lifetime.Cancel();
        if (_host != null) _host.Activated -= Host_Activated;
        _session.Changed -= Session_Changed;
        _host = null;
        _refreshed = false;
    }

    private async void Host_Activated(object? sender, EventArgs e)
    { if (!_opening) await RefreshAsync(); }

    private void Session_Changed(object? sender, EventArgs e)
    {
        Dispatcher.InvokeAsync(async () =>
        {
            FocusList.ItemsSource = null;
            TaskCount.Text = "—";
            ApplyText();
            if (_session.IsLoggedIn && IsLoaded) await RefreshAsync();
        });
    }

    private void UpdateClock()
    {
        var now = DateTime.Now;
        var culture = CultureInfo.GetCultureInfo(UiText.IsEnglish ? "en-US" : "ar-JO");
        ClockText.Text = now.ToString("hh:mm", CultureInfo.InvariantCulture);
        PeriodText.Text = now.Hour < 12 ? UiText.T("صباحاً", "AM") : UiText.T("مساءً", "PM");
        DateText.Text = now.ToString(UiText.IsEnglish ? "dddd, d MMMM yyyy" : "dddd، d MMMM yyyy", culture);
    }

    private async void Clock_Tick(object? sender, EventArgs e)
    {
        UpdateClock();
        if (_shiftDate != DateTime.Today && !_refreshing && _session.IsLoggedIn) await RefreshAsync();
    }

    private void ApplyLayout()
    {
        // Keep narrow layouts at their natural size and grow toward 118% on wide displays.
        var scale = 1.0 + 0.18 * Math.Clamp((ActualWidth - 800) / (1920 - 800), 0.0, 1.0);
        PageScale.ScaleX = PageScale.ScaleY = scale;

        var layoutWidth = ActualWidth / scale;
        var compact = layoutWidth < 800;
        var narrow = layoutWidth < 560;
        PageContent.Margin = narrow
            ? new Thickness(12, 16, 12, 16)
            : compact
                ? new Thickness(18, 24, 18, 24)
                : new Thickness(36, 32, 36, 32);

        GreetingText.FontSize = narrow ? 24 : compact ? 27 : 31;
        PosTitle.FontSize = narrow ? 22 : compact ? 24 : 27;
        PosButton.MinHeight = narrow ? 190 : compact ? 210 : 240;
        PosButton.Padding = narrow ? new Thickness(16) : compact ? new Thickness(20) : new Thickness(24);
        SecondaryActions.Margin = compact ? new Thickness(0, narrow ? 10 : 14, 0, 0) : new Thickness(0);

        Grid.SetColumnSpan(WelcomePanel, compact ? 2 : 1);
        Grid.SetRow(TimePanel, compact ? 1 : 0);
        Grid.SetColumn(TimePanel, compact ? 0 : 1);
        Grid.SetColumnSpan(TimePanel, compact ? 2 : 1);
        TimePanel.Margin = compact ? new Thickness(0, 24, 0, 0) : new Thickness(24, 0, 0, 0);
        TimePanel.Padding = compact ? new Thickness(0, 16, 0, 0) : new Thickness(28, 0, 28, 0);
        TimePanel.BorderThickness = compact ? new Thickness(0, 1, 0, 0) : new Thickness(1, 0, 0, 0);
        Grid.SetColumnSpan(PosButton, compact ? 3 : 1);
        Grid.SetRow(SecondaryActions, compact ? 1 : 0);
        Grid.SetColumn(SecondaryActions, compact ? 0 : 2);
        Grid.SetColumnSpan(SecondaryActions, compact ? 3 : 1);
    }

    public async Task RefreshAsync()
    {
        if (_refreshing || !_session.IsLoggedIn || _lifetime.IsCancellationRequested) return;
        _refreshing = true;
        _refreshed = true;
        var token = _lifetime.Token;
        var sessionId = _session.SessionId;
        UpdateAccess();
        LoadingPanel.Visibility = Visibility.Visible;
        ErrorPanel.Visibility = EmptyPanel.Visibility = Visibility.Collapsed;
        RefreshButton.IsEnabled = false;
        try
        {
            // Self-service shift failures must not stop POS or task access.
            try
            {
                var shift = await _workspace.GetMyShiftAsync(DateTime.Now, token);
                if (sessionId != _session.SessionId || token.IsCancellationRequested) return;
                _shiftDate = DateTime.Today;
                ShiftText.Text = shift?.ShiftName ?? UiText.T("لا توجد وردية محددة اليوم", "No shift assigned today");
                ShiftHours.Text = shift == null ? "" : $"{shift.StartTime:hh\\:mm} – {shift.EndTime:hh\\:mm}";
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(ex);
                _shiftDate = DateTime.Today;
                ShiftText.Text = UiText.T("تعذر تحميل الوردية", "Shift unavailable");
                ShiftHours.Text = "";
            }
            if (!CanReadTasks)
            {
                FocusList.ItemsSource = null;
                TaskCount.Text = "—";
                EmptyText.Text = _modules.IsEnabled("GoalsTasks")
                    ? UiText.T("لا تملك صلاحية عرض المهام.", "You do not have permission to view tasks.")
                    : UiText.T("وحدة الأهداف والمهام متوقفة حالياً.", "The Goals & Tasks module is currently disabled.");
                EmptyPanel.Visibility = Visibility.Visible;
                return;
            }
            var tasks = await _tasks.GetTasksAsync(TaskViewScope.MyAssigned, ct: token);
            if (sessionId != _session.SessionId || token.IsCancellationRequested) return;
            var open = tasks.Where(x => x.Status is not (WorkStatus.Done or WorkStatus.Cancelled))
                .OrderBy(x => x.DueDate?.Date < DateTime.Today ? 0 : 1)
                .ThenBy(x => x.DueDate ?? DateTime.MaxValue).ThenByDescending(x => x.Priority).ToList();
            TaskCount.Text = open.Count.ToString("00", CultureInfo.InvariantCulture);
            FocusList.ItemsSource = open.Take(8).Select(x =>
            {
                var overdue = x.DueDate?.Date < DateTime.Today;
                var tint = overdue || x.Priority >= WorkPriority.High ? "#986619" : "#007CA9";
                var soft = overdue || x.Priority >= WorkPriority.High ? "#FFF5E6" : "#EAF8FE";
                return new TaskItem(x.Id, x.Title, string.IsNullOrWhiteSpace(x.Description)
                    ? UiText.T("لا يوجد وصف إضافي لهذه المهمة.", "No additional description for this task.") : x.Description,
                    WorkUi.Status(x.Status), x.DueDate is DateTime due
                        ? UiText.T("الاستحقاق: {0}", "Due: {0}").Replace("{0}", due.ToString("d", CultureInfo.CurrentCulture))
                        : UiText.T("بدون موعد", "No due date"),
                    new SolidColorBrush((Color)ColorConverter.ConvertFromString(tint)),
                    new SolidColorBrush((Color)ColorConverter.ConvertFromString(soft)), UiText.T("افتح المهمة", "Open task"), x);
            }).ToList();
            EmptyText.Text = UiText.T("ما عندك مهام مفتوحة حالياً.", "You have no open tasks right now.");
            EmptyPanel.Visibility = open.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (sessionId != _session.SessionId || token.IsCancellationRequested) return;
            FocusList.ItemsSource = null;
            TaskCount.Text = "—";
            ErrorText.Text = ex is WorkValidationException work ? WorkUi.Message(work.Message)
                : UiText.T("تعذر تحميل ملخص المهام. حاول مرة أخرى.", "Could not load the task summary. Please try again.");
            ErrorPanel.Visibility = Visibility.Visible;
            System.Diagnostics.Debug.WriteLine(ex);
        }
        finally
        {
            LoadingPanel.Visibility = Visibility.Collapsed;
            RefreshButton.IsEnabled = true;
            _refreshing = false;
        }
    }

    private async Task OpenAsync(Func<Task> action)
    {
        if (_opening || !_session.IsLoggedIn) return;
        _opening = true; UpdateAccess();
        try { await action(); }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            MessageBox.Show(Window.GetWindow(this), ex is WorkValidationException work ? WorkUi.Message(work.Message)
                : UiText.T("تعذر فتح الشاشة. حاول مرة أخرى.", "Could not open the screen. Please try again."),
                "The System", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { _opening = false; UpdateAccess(); }
    }

    private async void OpenPos_Click(object sender, RoutedEventArgs e) => await OpenAsync(() =>
    {
        if (!_permissions.HasPermission("Sales.PointOfSale", PermissionLevel.Manage)) throw new UnauthorizedAccessException();
        WindowManager.Show<RaccoonWarehouse.Invoices.POS>(WindowSizeType.FullScreen,
            window => window.Owner = Window.GetWindow(this));
        return Task.CompletedTask;
    });

    private async void OpenTasks_Click(object sender, RoutedEventArgs e) => await OpenAsync(() =>
    {
        if (!CanReadTasks) throw new UnauthorizedAccessException();
        WindowManager.Show<TasksWindow>(WindowSizeType.LargeRectangle, window =>
        { window.Owner = Window.GetWindow(this); window.ShowForView("GoalsTasks.MyTasks"); });
        return Task.CompletedTask;
    });

    private async void OpenProfile_Click(object sender, RoutedEventArgs e) => await OpenAsync(async () =>
    {
        await WindowManager.ShowDialogAsync<EmployeeProfileWindow>(WindowSizeType.LargeRectangle, async window =>
        { window.Owner = Window.GetWindow(this); await window.InitializeForCurrentUserAsync(); });
    });

    private async void OpenPurchasing_Click(object sender, RoutedEventArgs e) => await OpenAsync(async () =>
    {
        if (Window.GetWindow(this) is not Dashboard dashboard) return;
        await dashboard.OpenEmployeePurchasingAsync();
    });

    private async void OpenTask_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int id }) return;
        await OpenAsync(async () =>
        {
            if (!CanReadTasks) throw new UnauthorizedAccessException();
            var task = await _tasks.GetTaskAsync(id);
            new TaskDetailsWindow(_tasks, _permissions, _session, task, EditTaskAsync) { Owner = Window.GetWindow(this) }.ShowDialog();
        });
        await RefreshAsync();
    }

    private async Task EditTaskAsync(WorkTask? task, WorkTask? parent)
    {
        var employees = await _tasks.GetEmployeesAsync();
        var goals = _permissions.HasPermission("GoalsTasks.Goals", PermissionLevel.View)
            ? await _tasks.GetGoalsAsync() : Array.Empty<GoalProgress>();
        var tasks = await _tasks.GetTasksAsync(false);
        new TaskEditorWindow(_tasks, employees, goals, tasks, task, parent) { Owner = Window.GetWindow(this) }.ShowDialog();
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();
    private async void CounterPlus_Click(object sender, RoutedEventArgs e) => await AdjustCounterAsync(sender, 1);
    private async void CounterMinus_Click(object sender, RoutedEventArgs e) => await AdjustCounterAsync(sender, -1);
    private async void CounterEdit_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: TaskItem item } || item.Task.Goal == null || Window.GetWindow(this) is not Window owner) return;
        var value = WorkUi.ReadCounterValue(owner, item.Task.Goal.CurrentValue ?? 0);
        if (!value.HasValue) return;
        await WorkUi.Run(owner, async () =>
        {
            await _tasks.SetGoalCounterAsync(item.Id, item.Task.Goal.Version, value.Value);
            await RefreshAsync();
        });
    }
    private async Task AdjustCounterAsync(object sender, int delta)
    {
        if (sender is not Button { Tag: TaskItem item } || item.Task.Goal == null || Window.GetWindow(this) is not Window owner) return;
        await WorkUi.Run(owner, async () =>
        {
            await _tasks.AdjustGoalCounterAsync(item.Id, item.Task.Goal.Version, delta);
            await RefreshAsync();
        });
    }
    private void Logout_Click(object sender, RoutedEventArgs e)
    { if (Window.GetWindow(this) is Dashboard dashboard) dashboard.LogoutFromEmployeeWorkspace(); }
}
