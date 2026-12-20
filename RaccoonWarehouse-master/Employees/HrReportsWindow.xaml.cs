using RaccoonWarehouse.Application.Service.Cashers;
using RaccoonWarehouse.Application.Service.HR;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Helpers.Localization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RaccoonWarehouse.Helpers.Reports;

namespace RaccoonWarehouse.Employees;

public partial class HrReportsWindow : Window
{
    private readonly IHrService _hr;
    private readonly ICashierSessionService _sessions;
    private readonly IAttendanceDayService _days;
    private List<EmployeeOption> _allEmployees = new();
    private bool _isRefreshing;
    private bool _refreshPending;
    public HrReportsWindow(IHrService hr, ICashierSessionService sessions, IAttendanceDayService days)
    {
        _hr = hr; _sessions = sessions; _days = days; InitializeComponent(); FromDate.SelectedDate = DateTime.Today; ToDate.SelectedDate = DateTime.Today; ApplyLocalization();
        Loaded += async (_, _) =>
        {
            try { _allEmployees = await _days.GetEmployeesAsync(); EmployeeFilter.ItemsSource = _allEmployees; }
            catch (Exception ex) { MessageBox.Show(ex.Message); }
            await RefreshAsync();
        };
    }
    private void ApplyLocalization()
    {
        TitleText.Text = UiText.T("تقارير الموارد البشرية", "HR Reports"); SubtitleText.Text = UiText.T("ملخص الإجازات والحضور والغياب والتأخير حسب الفترة والموظف.", "Leave, attendance, absence and tardiness summaries by period and employee."); RefreshButton.Content = UiText.T("تحديث", "Refresh"); ExportButton.Content = UiText.T("طباعة / تصدير", "Print / Export"); ApplyButton.Content = UiText.T("تطبيق", "Apply"); SearchLabel.Text = UiText.T("الموظف", "Employee"); FromLabel.Text = UiText.T("من تاريخ", "From date"); ToLabel.Text = UiText.T("إلى تاريخ", "To date"); LoadingText.Text = string.Empty; EmptyText.Text = UiText.T("لا توجد بيانات ضمن الفترة المحددة.", "No data for the selected period."); EmployeeFilter.ToolTip = UiText.T("اكتب اسم الموظف واختره من القائمة. امسح الاسم لعرض كل الموظفين.", "Type the employee name and pick it from the list. Clear it to show all employees."); TotalLeavesLabel.Text = UiText.T("طلبات الإجازات", "Leave requests"); PendingLeavesLabel.Text = UiText.T("طلبات قيد المراجعة", "Pending requests"); LeaveDaysLabel.Text = UiText.T("أيام الإجازات", "Leave days"); AttendanceRowsLabel.Text = UiText.T("سجلات الحضور", "Attendance records"); LateRowsLabel.Text = UiText.T("سجلات التأخير", "Late records"); LeaveTab.Header = UiText.T("تقرير الإجازات", "Leave report"); AttendanceTab.Header = UiText.T("تقرير الحضور والانصراف", "Attendance report"); SummaryTab.Header = UiText.T("ملخص الغياب والتأخير", "Absence & tardiness summary");
        LeaveEmployeeColumn.Header = UiText.T("الموظف", "Employee"); LeaveTypeColumn.Header = UiText.T("نوع الإجازة", "Leave type"); LeaveFromColumn.Header = UiText.T("من", "From"); LeaveToColumn.Header = UiText.T("إلى", "To"); LeaveDaysColumn.Header = UiText.T("الأيام", "Days"); LeaveStatusColumn.Header = UiText.T("الحالة", "Status"); AttendanceEmployeeColumn.Header = UiText.T("الموظف", "Employee"); AttendanceDateColumn.Header = UiText.T("التاريخ", "Date"); CheckInColumn.Header = UiText.T("الحضور", "Check in"); CheckOutColumn.Header = UiText.T("الانصراف", "Check out"); WorkedHoursColumn.Header = UiText.T("الساعات", "Worked hours"); LateMinutesColumn.Header = UiText.T("دقائق التأخير", "Late minutes"); EarlyLeaveColumn.Header = UiText.T("الخروج المبكر", "Early leave"); AttendanceStatusColumn.Header = UiText.T("الحالة", "Status"); SummaryEmployeeColumn.Header = UiText.T("الموظف", "Employee"); AttendanceDaysColumn.Header = UiText.T("أيام الحضور", "Attendance days"); AbsentDaysColumn.Header = UiText.T("أيام الغياب", "Absent days"); LateCountColumn.Header = UiText.T("مرات التأخير", "Late count"); LateMinutesTotalColumn.Header = UiText.T("إجمالي دقائق التأخير", "Total late minutes"); EarlyLeaveCountColumn.Header = UiText.T("مرات الخروج المبكر", "Early leave count"); OvertimeColumn.Header = UiText.T("الإضافي", "Overtime");
        SessionsTab.Header = UiText.T("الجلسات حسب الموظف", "Sessions by employee"); SessionsEmployeeColumn.Header = UiText.T("الموظف", "Employee"); SessionsCountColumn.Header = UiText.T("عدد الجلسات", "Sessions"); SessionsHoursColumn.Header = UiText.T("الساعات", "Hours"); SessionsCashDiffColumn.Header = UiText.T("فرق الكاش", "Cash difference"); SessionsVisaDiffColumn.Header = UiText.T("فرق الفيزا", "Visa difference"); SessionsForgottenColumn.Header = UiText.T("جلسات منسية", "Forgotten"); SessionsOpenNowColumn.Header = UiText.T("مفتوحة الآن", "Open now");
    }
    public const string AttendanceReport = "attendance";
    public const string AbsenceReport = "absence";
    public const string LeavesReport = "leaves";
    public const string SessionsReport = "sessions";

    // Opened from a report tile: only that report's tab is shown. null shows every tab.
    // The window can be reused (WindowManager keeps one instance), so every tab is reset first.
    public void ShowSingleReport(string? report)
    {
        var tabs = new (string Key, System.Windows.Controls.TabItem Tab)[] { (LeavesReport, LeaveTab), (AttendanceReport, AttendanceTab), (AbsenceReport, SummaryTab), (SessionsReport, SessionsTab) };
        var selected = tabs.FirstOrDefault(x => x.Key == report).Tab;
        foreach (var (_, tab) in tabs)
            tab.Visibility = selected == null || tab == selected ? Visibility.Visible : Visibility.Collapsed;
        if (selected != null)
            ReportsTabs.SelectedItem = selected;
        var title = selected?.Header?.ToString() ?? UiText.T("تقارير الموارد البشرية", "HR Reports");
        TitleText.Text = title;
        Title = title;
    }
    private void ExportBtn_Click(object sender, RoutedEventArgs e) => AccountingReportExporter.Run(sender, BuildReport, this);

    // Prints/exports the grid of the tab that is open.
    private ReportData BuildReport()
    {
        var tab = ReportsTabs.SelectedItem as System.Windows.Controls.TabItem;
        var grid = tab == AttendanceTab ? AttendanceGrid : tab == SummaryTab ? SummaryGrid : tab == SessionsTab ? SessionsGrid : LeaveGrid;
        return new ReportData { Title = tab?.Header?.ToString() ?? UiText.T("تقارير الموارد البشرية", "HR Reports"), FileName = "HrReport" }
            .AddInfo(UiText.T("الموظف", "Employee"), EmployeeFilter.Text)
            .AddInfo(UiText.T("من تاريخ", "From date"), FromDate.SelectedDate?.ToString("dd/MM/yyyy"))
            .AddInfo(UiText.T("إلى تاريخ", "To date"), ToDate.SelectedDate?.ToString("dd/MM/yyyy"))
            .AddSection(AccountingReportExporter.FromDataGrid(grid));
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();

    // Employee filter: typing only filters the list; the reports reload once an employee is picked
    // (or the name is cleared), so no query runs per keystroke.
    private void EmployeeFilter_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        EmployeeFilter.SelectedItem = null;
        Dispatcher.BeginInvoke(new Action(() => FilterEmployeeList(EmployeeFilter.Text)), System.Windows.Threading.DispatcherPriority.Input);
    }

    private async void EmployeeFilter_KeyUp(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Back && e.Key != Key.Delete)
            return;
        if (string.IsNullOrWhiteSpace(EmployeeFilter.Text))
        {
            EmployeeFilter.ItemsSource = _allEmployees;
            EmployeeFilter.SelectedItem = null;
            EmployeeFilter.IsDropDownOpen = false;
            await RefreshAsync();
            return;
        }
        EmployeeFilter.SelectedItem = null;
        FilterEmployeeList(EmployeeFilter.Text);
    }

    private async void EmployeeFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded && EmployeeFilter.SelectedItem is EmployeeOption)
            await RefreshAsync();
    }

    private void FilterEmployeeList(string text)
    {
        var filtered = _allEmployees.Where(x => x.Name.Contains(text, StringComparison.OrdinalIgnoreCase)).ToList();
        EmployeeFilter.ItemsSource = filtered;
        EmployeeFilter.SelectedItem = null;
        EmployeeFilter.SelectedIndex = -1;
        EmployeeFilter.Text = text;
        EmployeeFilter.IsDropDownOpen = filtered.Count > 0;
        if (EmployeeFilter.Template.FindName("PART_EditableTextBox", EmployeeFilter) is TextBox box)
            box.CaretIndex = box.Text.Length;
    }

    // One load at a time on the window's DbContext; a request during a load runs once afterwards.
    private async Task RefreshAsync()
    {
        if (_isRefreshing) { _refreshPending = true; return; }
        _isRefreshing = true;
        try
        {
            do { _refreshPending = false; await LoadReportsAsync(); } while (_refreshPending);
        }
        finally { _isRefreshing = false; }
    }

    private async Task LoadReportsAsync()
    {
        try
        {
            LoadingText.Text = UiText.T("جاري تحميل التقارير...", "Loading reports..."); EmptyText.Visibility = Visibility.Collapsed;
            var from = (FromDate.SelectedDate ?? DateTime.Today).Date; var to = (ToDate.SelectedDate ?? DateTime.Today).Date;
            if (to < from) { MessageBox.Show(UiText.T("تاريخ النهاية يجب أن يكون بعد تاريخ البداية.", "The end date must be after the start date.")); return; }
            var employeeId = (EmployeeFilter.SelectedItem as EmployeeOption)?.Id; var leaves = await _hr.GetLeavesAsync(from, to); var attendance = await _hr.GetAttendanceAsync(from, to, employeeId);
            var filteredLeaves = leaves.Where(x => employeeId == null || x.EmployeeId == employeeId).ToList(); var filteredAttendance = attendance.ToList();
            LeaveGrid.ItemsSource = filteredLeaves.Select(x => new LeaveReportRow(x.Employee?.FullName ?? UiText.T("غير معروف", "Unknown"), x.LeaveType?.Name ?? UiText.T("غير محدد", "Unspecified"), x.StartDate, x.EndDate, x.Days, GetLeaveStatus(x.Status))).ToList();
            AttendanceGrid.ItemsSource = filteredAttendance.Select(x => new AttendanceReportRow(x.EmployeeName, x.WorkDate, x.CheckIn?.ToString("dd/MM/yyyy hh:mm tt", System.Globalization.CultureInfo.InvariantCulture) ?? "—", x.CheckOut?.ToString("dd/MM/yyyy hh:mm tt", System.Globalization.CultureInfo.InvariantCulture) ?? "—", x.WorkedHours, x.LateMinutes, x.EarlyLeaveMinutes, GetAttendanceStatus(x.Status))).ToList();
            // Compared with the employee's shift (grace, absence, overtime), see AttendanceDayService.
            var days = (await _days.GetDaysAsync(from, to, employeeId)).ToList();
            SummaryGrid.ItemsSource = days.GroupBy(x => new { x.EmployeeId, x.EmployeeName }).Select(g => new AttendanceSummaryRow(g.Key.EmployeeName, g.Count(x => x.RecordCount > 0), g.Count(x => x.Status == AttendanceDayStatus.Absent), g.Count(x => x.LateMinutes > 0), g.Sum(x => x.LateMinutes), g.Count(x => x.EarlyLeaveMinutes > 0), g.Sum(x => x.OvertimeMinutes) / 60m)).Where(x => x.AttendanceDays > 0 || x.AbsentDays > 0).OrderByDescending(x => x.AbsentDays).ThenByDescending(x => x.LateMinutes).ThenBy(x => x.EmployeeName).ToList();
            // Sessions by employee (hours of closed sessions only; "open now" is the current state).
            var sessionRows = (await _sessions.GetEmployeeSessionSummaryAsync(from, to.AddDays(1).AddTicks(-1))).Where(x => employeeId == null || x.EmployeeId == employeeId).ToList();
            SessionsGrid.ItemsSource = sessionRows.Select(x => new SessionReportRow(x.EmployeeName, x.Sessions, x.Hours, x.CashDifference, x.VisaDifference, x.Forgotten, x.OpenNow ? UiText.T("نعم", "Yes") : "—")).ToList();
            TotalLeavesValue.Text = filteredLeaves.Count.ToString(); PendingLeavesValue.Text = filteredLeaves.Count(x => x.Status == LeaveRequestStatus.Pending).ToString(); LeaveDaysValue.Text = filteredLeaves.Sum(x => x.Days).ToString("0.##"); AttendanceRowsValue.Text = filteredAttendance.Count.ToString(); LateRowsValue.Text = days.Count(x => x.LateMinutes > 0).ToString();
            EmptyText.Visibility = filteredLeaves.Count == 0 && filteredAttendance.Count == 0 && sessionRows.Count == 0 && days.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception ex) { MessageBox.Show($"{UiText.T("تعذر تحميل تقارير الموارد البشرية.", "Unable to load HR reports.")}\n{ex.Message}"); }
        finally { LoadingText.Text = string.Empty; }
    }
    private static string GetLeaveStatus(LeaveRequestStatus status) => status switch { LeaveRequestStatus.Approved => UiText.T("مقبولة", "Approved"), LeaveRequestStatus.Rejected => UiText.T("مرفوضة", "Rejected"), LeaveRequestStatus.Cancelled => UiText.T("ملغاة", "Cancelled"), LeaveRequestStatus.Draft => UiText.T("مسودة", "Draft"), _ => UiText.T("قيد المراجعة", "Pending") };
    private static string GetAttendanceStatus(AttendanceStatus status) => status switch { AttendanceStatus.Absent => UiText.T("غائب", "Absent"), AttendanceStatus.Corrected => UiText.T("مصَحح", "Corrected"), _ => UiText.T("حاضر", "Present") };
    private sealed record LeaveReportRow(string EmployeeName, string LeaveTypeName, DateTime StartDate, DateTime EndDate, decimal Days, string StatusText);
    private sealed record AttendanceReportRow(string EmployeeName, DateTime WorkDate, string CheckIn, string CheckOut, decimal WorkedHours, int LateMinutes, int EarlyLeaveMinutes, string StatusText);
    private sealed record SessionReportRow(string EmployeeName, int Sessions, decimal Hours, decimal CashDifference, decimal VisaDifference, int Forgotten, string OpenNowText);
    private sealed record AttendanceSummaryRow(string EmployeeName, int AttendanceDays, int AbsentDays, int LateCount, int LateMinutes, int EarlyLeaveCount, decimal OvertimeHours);
}
