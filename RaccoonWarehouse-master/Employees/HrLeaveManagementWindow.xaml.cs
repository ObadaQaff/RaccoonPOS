using RaccoonWarehouse.Application.Service.HR;
using RaccoonWarehouse.Application.Service.Employees;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.HR;
using RaccoonWarehouse.Helpers.Localization;
using System.Windows;
using RaccoonWarehouse.Navigation;

namespace RaccoonWarehouse.Employees;

public partial class HrLeaveManagementWindow : Window
{
    private sealed record FilterOption(LeaveRequestStatus? Value, string Label)
    {
        public override string ToString() => Label;
    }
    private sealed record LeaveRow(LeaveRequest Item)
    {
        public string EmployeeName => Item.Employee?.FullName ?? "-";
        public string LeaveTypeName => Item.LeaveType?.Name ?? "-";
        public DateTime StartDate => Item.StartDate;
        public DateTime EndDate => Item.EndDate;
        public decimal Days => Item.Days;
        public string StatusText => Item.Status switch
        {
            LeaveRequestStatus.Pending => UiText.T("قيد الانتظار", "Pending"),
            LeaveRequestStatus.Approved => UiText.T("مقبولة", "Approved"),
            LeaveRequestStatus.Rejected => UiText.T("مرفوضة", "Rejected"),
            LeaveRequestStatus.Cancelled => UiText.T("ملغاة", "Cancelled"),
            _ => UiText.T("مسودة", "Draft")
        };
        public string DecisionReason => Item.DecisionReason ?? "-";
    }

    private readonly IHrService _hr;
    private readonly IEmployeeService _employees;
    private List<LeaveRow> _rows = new();

    public HrLeaveManagementWindow(IHrService hr, IEmployeeService employees)
    {
        _hr = hr; _employees = employees;
        InitializeComponent();
        TitleText.Text = UiText.T("إدارة الإجازات", "Leave management");
        SubtitleText.Text = UiText.T("راجع طلبات الإجازات واتخذ القرارات بسهولة.", "Review leave requests and make decisions easily.");
        RefreshButton.Content = UiText.T("تحديث", "Refresh");
        AddLeaveButton.Content = UiText.T("إضافة إجازة", "Add leave");
        LeaveTypesButton.Content = UiText.T("أنواع الإجازات", "Leave types");
        ClearButton.Content = UiText.T("مسح", "Clear");
        FilterButton.Content = UiText.T("بحث", "Search");
        PendingLabel.Text = UiText.T("قيد الانتظار", "Pending");
        ApprovedLabel.Text = UiText.T("مقبولة", "Approved");
        RejectedLabel.Text = UiText.T("مرفوضة", "Rejected");
        TotalLabel.Text = UiText.T("إجمالي الطلبات", "Total requests");
        DaysLabel.Text = UiText.T("إجمالي الأيام", "Total days");
        StatusFilter.ItemsSource = new[]
        {
            new FilterOption(null, UiText.T("كل الحالات", "All statuses")),
            new FilterOption(LeaveRequestStatus.Pending, UiText.T("قيد الانتظار", "Pending")),
            new FilterOption(LeaveRequestStatus.Approved, UiText.T("مقبولة", "Approved")),
            new FilterOption(LeaveRequestStatus.Rejected, UiText.T("مرفوضة", "Rejected")),
            new FilterOption(LeaveRequestStatus.Cancelled, UiText.T("ملغاة", "Cancelled"))
        };
        StatusFilter.SelectedIndex = 0;
        FromDate.SelectedDate = DateTime.Today;
        ToDate.SelectedDate = DateTime.Today;
        Loaded += async (_, _) => await RefreshAsync();
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();
    private async void AddLeave_Click(object sender, RoutedEventArgs e) { await WindowManager.ShowDialogAsync<LeaveRequestWindow>(WindowSizeType.MediumRectangle, w => w.InitializeAsync()); await RefreshAsync(); }
    private void LeaveTypes_Click(object sender, RoutedEventArgs e) => WindowManager.Show<LeaveTypesWindow>(WindowSizeType.LargeRectangle);
    private async void Details_Click(object sender, RoutedEventArgs e) { if (sender is FrameworkElement { Tag: LeaveRow row }) { await WindowManager.ShowDialogAsync<LeaveDetailsWindow>(WindowSizeType.LargeRectangle, w => w.InitializeAsync(row.Item.Id)); await RefreshAsync(); } }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        EmployeeSearch.Clear();
        StatusFilter.SelectedIndex = 0;
        FromDate.SelectedDate = DateTime.Today;
        ToDate.SelectedDate = DateTime.Today;
        _ = RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        try
        {
            var rows = await _hr.GetLeavesAsync(FromDate.SelectedDate ?? DateTime.Today, ToDate.SelectedDate ?? DateTime.Today);
            var search = EmployeeSearch.Text.Trim();
            var status = (StatusFilter.SelectedItem as FilterOption)?.Value;
            _rows = rows.Select(x => new LeaveRow(x)).Where(x =>
                (string.IsNullOrWhiteSpace(search) || x.EmployeeName.Contains(search, StringComparison.CurrentCultureIgnoreCase)) &&
                (!status.HasValue || x.Item.Status == status.Value)).ToList();
            LeavesGrid.ItemsSource = _rows;
            PendingCount.Text = _rows.Count(x => x.Item.Status == LeaveRequestStatus.Pending).ToString();
            ApprovedCount.Text = _rows.Count(x => x.Item.Status == LeaveRequestStatus.Approved).ToString();
            RejectedCount.Text = _rows.Count(x => x.Item.Status == LeaveRequestStatus.Rejected).ToString();
            TotalCount.Text = _rows.Count.ToString();
            DaysCount.Text = _rows.Sum(x => x.Days).ToString("0.#");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, UiText.T("إدارة الإجازات", "Leave management"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void Approve_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: LeaveRow row } || row.Item.Status != LeaveRequestStatus.Pending) return;
        var result = await _hr.DecideLeaveAsync(row.Item.Id, true, null);
        if (!result.Success)
            MessageBox.Show(this, string.Join(Environment.NewLine, result.Errors), UiText.T("تعذر قبول الطلب", "Could not approve request"), MessageBoxButton.OK, MessageBoxImage.Warning);
        else
            MessageBox.Show(this, UiText.T("تم قبول طلب الإجازة بنجاح.", "Leave request approved successfully."), UiText.T("تمت العملية", "Operation completed"), MessageBoxButton.OK, MessageBoxImage.Information);
        await RefreshAsync();
    }

    private async void Reject_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: LeaveRow row } || row.Item.Status != LeaveRequestStatus.Pending) return;
        var result = await _hr.DecideLeaveAsync(row.Item.Id, false, null);
        if (!result.Success)
            MessageBox.Show(this, string.Join(Environment.NewLine, result.Errors), UiText.T("تعذر رفض الطلب", "Could not reject request"), MessageBoxButton.OK, MessageBoxImage.Warning);
        else
            MessageBox.Show(this, UiText.T("تم رفض طلب الإجازة بنجاح.", "Leave request rejected successfully."), UiText.T("تمت العملية", "Operation completed"), MessageBoxButton.OK, MessageBoxImage.Information);
        await RefreshAsync();
    }
}
