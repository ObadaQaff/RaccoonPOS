using Microsoft.Extensions.DependencyInjection;
using RaccoonWarehouse.Application.Service.Cashers;
using RaccoonWarehouse.Application.Service.HR;
using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Core.Audit;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Navigation;
using RaccoonWarehouse.POS;
using System.Globalization;
using System.Windows;
using System.Windows.Threading;

namespace RaccoonWarehouse.Employees;

/// <summary>HR "today" board: who is in, late, absent or on leave, open cashier sessions and pending leave requests.</summary>
public partial class HrDashboardWindow : Window
{
    private static readonly CultureInfo TimeCulture = CultureInfo.InvariantCulture;

    private readonly IServiceScopeFactory _scopeFactory;
    // Light auto refresh: one read per minute, only while the window is shown.
    private readonly DispatcherTimer _autoRefresh = new() { Interval = TimeSpan.FromSeconds(60) };
    private bool _refreshing;

    public HrDashboardWindow(IServiceScopeFactory scopeFactory)
    {
        _scopeFactory = scopeFactory;
        InitializeComponent();
        ApplyLocalization();

        _autoRefresh.Tick += async (_, _) =>
        {
            if (IsVisible && WindowState != WindowState.Minimized)
                await RefreshAsync();
        };
        Loaded += async (_, _) => { _autoRefresh.Start(); await RefreshAsync(); };
        Activated += async (_, _) => { if (IsLoaded) await RefreshAsync(); };
        Closed += (_, _) => _autoRefresh.Stop();
    }

    private void ApplyLocalization()
    {
        Title = UiText.T("لوحة الموارد البشرية", "HR Dashboard");
        TitleText.Text = UiText.T("لوحة الموارد البشرية — اليوم", "HR Dashboard — Today");
        RefreshDashboardButton.Content = UiText.T("تحديث", "Refresh");
        EmployeesButton.Content = UiText.T("الموظفون", "Employees");
        AttendanceButton.Content = UiText.T("الحضور والانصراف", "Attendance");
        RosterButton.Content = UiText.T("جدول الدوام", "Weekly roster");
        ShiftsButton.Content = UiText.T("قوالب الورديات", "Shift templates");
        HolidaysButton.Content = UiText.T("العطل الرسمية", "Public holidays");
        LeavesButton.Content = UiText.T("إدارة الإجازات", "Leave management");
        PayrollButton.Content = UiText.T("الرواتب", "Payroll");
        ReportsButton.Content = UiText.T("تقارير HR", "HR reports");
        InsideKpiLabel.Text = UiText.T("داخل الدوام الآن", "On duty now");
        LateKpiLabel.Text = UiText.T("متأخرون", "Late");
        AbsentKpiLabel.Text = UiText.T("غائبون", "Absent");
        LeaveKpiLabel.Text = UiText.T("إجازة / عطلة", "Leave / holiday");
        UpcomingKpiLabel.Text = UiText.T("لم يبدأ دوامهم", "Not started yet");
        SessionsKpiLabel.Text = UiText.T("جلسات كاشير مفتوحة", "Open cashier sessions");
        PendingKpiLabel.Text = UiText.T("إجازات بانتظار الموافقة", "Pending leave requests");
        TodayTitle.Text = UiText.T("دوام اليوم", "Today's attendance");
        SessionsTitle.Text = UiText.T("جلسات تحتاج متابعة", "Sessions needing follow-up");
        AllShiftsButton.Content = UiText.T("كل الورديات", "All shifts");
        SessionsGrid.ToolTip = UiText.T("انقر مرتين على جلسة منسية لإغلاقها، أو على جلسة بانتظار الجرد لإدخال الجرد", "Double-click a forgotten session to close it, or one waiting for a count to enter the count");
        PendingTitle.Text = UiText.T("طلبات الإجازة المعلّقة", "Pending leave requests");
        TodayGrid.ToolTip = UiText.T("انقر مرتين لفتح شاشة الحضور", "Double-click to open attendance");
        PendingGrid.ToolTip = UiText.T("انقر مرتين لفتح إدارة الإجازات", "Double-click to open leave management");
        TodayEmployeeColumn.Header = UiText.T("الموظف", "Employee");
        TodayShiftColumn.Header = UiText.T("الوردية", "Shift");
        TodayScheduleColumn.Header = UiText.T("الموعد", "Scheduled");
        TodayInColumn.Header = UiText.T("أول حضور", "First in");
        TodayLateColumn.Header = UiText.T("تأخير (د)", "Late (min)");
        TodayStatusColumn.Header = UiText.T("الحالة", "Status");
        SessionEmployeeColumn.Header = UiText.T("الموظف", "Employee");
        SessionOpenedColumn.Header = UiText.T("فُتحت", "Opened");
        SessionDurationColumn.Header = UiText.T("المدة", "Duration");
        SessionStatusColumn.Header = UiText.T("الحالة", "Status");
        SessionActionColumn.Header = UiText.T("إجراء", "Action");
        PendingEmployeeColumn.Header = UiText.T("الموظف", "Employee");
        PendingTypeColumn.Header = UiText.T("النوع", "Type");
        PendingRangeColumn.Header = UiText.T("الفترة", "Period");
        PendingDaysColumn.Header = UiText.T("الأيام", "Days");
        TodayEmptyText.Text = UiText.T("لا يوجد دوام مجدول أو حضور اليوم.", "No scheduled shifts or attendance today.");
        SessionsEmptyText.Text = UiText.T("لا توجد جلسات مفتوحة أو بانتظار الجرد.", "No open sessions and none waiting for a count.");
        PendingEmptyText.Text = UiText.T("لا توجد طلبات معلّقة.", "No pending requests.");
    }

    private async void RefreshDashboard_Click(object sender, RoutedEventArgs e) => await RefreshAsync();

    private async Task RefreshAsync()
    {
        if (_refreshing)
            return;

        _refreshing = true;
        RefreshDashboardButton.IsEnabled = false;
        try
        {
            // Own scope = own DbContext, so a refresh never collides with another screen's query.
            await using var scope = _scopeFactory.CreateAsyncScope();
            var board = await scope.ServiceProvider.GetRequiredService<IAttendanceDayService>().GetTodayBoardAsync();
            // Administrative close and late count: Manager, HR or Admin only.
            var canAdmin = CashierSessionService.CanAdminClose(scope.ServiceProvider.GetRequiredService<IUserSession>().CurrentRole);
            Render(board, canAdmin);
            SubtitleText.Text = DateTime.Today.ToString("dd/MM/yyyy", TimeCulture)
                + UiText.T(" · الموظفون النشطون: ", " · Active employees: ") + board.ActiveEmployees.ToString(TimeCulture)
                + UiText.T(" · آخر تحديث ", " · Last updated ") + DateTime.Now.ToString("hh:mm:ss tt", TimeCulture);
        }
        catch (Exception ex)
        {
            SubtitleText.Text = UiText.T("تعذر التحديث: ", "Refresh failed: ") + ex.Message;
        }
        finally
        {
            _refreshing = false;
            RefreshDashboardButton.IsEnabled = true;
        }
    }

    private void Render(HrTodayBoardDto board, bool canAdmin)
    {
        var days = board.Days;
        InsideKpiValue.Text = days.Count(d => d.Status == AttendanceDayStatus.Open).ToString(TimeCulture);
        LateKpiValue.Text = days.Count(d => d.LateMinutes > 0).ToString(TimeCulture);
        AbsentKpiValue.Text = days.Count(d => d.Status == AttendanceDayStatus.Absent).ToString(TimeCulture);
        LeaveKpiValue.Text = days.Count(d => d.Status is AttendanceDayStatus.OnLeave or AttendanceDayStatus.Holiday).ToString(TimeCulture);
        UpcomingKpiValue.Text = days.Count(d => d.Status == AttendanceDayStatus.Upcoming).ToString(TimeCulture);

        // The list also holds sessions closed administratively without a count; the counter is open sessions only.
        var forgotten = board.OpenSessions.Count(s => s.IsForgotten);
        var uncounted = board.OpenSessions.Count(s => s.NeedsLateCount);
        SessionsKpiValue.Text = (board.OpenSessions.Count - uncounted).ToString(TimeCulture);
        var sessionsLabel = forgotten > 0
            ? UiText.T($"جلسات مفتوحة · {forgotten} منسية", $"Open sessions · {forgotten} forgotten")
            : UiText.T("جلسات كاشير مفتوحة", "Open cashier sessions");
        if (uncounted > 0)
            sessionsLabel += UiText.T($" · {uncounted} بانتظار الجرد", $" · {uncounted} awaiting count");
        SessionsKpiLabel.Text = sessionsLabel;
        SessionsKpiValue.Foreground = forgotten > 0
            ? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xC6, 0x28, 0x28))
            : new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x14, 0x54, 0x77));
        PendingKpiValue.Text = board.PendingLeaves.Count.ToString(TimeCulture);

        // Problems first: absent, late, then on duty, present, upcoming, leave.
        var todayRows = days
            .Select(d => new TodayRow(d))
            .OrderBy(r => r.SortOrder)
            .ThenBy(r => r.EmployeeName)
            .ToList();
        TodayGrid.ItemsSource = todayRows;
        TodayEmptyText.Visibility = todayRows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var now = DateTime.Now;
        var sessionRows = board.OpenSessions
            .OrderByDescending(s => s.IsForgotten)
            .ThenByDescending(s => s.NeedsLateCount)
            .ThenBy(s => s.OpenedAt)
            .Select(s => new SessionRow(s, now, canAdmin))
            .ToList();
        SessionsGrid.ItemsSource = sessionRows;
        SessionsEmptyText.Visibility = sessionRows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var pendingRows = board.PendingLeaves.Select(l => new PendingRow(l)).ToList();
        PendingGrid.ItemsSource = pendingRows;
        PendingEmptyText.Visibility = pendingRows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void TodayGrid_DoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (TodayGrid.SelectedItem != null)
            WindowManager.Show<HrAttendanceWindow>(WindowSizeType.LargeRectangle);
    }

    private async void SessionAction_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is SessionRow row)
            await RunSessionActionAsync(row);
    }

    private async void SessionsGrid_DoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        // A double-click on the row's own button already ran through SessionAction_Click.
        if (e.OriginalSource is DependencyObject source && FindParent<System.Windows.Controls.Button>(source) != null)
            return;
        if (SessionsGrid.SelectedItem is SessionRow row)
            await RunSessionActionAsync(row);
    }

    private static T? FindParent<T>(DependencyObject? node) where T : DependencyObject
    {
        while (node != null && node is not T)
            node = node is System.Windows.Media.Visual || node is System.Windows.Media.Media3D.Visual3D
                ? System.Windows.Media.VisualTreeHelper.GetParent(node)
                : LogicalTreeHelper.GetParent(node);
        return node as T;
    }

    // Forgotten session -> administrative close; closed without a count -> late count. Own scope per operation.
    private async Task RunSessionActionAsync(SessionRow row)
    {
        if (!row.CanAct)
            return;

        await using var scope = _scopeFactory.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var user = services.GetRequiredService<IUserSession>();
        var audit = services.GetRequiredService<IAuditLogService>();
        var done = row.NeedsLateCount
            ? await SessionAdminDialogs.RunLateCountAsync(
                this, services.GetRequiredService<ICashierSessionSettlementService>(), audit, user, row.Id, row.EmployeeName)
            : await SessionAdminDialogs.RunAdminCloseAsync(
                this, services.GetRequiredService<ICashierSessionService>(), audit, user, row.Id, row.EmployeeName, row.OpenedAt);
        if (done)
            await RefreshAsync();
    }

    private void OpenShiftSearch_Click(object sender, RoutedEventArgs e) => WindowManager.Show<ShiftSearchWindow>(WindowSizeType.LargeRectangle);

    private void PendingGrid_DoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (PendingGrid.SelectedItem != null)
            WindowManager.Show<HrLeaveManagementWindow>(WindowSizeType.LargeRectangle);
    }

    private void OpenEmployees_Click(object sender, RoutedEventArgs e) => WindowManager.Show<EmployeesTable>(WindowSizeType.LargeRectangle);
    private void OpenAttendance_Click(object sender, RoutedEventArgs e) => WindowManager.Show<HrAttendanceWindow>(WindowSizeType.LargeRectangle);
    private void OpenShifts_Click(object sender, RoutedEventArgs e) => WindowManager.Show<ShiftManagementWindow>(WindowSizeType.LargeRectangle);
    private void OpenLeaves_Click(object sender, RoutedEventArgs e) => WindowManager.Show<HrLeaveManagementWindow>(WindowSizeType.LargeRectangle);
    private void OpenReports_Click(object sender, RoutedEventArgs e) => WindowManager.Show<HrReportsWindow>(WindowSizeType.LargeRectangle, w => w.ShowSingleReport(null));
    private void OpenPayroll_Click(object sender, RoutedEventArgs e) => WindowManager.Show<HrPayrollWindow>(WindowSizeType.LargeRectangle);

    private async void OpenRoster_Click(object sender, RoutedEventArgs e)
    {
        new ShiftRosterWindow(_scopeFactory) { Owner = this }.ShowDialog();
        await RefreshAsync();
    }

    private async void OpenHolidays_Click(object sender, RoutedEventArgs e)
    {
        new HrHolidaysWindow(_scopeFactory) { Owner = this }.ShowDialog();
        await RefreshAsync();
    }

    private sealed class TodayRow
    {
        public TodayRow(AttendanceDayDto day)
        {
            EmployeeName = day.EmployeeName;
            ShiftName = day.ShiftName ?? UiText.T("خارج الجدول", "Off roster");
            ScheduleText = day.ScheduledStart is { } start && day.ScheduledEnd is { } end
                ? start.ToString("hh:mm tt", TimeCulture) + " – " + end.ToString("hh:mm tt", TimeCulture)
                : "—";
            FirstInText = day.FirstIn?.ToString("hh:mm tt", TimeCulture) ?? "—";
            LateText = day.LateMinutes > 0 ? day.LateMinutes.ToString(TimeCulture) : "—";

            (StatusText, Tone, SortOrder) = day.Status switch
            {
                AttendanceDayStatus.Absent => (UiText.T("غائب", "Absent"), "bad", 0),
                AttendanceDayStatus.Late => (UiText.T("متأخر", "Late"), "warn", 1),
                AttendanceDayStatus.LateAndEarly => (UiText.T("متأخر وخروج مبكر", "Late and left early"), "warn", 1),
                AttendanceDayStatus.EarlyLeave => (UiText.T("خروج مبكر", "Left early"), "warn", 2),
                AttendanceDayStatus.Open => (UiText.T("داخل الدوام", "On duty"), "good", 3),
                AttendanceDayStatus.Unscheduled => (UiText.T("خارج الجدول", "Off roster"), "info", 4),
                AttendanceDayStatus.Present => (UiText.T("حاضر", "Present"), "good", 5),
                AttendanceDayStatus.Upcoming => (UiText.T("لم يبدأ بعد", "Upcoming"), "muted", 6),
                AttendanceDayStatus.OnLeave => (UiText.T("إجازة", "On leave"), "leave", 7),
                AttendanceDayStatus.Holiday => (UiText.T("عطلة رسمية", "Public holiday"), "leave", 8),
                _ => ("—", "muted", 9)
            };
            // On duty but arrived late: say both.
            if (day.Status == AttendanceDayStatus.Open && day.LateMinutes > 0)
            {
                StatusText = UiText.T("داخل الدوام · متأخر", "On duty · late");
                Tone = "warn";
                SortOrder = 1;
            }
        }

        public string EmployeeName { get; }
        public string ShiftName { get; }
        public string ScheduleText { get; }
        public string FirstInText { get; }
        public string LateText { get; }
        public string StatusText { get; }
        public string Tone { get; }
        public int SortOrder { get; }
    }

    private sealed class SessionRow
    {
        public SessionRow(OpenSessionDto session, DateTime now, bool canAdmin)
        {
            Id = session.Id;
            OpenedAt = session.OpenedAt;
            NeedsLateCount = session.NeedsLateCount;
            EmployeeName = session.EmployeeName;
            OpenedText = session.OpenedAt.Date == now.Date
                ? session.OpenedAt.ToString("hh:mm tt", TimeCulture)
                : session.OpenedAt.ToString("dd/MM hh:mm tt", TimeCulture);
            // A closed session shows its real length; an open one counts up to now.
            var end = session.NeedsLateCount && session.ClosedAt is DateTime closed ? closed : now;
            var span = end > session.OpenedAt ? end - session.OpenedAt : TimeSpan.Zero;
            DurationText = $"{(int)span.TotalHours}:{span.Minutes:00}";
            StatusText = session.NeedsLateCount
                ? UiText.T("بانتظار الجرد", "Awaiting count")
                : session.IsForgotten ? UiText.T("منسية", "Forgotten") : UiText.T("مفتوحة", "Open");
            Tone = session.NeedsLateCount ? "warn" : session.IsForgotten ? "bad" : "good";

            CanAct = canAdmin && (session.IsForgotten || session.NeedsLateCount);
            ActionText = session.NeedsLateCount ? UiText.T("إدخال الجرد", "Enter count") : UiText.T("إغلاق إداري", "Admin close");
            ActionVisibility = CanAct ? Visibility.Visible : Visibility.Collapsed;
        }

        public int Id { get; }
        public DateTime OpenedAt { get; }
        public bool NeedsLateCount { get; }
        public bool CanAct { get; }
        public string ActionText { get; }
        public Visibility ActionVisibility { get; }

        public string EmployeeName { get; }
        public string OpenedText { get; }
        public string DurationText { get; }
        public string StatusText { get; }
        public string Tone { get; }
    }

    private sealed class PendingRow
    {
        public PendingRow(PendingLeaveDto leave)
        {
            EmployeeName = leave.EmployeeName;
            LeaveTypeName = leave.LeaveTypeName;
            RangeText = leave.StartDate.ToString("dd/MM/yyyy", TimeCulture) + " – " + leave.EndDate.ToString("dd/MM/yyyy", TimeCulture);
            DaysText = leave.Days.ToString("0.##", TimeCulture);
        }

        public string EmployeeName { get; }
        public string LeaveTypeName { get; }
        public string RangeText { get; }
        public string DaysText { get; }
    }
}
