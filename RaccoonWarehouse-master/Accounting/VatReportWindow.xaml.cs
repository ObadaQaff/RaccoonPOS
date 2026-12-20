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
using System.Windows.Media;

namespace RaccoonWarehouse.Accounting;

public partial class VatReportWindow : Window
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILoadingService _loadingService;
    private bool _settingPeriod;

    public VatReportWindow(IServiceScopeFactory scopeFactory, ILoadingService loadingService)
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
            2 => (monthStart.AddMonths(-1), today),
            3 => (new DateTime(today.Year, 1, 1), today),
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
        PeriodComboBox.SelectedIndex = 4;
        _settingPeriod = false;
    }

    private async Task LoadAsync()
    {
        var from = (FromDatePicker.SelectedDate ?? DateTime.Today).Date;
        var to = (ToDatePicker.SelectedDate ?? DateTime.Today).Date;
        if (to < from)
        {
            MessageBox.Show(this, "تاريخ النهاية قبل تاريخ البداية.", "تقرير الضريبة", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            _loadingService.Show();
            using var scope = _scopeFactory.CreateScope();
            var report = await scope.ServiceProvider.GetRequiredService<IVatReportService>().GetAsync(from, to);
            Display(report);
            _loadingService.Hide();
        }
        catch (Exception ex)
        {
            _loadingService.Hide();
            MessageBox.Show(this, $"تعذر تحميل تقرير الضريبة.\n{ex.Message}", "تقرير الضريبة",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Display(VatReportDto report)
    {
        OutputTaxText.Text = report.OutputFromInvoices.ToString("N3");
        InputTaxText.Text = report.InputFromInvoices.ToString("N3");
        NetPayableText.Text = report.NetPayable.ToString("N3");
        OpeningOutputText.Text = report.OpeningOutput.ToString("N3");
        ClosingOutputText.Text = report.ClosingOutput.ToString("N3");
        ClosingInputText.Text = report.ClosingInput.ToString("N3");
        NetPayableText.Foreground = report.NetPayable < 0 ? Brushes.DarkGreen : (Brush)new SolidColorBrush(Color.FromRgb(0x18, 0x3C, 0x36));

        SalesRatesGrid.ItemsSource = report.SalesByRate;
        PurchaseRatesGrid.ItemsSource = report.PurchasesByRate;
        LinesGrid.ItemsSource = report.Lines;

        AccountsText.Text = $"حساب المخرجات: {report.OutputAccountName}   |   حساب المدخلات: {report.InputAccountName}" +
            (report.NetPayable < 0 ? "   |   الصافي بالسالب = رصيد ضريبة لصالح المحل." : string.Empty);
        OtherText.Text = $"حركات أخرى على حسابات الضريبة (قيود يدوية/تسديد/أرصدة افتتاحية): مخرجات {report.OutputOther:N3}   |   مدخلات {report.InputOther:N3}";

        var hasDifference = report.SalesDifference != 0m || report.PurchasesDifference != 0m;
        DifferenceText.Foreground = hasDifference ? Brushes.DarkRed : Brushes.DarkGreen;
        DifferenceText.Text = hasDifference
            ? $"فرق بين ضريبة القيود وضريبة أسطر الفواتير: مبيعات {report.SalesDifference:N3}   |   مشتريات {report.PurchasesDifference:N3} (فواتير قديمة أو تقريب)."
            : "ضريبة القيود مطابقة لأسطر الفواتير.";
    }

    private async void ShowBtn_Click(object sender, RoutedEventArgs e) => await LoadAsync();

    private void BackBtn_Click(object sender, RoutedEventArgs e) => Close();

    private void ExportBtn_Click(object sender, RoutedEventArgs e)
        => AccountingReportExporter.Run(sender, BuildReport, this);

    private ReportData BuildReport()
    {
        var report = new ReportData { Title = "تقرير ضريبة المبيعات", FileName = "SalesTax" }
            .AddInfo("من تاريخ", FromDatePicker.SelectedDate?.ToString("dd/MM/yyyy"))
            .AddInfo("إلى تاريخ", ToDatePicker.SelectedDate?.ToString("dd/MM/yyyy"))
            .AddInfo("ضريبة المخرجات", OutputTaxText.Text)
            .AddInfo("ضريبة المدخلات", InputTaxText.Text)
            .AddInfo("الصافي المستحق", NetPayableText.Text)
            .AddInfo("رصيد المخرجات أول المدة", OpeningOutputText.Text)
            .AddInfo("رصيد المخرجات آخر المدة", ClosingOutputText.Text)
            .AddInfo("رصيد المدخلات آخر المدة", ClosingInputText.Text)
            .AddInfo("حركات أخرى", OtherText.Text)
            .AddInfo("المطابقة", DifferenceText.Text);
        report.Sections.Add(AccountingReportExporter.FromDataGrid(SalesRatesGrid, "المبيعات حسب النسبة"));
        report.Sections.Add(AccountingReportExporter.FromDataGrid(PurchaseRatesGrid, "المشتريات حسب النسبة"));
        report.Sections.Add(AccountingReportExporter.FromDataGrid(LinesGrid, "تفاصيل القيود"));
        return report;
    }
}
