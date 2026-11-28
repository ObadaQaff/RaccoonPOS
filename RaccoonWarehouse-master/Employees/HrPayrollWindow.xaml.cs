using RaccoonWarehouse.Application.Service.HR;
using System.Windows;

namespace RaccoonWarehouse.Employees;

public partial class HrPayrollWindow : Window
{
    private readonly IHrService _hr;

    public HrPayrollWindow(IHrService hr)
    {
        _hr = hr;
        InitializeComponent();
        PayrollMonth.SelectedDate = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        Loaded += async (_, _) => await RefreshAsync();
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();

    private async void Generate_Click(object sender, RoutedEventArgs e)
    {
        var result = await _hr.GeneratePayrollAsync(PayrollMonth.SelectedDate ?? DateTime.Today);
        if (!result.Success)
            MessageBox.Show(result.Message);
        else
            await RefreshAsync();
    }

    private async Task RefreshAsync() => PayrollGrid.ItemsSource = await _hr.GetPayrollAsync(PayrollMonth.SelectedDate ?? DateTime.Today);
}
