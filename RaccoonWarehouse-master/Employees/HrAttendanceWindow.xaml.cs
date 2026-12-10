using RaccoonWarehouse.Application.Service.HR;
using System.Windows;

namespace RaccoonWarehouse.Employees;

public partial class HrAttendanceWindow : Window
{
    private readonly IHrService _hr;

    public HrAttendanceWindow(IHrService hr)
    {
        _hr = hr;
        InitializeComponent();
        FromDate.SelectedDate = DateTime.Today;
        ToDate.SelectedDate = DateTime.Today;
        Activated += async (_, _) =>
        {
            FromDate.SelectedDate = DateTime.Today;
            ToDate.SelectedDate = DateTime.Today;
            await RefreshAsync();
        };
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();

    private async Task RefreshAsync()
    {
        var employeeId = int.TryParse(EmployeeIdBox.Text, out var value) ? value : (int?)null;
        AttendanceGrid.ItemsSource = await _hr.GetAttendanceAsync(FromDate.SelectedDate ?? DateTime.Today, ToDate.SelectedDate ?? DateTime.Today, employeeId);
    }
}
