using Microsoft.Extensions.DependencyInjection;
using RaccoonWarehouse.Application.Service.Accounting;
using RaccoonWarehouse.Common.Loading;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.Reports.Financial.Dtos;
using RaccoonWarehouse.Domain.Reports.Financial.Enums;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Navigation;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using RaccoonWarehouse.Helpers.Reports;
using System.Collections.Generic;
using System.Linq;

namespace RaccoonWarehouse.Accounting;

public partial class AgingReportWindow : Window
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILoadingService _loadingService;
    private AgingType _shownType = AgingType.AccountsReceivable;

    public ObservableCollection<AgingRow> Rows { get; } = new();

    public AgingReportWindow(IServiceScopeFactory scopeFactory, ILoadingService loadingService)
    {
        _scopeFactory = scopeFactory;
        _loadingService = loadingService;

        InitializeComponent();
        UiText.ApplyWindow(this);
        AgingGrid.ItemsSource = Rows;
        AsOfDatePicker.SelectedDate = DateTime.Today;
        Loaded += async (_, _) => await LoadAsync();
    }

    private AgingType SelectedType => TypeComboBox.SelectedIndex == 1
        ? AgingType.AccountsPayable
        : AgingType.AccountsReceivable;

    private async Task LoadAsync()
    {
        var type = SelectedType;
        var asOf = (AsOfDatePicker.SelectedDate ?? DateTime.Today).Date;

        try
        {
            _loadingService.Show();
            using var scope = _scopeFactory.CreateScope();
            var service = scope.ServiceProvider.GetRequiredService<IAgingReportService>();
            var rows = await service.GetAgingReportAsync(type, asOf);

            Rows.Clear();
            foreach (var row in rows)
                Rows.Add(row);

            _shownType = type;
            GridTitleText.Text = type == AgingType.AccountsReceivable
                ? $"ذمم العملاء حتى {asOf:yyyy-MM-dd}"
                : $"ذمم الموردين حتى {asOf:yyyy-MM-dd}";
            TotalsText.Text =
                $"عدد الأطراف: {rows.Count}   |   غير مستحق: {rows.Sum(x => x.Current):N3}   |   1–30: {rows.Sum(x => x.Days1to30):N3}   |   " +
                $"31–60: {rows.Sum(x => x.Days31to60):N3}   |   61–90: {rows.Sum(x => x.Days61to90):N3}   |   " +
                $"أكثر من 90: {rows.Sum(x => x.Over90):N3}   |   المجموع: {rows.Sum(x => x.Total):N3}";

            _loadingService.Hide();
        }
        catch (Exception ex)
        {
            _loadingService.Hide();
            MessageBox.Show(this, $"تعذر تحميل أعمار الذمم.\n{ex.Message}", "أعمار الذمم",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void ShowBtn_Click(object sender, RoutedEventArgs e) => await LoadAsync();

    private void BackBtn_Click(object sender, RoutedEventArgs e) => Close();

    private void ExportBtn_Click(object sender, RoutedEventArgs e)
        => AccountingReportExporter.Run(sender, BuildReport, this);

    private ReportData BuildReport()
    {
        var report = new ReportData { Title = string.IsNullOrWhiteSpace(GridTitleText.Text) ? "أعمار الذمم" : GridTitleText.Text, FileName = "Aging" }
            .AddInfo("النوع", TypeComboBox.Text)
            .AddInfo("حتى تاريخ", AsOfDatePicker.SelectedDate?.ToString("dd/MM/yyyy"))
            .AddInfo("الإجماليات", TotalsText.Text);
        report.Sections.Add(AccountingReportExporter.FromDataGrid(AgingGrid));
        return report;
    }

    private void AgingGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (AgingGrid.SelectedItem is not AgingRow { PartyId: { } partyId })
            return;

        var role = _shownType == AgingType.AccountsReceivable ? UserRole.Customer : UserRole.Supplier;
        WindowManager.ShowDialog<UserStatementWindow>(WindowSizeType.LargeRectangle,
            window => window.Initialize(partyId, role));
    }
}
