using RaccoonWarehouse.Application.Service.Employees;
using RaccoonWarehouse.Application.Service.HR;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.HR;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Navigation;
using System.Collections.ObjectModel;
using System.Windows;

namespace RaccoonWarehouse.Employees;

public partial class HrDashboardWindow : Window
{
    private readonly IHrService _hr;
    private readonly IEmployeeService _employees;
    private readonly ObservableCollection<AttendanceRowDto> _attendance = new();
    private readonly ObservableCollection<PayrollSummaryDto> _payroll = new();

    public HrDashboardWindow(IHrService hr, IEmployeeService employees)
    {
        _hr = hr; _employees = employees; InitializeComponent(); ApplyLocalization(); AttendanceGrid.ItemsSource = _attendance; PayrollGrid.ItemsSource = _payroll; AttendanceFrom.SelectedDate = DateTime.Today; AttendanceTo.SelectedDate = DateTime.Today; PayrollMonth.SelectedDate = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1); Loaded += async (_, _) => await LoadAsync();
    }

    private void ApplyLocalization()
    {
        TitleText.Text = UiText.T("لوحة الموارد البشرية", "HR Dashboard"); SubtitleText.Text = UiText.T("نظرة شاملة على وضع الموظفين والإجازات والحضور والرواتب.", "A complete overview of employees, leave, attendance and payroll."); RefreshDashboardButton.Content = UiText.T("تحديث اللوحة", "Refresh dashboard"); EmployeesKpiLabel.Text = UiText.T("الموظفون النشطون", "Active employees"); PendingKpiLabel.Text = UiText.T("إجازات بانتظار الموافقة", "Pending leave requests"); TodayLeaveKpiLabel.Text = UiText.T("إجازات اليوم", "Today's leave"); LateKpiLabel.Text = UiText.T("سجلات التأخير", "Late records"); AttendanceKpiLabel.Text = UiText.T("سجلات الحضور", "Attendance records"); ShortcutsTitle.Text = UiText.T("اختصارات الوصول السريع", "Quick access"); EmployeesButton.Content = UiText.T("الموظفون", "Employees"); AttendanceButton.Content = UiText.T("الحضور والانصراف", "Attendance"); LeavesButton.Content = UiText.T("إدارة الإجازات", "Leave management"); ReportsButton.Content = UiText.T("تقارير HR", "HR reports"); PayrollButton.Content = UiText.T("الرواتب", "Payroll"); AttendanceTab.Header = UiText.T("الحضور والانصراف", "Attendance"); LeavesTab.Header = UiText.T("الإجازات", "Leave management"); PayrollTab.Header = UiText.T("الرواتب", "Payroll"); AttendanceRefreshButton.Content = UiText.T("تحديث", "Refresh"); RequestLeaveButton.Content = UiText.T("طلب إجازة", "Request leave"); LeavesRefreshButton.Content = UiText.T("تحديث", "Refresh"); GeneratePayrollButton.Content = UiText.T("إنشاء مسودة", "Generate draft"); PayrollRefreshButton.Content = UiText.T("تحديث", "Refresh"); AttendanceEmployeeId.ToolTip = UiText.T("رقم الموظف اختياري", "Optional employee ID");
        AttendanceEmployeeColumn.Header = UiText.T("الموظف", "Employee"); AttendanceDateColumn.Header = UiText.T("التاريخ", "Date"); CheckInColumn.Header = UiText.T("الحضور", "Check in"); CheckOutColumn.Header = UiText.T("الانصراف", "Check out"); WorkedHoursColumn.Header = UiText.T("الساعات", "Hours"); LateMinutesColumn.Header = UiText.T("التأخير", "Late minutes"); LeaveEmployeeColumn.Header = UiText.T("الموظف", "Employee"); LeaveFromColumn.Header = UiText.T("من", "From"); LeaveToColumn.Header = UiText.T("إلى", "To"); LeaveStatusColumn.Header = UiText.T("الحالة", "Status"); PayrollEmployeeColumn.Header = UiText.T("الموظف", "Employee"); PayrollStatusColumn.Header = UiText.T("الحالة", "Status"); GrossColumn.Header = UiText.T("الإجمالي", "Gross"); NetColumn.Header = UiText.T("الصافي", "Net");
    }

    private async Task LoadAsync() { await LoadAttendanceAsync(); await LoadLeavesAsync(); await LoadPayrollAsync(); await LoadKpisAsync(); }
    private async Task LoadKpisAsync()
    {
        var employees = await _employees.SearchAsync(null); var leaveSummary = await _hr.GetLeaveSummaryAsync(DateTime.Today); var attendance = await _hr.GetAttendanceAsync(DateTime.Today, DateTime.Today); EmployeesKpiValue.Text = employees.Count.ToString(); PendingKpiValue.Text = leaveSummary.PendingCount.ToString(); TodayLeaveKpiValue.Text = leaveSummary.TodayApprovedCount.ToString(); LateKpiValue.Text = attendance.Count(x => x.LateMinutes > 0).ToString(); AttendanceKpiValue.Text = attendance.Count.ToString();
    }
    private async Task LoadAttendanceAsync() { var id = int.TryParse(AttendanceEmployeeId.Text, out var value) ? value : (int?)null; var rows = await _hr.GetAttendanceAsync(AttendanceFrom.SelectedDate ?? DateTime.Today, AttendanceTo.SelectedDate ?? DateTime.Today, id); _attendance.Clear(); foreach (var row in rows) _attendance.Add(row); }
    private async Task LoadLeavesAsync() { LeavesGrid.ItemsSource = await _hr.GetLeavesAsync(AttendanceFrom.SelectedDate ?? DateTime.Today, AttendanceTo.SelectedDate ?? DateTime.Today); }
    private async Task LoadPayrollAsync() { var rows = await _hr.GetPayrollAsync(PayrollMonth.SelectedDate ?? DateTime.Today); _payroll.Clear(); foreach (var row in rows) _payroll.Add(row); }
    private async void RefreshDashboard_Click(object sender, RoutedEventArgs e) => await LoadAsync();
    private async void HrTabs_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (!IsLoaded || e.OriginalSource != HrTabs || HrTabs.SelectedItem != AttendanceTab) return;
        AttendanceFrom.SelectedDate = DateTime.Today; AttendanceTo.SelectedDate = DateTime.Today;
        await LoadAttendanceAsync(); await LoadKpisAsync();
    }
    private async void LoadAttendance_Click(object sender, RoutedEventArgs e) => await LoadAttendanceAsync();
    private async void LoadLeaves_Click(object sender, RoutedEventArgs e) => await LoadLeavesAsync();
    private async void LoadPayroll_Click(object sender, RoutedEventArgs e) => await LoadPayrollAsync();
    private async void RequestLeave_Click(object sender, RoutedEventArgs e) { var window = new LeaveRequestWindow(_hr, _employees) { Owner = this }; await window.InitializeAsync(); if (window.ShowDialog() == true) { await LoadLeavesAsync(); await LoadKpisAsync(); } }
    private async void GeneratePayroll_Click(object sender, RoutedEventArgs e) { var result = await _hr.GeneratePayrollAsync(PayrollMonth.SelectedDate ?? DateTime.Today); if (!result.Success) MessageBox.Show(result.Message); else await LoadPayrollAsync(); }
    private void OpenEmployees_Click(object sender, RoutedEventArgs e) => WindowManager.Show<EmployeesTable>(WindowSizeType.LargeRectangle);
    private void OpenAttendance_Click(object sender, RoutedEventArgs e) => WindowManager.Show<HrAttendanceWindow>(WindowSizeType.LargeRectangle);
    private void OpenLeaves_Click(object sender, RoutedEventArgs e) => WindowManager.Show<HrLeaveManagementWindow>(WindowSizeType.LargeRectangle);
    private void OpenReports_Click(object sender, RoutedEventArgs e) => WindowManager.Show<HrReportsWindow>(WindowSizeType.LargeRectangle);
    private void OpenPayroll_Click(object sender, RoutedEventArgs e) => WindowManager.Show<HrPayrollWindow>(WindowSizeType.LargeRectangle);
}
