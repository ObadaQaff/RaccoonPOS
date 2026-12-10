using RaccoonWarehouse.Application.Service.HR;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Helpers.Localization;
using System.Windows;

namespace RaccoonWarehouse.Employees;

public partial class HrReportsWindow : Window
{
    private readonly IHrService _hr;
    public HrReportsWindow(IHrService hr)
    {
        _hr = hr; InitializeComponent(); FromDate.SelectedDate = DateTime.Today; ToDate.SelectedDate = DateTime.Today; ApplyLocalization(); Loaded += async (_, _) => await RefreshAsync();
    }
    private void ApplyLocalization()
    {
        TitleText.Text = UiText.T("تقارير الموارد البشرية", "HR Reports"); SubtitleText.Text = UiText.T("ملخص الإجازات والحضور والغياب والتأخير حسب الفترة والموظف.", "Leave, attendance, absence and tardiness summaries by period and employee."); RefreshButton.Content = UiText.T("تحديث", "Refresh"); ApplyButton.Content = UiText.T("تطبيق", "Apply"); SearchLabel.Text = UiText.T("الموظف", "Employee"); FromLabel.Text = UiText.T("من تاريخ", "From date"); ToLabel.Text = UiText.T("إلى تاريخ", "To date"); LoadingText.Text = string.Empty; EmptyText.Text = UiText.T("لا توجد بيانات ضمن الفترة المحددة.", "No data for the selected period."); EmployeeSearchBox.ToolTip = UiText.T("ابحث باسم الموظف", "Search by employee name"); TotalLeavesLabel.Text = UiText.T("طلبات الإجازات", "Leave requests"); PendingLeavesLabel.Text = UiText.T("طلبات قيد المراجعة", "Pending requests"); LeaveDaysLabel.Text = UiText.T("أيام الإجازات", "Leave days"); AttendanceRowsLabel.Text = UiText.T("سجلات الحضور", "Attendance records"); LateRowsLabel.Text = UiText.T("سجلات التأخير", "Late records"); LeaveTab.Header = UiText.T("تقرير الإجازات", "Leave report"); AttendanceTab.Header = UiText.T("تقرير الحضور والانصراف", "Attendance report"); SummaryTab.Header = UiText.T("ملخص الغياب والتأخير", "Absence & tardiness summary");
        LeaveEmployeeColumn.Header = UiText.T("الموظف", "Employee"); LeaveTypeColumn.Header = UiText.T("نوع الإجازة", "Leave type"); LeaveFromColumn.Header = UiText.T("من", "From"); LeaveToColumn.Header = UiText.T("إلى", "To"); LeaveDaysColumn.Header = UiText.T("الأيام", "Days"); LeaveStatusColumn.Header = UiText.T("الحالة", "Status"); AttendanceEmployeeColumn.Header = UiText.T("الموظف", "Employee"); AttendanceDateColumn.Header = UiText.T("التاريخ", "Date"); CheckInColumn.Header = UiText.T("الحضور", "Check in"); CheckOutColumn.Header = UiText.T("الانصراف", "Check out"); WorkedHoursColumn.Header = UiText.T("الساعات", "Worked hours"); LateMinutesColumn.Header = UiText.T("دقائق التأخير", "Late minutes"); EarlyLeaveColumn.Header = UiText.T("الخروج المبكر", "Early leave"); AttendanceStatusColumn.Header = UiText.T("الحالة", "Status"); SummaryEmployeeColumn.Header = UiText.T("الموظف", "Employee"); AttendanceDaysColumn.Header = UiText.T("أيام الحضور", "Attendance days"); AbsentDaysColumn.Header = UiText.T("أيام الغياب", "Absent days"); LateCountColumn.Header = UiText.T("مرات التأخير", "Late count"); LateMinutesTotalColumn.Header = UiText.T("إجمالي دقائق التأخير", "Total late minutes"); EarlyLeaveCountColumn.Header = UiText.T("مرات الخروج المبكر", "Early leave count");
    }
    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();
    private async void Search_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) { if (IsLoaded) await RefreshAsync(); }
    private async Task RefreshAsync()
    {
        try
        {
            LoadingText.Text = UiText.T("جاري تحميل التقارير...", "Loading reports..."); EmptyText.Visibility = Visibility.Collapsed;
            var from = (FromDate.SelectedDate ?? DateTime.Today).Date; var to = (ToDate.SelectedDate ?? DateTime.Today).Date;
            if (to < from) { MessageBox.Show(UiText.T("تاريخ النهاية يجب أن يكون بعد تاريخ البداية.", "The end date must be after the start date.")); return; }
            var search = EmployeeSearchBox.Text.Trim(); var leaves = await _hr.GetLeavesAsync(from, to); var attendance = await _hr.GetAttendanceAsync(from, to);
            var filteredLeaves = leaves.Where(x => string.IsNullOrWhiteSpace(search) || (x.Employee?.FullName ?? string.Empty).Contains(search, StringComparison.OrdinalIgnoreCase)).ToList(); var filteredAttendance = attendance.Where(x => string.IsNullOrWhiteSpace(search) || x.EmployeeName.Contains(search, StringComparison.OrdinalIgnoreCase)).ToList();
            LeaveGrid.ItemsSource = filteredLeaves.Select(x => new LeaveReportRow(x.Employee?.FullName ?? UiText.T("غير معروف", "Unknown"), x.LeaveType?.Name ?? UiText.T("غير محدد", "Unspecified"), x.StartDate, x.EndDate, x.Days, GetLeaveStatus(x.Status))).ToList();
            AttendanceGrid.ItemsSource = filteredAttendance.Select(x => new AttendanceReportRow(x.EmployeeName, x.WorkDate, x.CheckIn?.ToString("g") ?? "—", x.CheckOut?.ToString("g") ?? "—", x.WorkedHours, x.LateMinutes, x.EarlyLeaveMinutes, GetAttendanceStatus(x.Status))).ToList();
            SummaryGrid.ItemsSource = filteredAttendance.GroupBy(x => new { x.EmployeeId, x.EmployeeName }).Select(g => new AttendanceSummaryRow(g.Key.EmployeeName, g.Count(), g.Count(x => x.Status == AttendanceStatus.Absent), g.Count(x => x.LateMinutes > 0), g.Sum(x => x.LateMinutes), g.Count(x => x.EarlyLeaveMinutes > 0))).OrderByDescending(x => x.LateMinutes).ThenBy(x => x.EmployeeName).ToList();
            TotalLeavesValue.Text = filteredLeaves.Count.ToString(); PendingLeavesValue.Text = filteredLeaves.Count(x => x.Status == LeaveRequestStatus.Pending).ToString(); LeaveDaysValue.Text = filteredLeaves.Sum(x => x.Days).ToString("0.##"); AttendanceRowsValue.Text = filteredAttendance.Count.ToString(); LateRowsValue.Text = filteredAttendance.Count(x => x.LateMinutes > 0).ToString();
            EmptyText.Visibility = filteredLeaves.Count == 0 && filteredAttendance.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception ex) { MessageBox.Show($"{UiText.T("تعذر تحميل تقارير الموارد البشرية.", "Unable to load HR reports.")}\n{ex.Message}"); }
        finally { LoadingText.Text = string.Empty; }
    }
    private static string GetLeaveStatus(LeaveRequestStatus status) => status switch { LeaveRequestStatus.Approved => UiText.T("مقبولة", "Approved"), LeaveRequestStatus.Rejected => UiText.T("مرفوضة", "Rejected"), LeaveRequestStatus.Cancelled => UiText.T("ملغاة", "Cancelled"), LeaveRequestStatus.Draft => UiText.T("مسودة", "Draft"), _ => UiText.T("قيد المراجعة", "Pending") };
    private static string GetAttendanceStatus(AttendanceStatus status) => status switch { AttendanceStatus.Absent => UiText.T("غائب", "Absent"), AttendanceStatus.Corrected => UiText.T("مصَحح", "Corrected"), _ => UiText.T("حاضر", "Present") };
    private sealed record LeaveReportRow(string EmployeeName, string LeaveTypeName, DateTime StartDate, DateTime EndDate, decimal Days, string StatusText);
    private sealed record AttendanceReportRow(string EmployeeName, DateTime WorkDate, string CheckIn, string CheckOut, decimal WorkedHours, int LateMinutes, int EarlyLeaveMinutes, string StatusText);
    private sealed record AttendanceSummaryRow(string EmployeeName, int AttendanceDays, int AbsentDays, int LateCount, int LateMinutes, int EarlyLeaveCount);
}
