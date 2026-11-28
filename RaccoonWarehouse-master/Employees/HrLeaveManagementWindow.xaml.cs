using RaccoonWarehouse.Application.Service.HR;
using System.Windows;

namespace RaccoonWarehouse.Employees;

public partial class HrLeaveManagementWindow : Window
{
    private readonly IHrService _hr;

    public HrLeaveManagementWindow(IHrService hr)
    {
        _hr = hr;
        InitializeComponent();
        FromDate.SelectedDate = DateTime.Today.AddMonths(-1);
        ToDate.SelectedDate = DateTime.Today.AddMonths(1);
        Loaded += async (_, _) => await RefreshAsync();
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();

    private async Task RefreshAsync()
    {
        var rows = await _hr.GetLeavesAsync(FromDate.SelectedDate ?? DateTime.Today, ToDate.SelectedDate ?? DateTime.Today);
        if (int.TryParse(EmployeeIdBox.Text, out var employeeId))
            rows = rows.Where(item => item.EmployeeId == employeeId).ToList();
        LeavesGrid.ItemsSource = rows;
    }
}
