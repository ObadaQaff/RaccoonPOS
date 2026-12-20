using Microsoft.Extensions.DependencyInjection;
using RaccoonWarehouse.Application.Service.HR;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.HR;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Navigation;
using System.Windows;
using System.Windows.Input;

namespace RaccoonWarehouse.Employees;

/// <summary>Leave requests list: filter, counters, and quick approve / reject.</summary>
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
        public string DaysText => Item.IsHalfDay ? "½" : Item.Days.ToString("0.#");
        public string StatusText => LeaveDetailsWindow.StatusName(Item.Status);
        public string DecisionReason => Item.DecisionReason ?? "-";
        public bool IsPending => Item.Status == LeaveRequestStatus.Pending;
        public string DetailsText => UiText.T("تفاصيل", "Details");
        public string ApproveText => UiText.T("قبول", "Approve");
        public string RejectText => UiText.T("رفض", "Reject");
    }

    private readonly IServiceScopeFactory _scopeFactory;
    private bool _busy;

    public HrLeaveManagementWindow(IServiceScopeFactory scopeFactory)
    {
        _scopeFactory = scopeFactory;
        InitializeComponent();
        ApplyLocalization();
        StatusFilter.ItemsSource = new[]
        {
            new FilterOption(null, UiText.T("كل الحالات", "All statuses")),
            new FilterOption(LeaveRequestStatus.Pending, UiText.T("قيد الانتظار", "Pending")),
            new FilterOption(LeaveRequestStatus.Approved, UiText.T("مقبولة", "Approved")),
            new FilterOption(LeaveRequestStatus.Rejected, UiText.T("مرفوضة", "Rejected")),
            new FilterOption(LeaveRequestStatus.Cancelled, UiText.T("ملغاة", "Cancelled"))
        };
        ResetFilters();
        Loaded += async (_, _) => await RefreshAsync();
    }

    private void ApplyLocalization()
    {
        Title = UiText.T("إدارة الإجازات", "Leave management");
        TitleText.Text = UiText.T("إدارة الإجازات", "Leave management");
        SubtitleText.Text = UiText.T("راجع طلبات الإجازات واتخذ القرارات", "Review leave requests and decide");
        AddLeaveButton.Content = UiText.T("إضافة إجازة", "Add leave");
        BalancesButton.Content = UiText.T("أرصدة الإجازات", "Leave balances");
        LeaveTypesButton.Content = UiText.T("أنواع الإجازات", "Leave types");
        RefreshButton.Content = UiText.T("تحديث", "Refresh");
        PendingLabel.Text = UiText.T("قيد الانتظار", "Pending");
        ApprovedLabel.Text = UiText.T("مقبولة", "Approved");
        RejectedLabel.Text = UiText.T("مرفوضة", "Rejected");
        TotalLabel.Text = UiText.T("إجمالي الطلبات", "Total requests");
        DaysLabel.Text = UiText.T("أيام الإجازات المقبولة", "Approved leave days");
        SearchLabel.Text = UiText.T("بحث باسم الموظف", "Search by employee");
        StatusLabel.Text = UiText.T("الحالة", "Status");
        FromLabel.Text = UiText.T("من", "From");
        ToLabel.Text = UiText.T("إلى", "To");
        FilterButton.Content = UiText.T("بحث", "Search");
        ClearButton.Content = UiText.T("مسح", "Clear");
        EmployeeColumn.Header = UiText.T("الموظف", "Employee");
        TypeColumn.Header = UiText.T("النوع", "Type");
        FromColumn.Header = UiText.T("من", "From");
        ToColumn.Header = UiText.T("إلى", "To");
        DaysColumn.Header = UiText.T("الأيام", "Days");
        StatusColumn.Header = UiText.T("الحالة", "Status");
        DecisionColumn.Header = UiText.T("القرار", "Decision");
        ActionsColumn.Header = UiText.T("الإجراءات", "Actions");
        EmptyText.Text = UiText.T("لا توجد طلبات إجازة في هذه الفترة.", "No leave requests in this period.");
    }

    // Default period = the current month.
    private void ResetFilters()
    {
        var today = DateTime.Today;
        var monthStart = new DateTime(today.Year, today.Month, 1);
        EmployeeSearch.Clear();
        StatusFilter.SelectedIndex = 0;
        FromDate.SelectedDate = monthStart;
        ToDate.SelectedDate = monthStart.AddMonths(1).AddDays(-1);
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();

    private async void Search_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) await RefreshAsync();
    }

    private async void Clear_Click(object sender, RoutedEventArgs e)
    {
        ResetFilters();
        await RefreshAsync();
    }

    private async void AddLeave_Click(object sender, RoutedEventArgs e)
    {
        await WindowManager.ShowDialogAsync<LeaveRequestWindow>(WindowSizeType.MediumRectangle, w => w.InitializeAsync());
        await RefreshAsync();
    }

    private void Balances_Click(object sender, RoutedEventArgs e) => new LeaveBalancesWindow(_scopeFactory) { Owner = this }.Show();

    private void LeaveTypes_Click(object sender, RoutedEventArgs e) => WindowManager.Show<LeaveTypesWindow>(WindowSizeType.LargeRectangle);

    private async void Details_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: LeaveRow row }) await OpenDetailsAsync(row);
    }

    private async void LeavesGrid_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (LeavesGrid.SelectedItem is LeaveRow row) await OpenDetailsAsync(row);
    }

    private async Task OpenDetailsAsync(LeaveRow row)
    {
        try
        {
            await WindowManager.ShowDialogAsync<LeaveDetailsWindow>(WindowSizeType.MediumRectangle, w => w.InitializeAsync(row.Item.Id));
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        await RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            var from = FromDate.SelectedDate ?? DateTime.Today;
            var to = ToDate.SelectedDate ?? from;
            await using var scope = _scopeFactory.CreateAsyncScope();
            var leaves = await scope.ServiceProvider.GetRequiredService<IHrService>().GetLeavesAsync(from, to);
            var search = EmployeeSearch.Text.Trim();
            var status = (StatusFilter.SelectedItem as FilterOption)?.Value;
            var rows = leaves.Select(x => new LeaveRow(x)).Where(x =>
                (string.IsNullOrWhiteSpace(search) || x.EmployeeName.Contains(search, StringComparison.CurrentCultureIgnoreCase)) &&
                (!status.HasValue || x.Item.Status == status.Value)).ToList();
            LeavesGrid.ItemsSource = rows;
            EmptyText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            PendingCount.Text = rows.Count(x => x.Item.Status == LeaveRequestStatus.Pending).ToString();
            ApprovedCount.Text = rows.Count(x => x.Item.Status == LeaveRequestStatus.Approved).ToString();
            RejectedCount.Text = rows.Count(x => x.Item.Status == LeaveRequestStatus.Rejected).ToString();
            TotalCount.Text = rows.Count.ToString();
            DaysCount.Text = rows.Where(x => x.Item.Status == LeaveRequestStatus.Approved).Sum(x => x.Days).ToString("0.#");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, UiText.T("إدارة الإجازات", "Leave management"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _busy = false;
        }
    }

    private async void Approve_Click(object sender, RoutedEventArgs e) => await DecideAsync(sender, true);
    private async void Reject_Click(object sender, RoutedEventArgs e) => await DecideAsync(sender, false);

    private async Task DecideAsync(object sender, bool approve)
    {
        if (sender is not FrameworkElement { Tag: LeaveRow row } || !row.IsPending) return;
        var title = approve ? UiText.T("تعذر قبول الطلب", "Could not approve request") : UiText.T("تعذر رفض الطلب", "Could not reject request");
        try
        {
            await using (var scope = _scopeFactory.CreateAsyncScope())
            {
                var result = await scope.ServiceProvider.GetRequiredService<IHrService>().DecideLeaveAsync(row.Item.Id, approve, null);
                if (!result.Success)
                    MessageBox.Show(this, string.Join(Environment.NewLine, result.Errors.Count > 0 ? result.Errors : new List<string> { result.Message }), title, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        await RefreshAsync();
    }
}
