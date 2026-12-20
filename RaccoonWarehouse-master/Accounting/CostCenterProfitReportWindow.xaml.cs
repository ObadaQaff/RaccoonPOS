using Microsoft.Extensions.DependencyInjection;
using RaccoonWarehouse.Application.Service.Accounting;
using RaccoonWarehouse.Common.Loading;
using RaccoonWarehouse.Domain.Reports.Accounting.Dtos;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Helpers.Reports;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace RaccoonWarehouse.Accounting;

public partial class CostCenterProfitReportWindow : Window
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILoadingService _loadingService;
    private CostCenterProfitReportDto? _report;
    private bool _settingPeriod;

    public CostCenterProfitReportWindow(IServiceScopeFactory scopeFactory, ILoadingService loadingService)
    {
        _scopeFactory = scopeFactory;
        _loadingService = loadingService;

        InitializeComponent();
        UiText.ApplyWindow(this);
        ApplyPeriod(0);
        FromDatePicker.SelectedDateChanged += (_, _) => MarkCustom();
        ToDatePicker.SelectedDateChanged += (_, _) => MarkCustom();
        Loaded += async (_, _) => await LoadAsync();
    }

    private void PeriodComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _settingPeriod)
            return;
        ApplyPeriod(PeriodComboBox.SelectedIndex);
    }

    private void ApplyPeriod(int index)
    {
        var today = DateTime.Today;
        var monthStart = new DateTime(today.Year, today.Month, 1);
        (DateTime from, DateTime to)? range = index switch
        {
            0 => (monthStart, today),
            1 => (monthStart.AddMonths(-1), monthStart.AddDays(-1)),
            2 => (new DateTime(today.Year, 1, 1), today),
            _ => null
        };
        if (range == null)
            return;

        _settingPeriod = true;
        FromDatePicker.SelectedDate = range.Value.from;
        ToDatePicker.SelectedDate = range.Value.to;
        _settingPeriod = false;
    }

    private void MarkCustom()
    {
        if (_settingPeriod || PeriodComboBox == null)
            return;
        _settingPeriod = true;
        PeriodComboBox.SelectedIndex = 3;
        _settingPeriod = false;
    }

    private async Task LoadAsync()
    {
        var from = (FromDatePicker.SelectedDate ?? DateTime.Today).Date;
        var to = (ToDatePicker.SelectedDate ?? DateTime.Today).Date;
        if (to < from)
        {
            MessageBox.Show(this, "تاريخ النهاية قبل تاريخ البداية.", "الأرباح حسب مركز التكلفة", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            _loadingService.Show();
            using var scope = _scopeFactory.CreateScope();
            _report = await scope.ServiceProvider.GetRequiredService<ICostCenterProfitService>().GetAsync(from, to);
            RowsGrid.ItemsSource = _report.Rows;
            ShowAccounts(null);
            TotalsText.Text =
                $"إجمالي الإيرادات: {_report.TotalRevenue:N3}   |   إجمالي المصاريف: {_report.TotalExpenses:N3}   |   صافي الربح: {_report.TotalNet:N3}   |   " +
                $"غير موزع: إيرادات {_report.UnassignedRevenue:N3}، مصاريف {_report.UnassignedExpenses:N3}";
            _loadingService.Hide();
        }
        catch (Exception ex)
        {
            _loadingService.Hide();
            MessageBox.Show(this, $"تعذر تحميل التقرير.\n{ex.Message}", "الأرباح حسب مركز التكلفة",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void RowsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        => ShowAccounts(RowsGrid.SelectedItem as CostCenterProfitRowDto);

    private void ShowAccounts(CostCenterProfitRowDto? row)
    {
        if (_report == null)
            return;

        IEnumerable<CostCenterAccountRowDto> accounts = _report.Accounts;
        if (row != null)
        {
            accounts = row.CostCenterId == null
                ? accounts.Where(x => x.CostCenterId == null)
                : accounts.Where(x => x.CostCenterId is int id && row.ScopeIds.Contains(id));
            AccountsTitleText.Text = $"حسابات: {row.DisplayName.Trim()}";
        }
        else
        {
            AccountsTitleText.Text = "حسابات كل المراكز";
        }

        AccountsGrid.ItemsSource = accounts.ToList();
    }

    private async void ShowBtn_Click(object sender, RoutedEventArgs e) => await LoadAsync();

    private void BackBtn_Click(object sender, RoutedEventArgs e) => Close();

    private void ExportBtn_Click(object sender, RoutedEventArgs e)
        => AccountingReportExporter.Run(sender, BuildReport, this);

    private ReportData BuildReport()
    {
        var report = new ReportData { Title = "الأرباح حسب مركز التكلفة", FileName = "CostCenterProfit" }
            .AddInfo("من تاريخ", FromDatePicker.SelectedDate?.ToString("dd/MM/yyyy"))
            .AddInfo("إلى تاريخ", ToDatePicker.SelectedDate?.ToString("dd/MM/yyyy"))
            .AddInfo("الإجماليات", TotalsText.Text);
        report.Sections.Add(AccountingReportExporter.FromDataGrid(RowsGrid, "المراكز"));
        report.Sections.Add(AccountingReportExporter.FromDataGrid(AccountsGrid, AccountsTitleText.Text));
        return report;
    }
}
