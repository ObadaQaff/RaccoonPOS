using RaccoonWarehouse.Application.Service.HR;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.HR;
using RaccoonWarehouse.Helpers.Localization;
using System.Windows;

namespace RaccoonWarehouse.Employees;

public partial class HrPayrollWindow : Window
{
    private readonly IHrService _hr;
    private List<PayrollDetailDto> _rows = new();

    public HrPayrollWindow(IHrService hr)
    {
        _hr = hr;
        InitializeComponent();
        TitleText.Text = UiText.T("الرواتب الشهرية", "Monthly payroll");
        SubtitleText.Text = UiText.T("أنشئ وراجع واعتمد كشف الرواتب بسهولة.", "Generate, review, and approve payroll with confidence.");
        MonthLabel.Text = UiText.T("شهر الراتب", "Payroll month");
        EmployeeSearch.ToolTip = UiText.T("بحث باسم الموظف", "Search by employee name");
        GenerateButton.Content = UiText.T("إنشاء مسودة", "Generate draft"); ApproveButton.Content = UiText.T("اعتماد الكشف", "Approve payroll"); PaidButton.Content = UiText.T("تسجيل كمدفوع", "Mark as paid"); RefreshButton.Content = UiText.T("تحديث", "Refresh"); ClearButton.Content = UiText.T("مسح", "Clear");
        EmployeesLabel.Text = UiText.T("عدد الموظفين", "Employees"); GrossLabel.Text = UiText.T("إجمالي الاستحقاقات", "Gross total"); DeductionsLabel.Text = UiText.T("إجمالي الخصومات", "Deductions"); NetLabel.Text = UiText.T("إجمالي الصافي", "Net total"); StatusLabel.Text = UiText.T("حالة الكشف", "Payroll status");
        PayrollMonth.SelectedDate = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        Loaded += async (_, _) => await RefreshAsync();
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();
    private async void Generate_Click(object sender, RoutedEventArgs e)
    {
        var result = await _hr.GeneratePayrollAsync(PayrollMonth.SelectedDate ?? DateTime.Today);
        MessageBox.Show(this, result.Success ? UiText.T("تم إنشاء مسودة الرواتب بنجاح.", "Payroll draft generated successfully.") : result.Message, UiText.T(result.Success ? "نجاح" : "تعذر إنشاء المسودة", result.Success ? "Success" : "Could not generate draft"), MessageBoxButton.OK, result.Success ? MessageBoxImage.Information : MessageBoxImage.Warning);
        if (result.Success) await RefreshAsync();
    }
    private async void Approve_Click(object sender, RoutedEventArgs e) => await ChangeStatusAsync(PayrollStatus.Approved);
    private async void Paid_Click(object sender, RoutedEventArgs e) => await ChangeStatusAsync(PayrollStatus.Paid);
    private async void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: PayrollDetailDto row }) return;
        if (row.Status != PayrollStatus.Draft)
        {
            MessageBox.Show(this, UiText.T("لا يمكن تعديل كشف تم اعتماده أو دفعه.", "Approved or paid payroll cannot be edited."), UiText.T("تعديل الراتب", "Edit payroll"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var editor = new PayrollEditWindow(_hr, row) { Owner = this };
        if (editor.ShowDialog() == true) await RefreshAsync();
    }

    private async Task ChangeStatusAsync(PayrollStatus status)
    {
        var row = _rows.FirstOrDefault();
        if (row == null) { MessageBox.Show(this, UiText.T("لا يوجد كشف رواتب لهذا الشهر.", "There is no payroll for this month."), UiText.T("الرواتب", "Payroll"), MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        var result = await _hr.SetPayrollStatusAsync(row.PayrollPeriodId, status);
        var successText = status == PayrollStatus.Approved ? UiText.T("تم اعتماد كشف الرواتب بنجاح.", "Payroll approved successfully.") : UiText.T("تم تسجيل كشف الرواتب كمدفوع.", "Payroll marked as paid successfully.");
        MessageBox.Show(this, result.Success ? successText : result.Message, UiText.T(result.Success ? "نجاح" : "تعذر تنفيذ العملية", result.Success ? "Success" : "Could not complete operation"), MessageBoxButton.OK, result.Success ? MessageBoxImage.Information : MessageBoxImage.Warning);
        if (result.Success) await RefreshAsync();
    }

    private void Clear_Click(object sender, RoutedEventArgs e) { EmployeeSearch.Clear(); PayrollMonth.SelectedDate = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1); _ = RefreshAsync(); }
    private async void EmployeeSearch_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) { if (IsLoaded) await RefreshAsync(); }

    private async Task RefreshAsync()
    {
        try
        {
            var rows = await _hr.GetPayrollDetailsAsync(PayrollMonth.SelectedDate ?? DateTime.Today);
            var search = EmployeeSearch.Text.Trim();
            _rows = rows.Where(x => string.IsNullOrWhiteSpace(search) || x.EmployeeName.Contains(search, StringComparison.CurrentCultureIgnoreCase)).ToList();
            PayrollGrid.ItemsSource = _rows; EmployeesCount.Text = _rows.Count.ToString(); GrossTotal.Text = _rows.Sum(x => x.GrossAmount).ToString("N2"); DeductionsTotal.Text = _rows.Sum(x => x.Deductions + x.EmployeeSocialSecurity).ToString("N2"); NetTotal.Text = _rows.Sum(x => x.NetAmount).ToString("N2"); PeriodStatus.Text = _rows.Count == 0 ? UiText.T("لا يوجد", "Not generated") : GetStatusText(_rows[0].Status); ApproveButton.IsEnabled = _rows.Count > 0 && _rows[0].Status == PayrollStatus.Draft; PaidButton.IsEnabled = _rows.Count > 0 && _rows[0].Status == PayrollStatus.Approved;
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, UiText.T("الرواتب", "Payroll"), MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private static string GetStatusText(PayrollStatus status) => status switch { PayrollStatus.Draft => UiText.T("مسودة", "Draft"), PayrollStatus.Approved => UiText.T("معتمد", "Approved"), PayrollStatus.Paid => UiText.T("مدفوع", "Paid"), _ => status.ToString() };
}
