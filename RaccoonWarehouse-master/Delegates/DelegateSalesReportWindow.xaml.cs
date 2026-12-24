using RaccoonWarehouse.Application.Service.Delegates;
using RaccoonWarehouse.Helpers.Localization;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

using RaccoonWarehouse.Helpers;
using RaccoonWarehouse.Helpers.Reports;
namespace RaccoonWarehouse.Delegates
{
    /// <summary>Read-only report; nothing here changes data.</summary>
    public partial class DelegateSalesReportWindow : Window
    {
        private readonly IDelegateOperationsService _operations;
        private readonly IDelegateSetupService _setup;
        private readonly RaccoonWarehouse.Navigation.SourceDocumentNavigationService _navigation;

        public DelegateSalesReportWindow(IDelegateOperationsService operations, IDelegateSetupService setup, RaccoonWarehouse.Navigation.SourceDocumentNavigationService navigation)
        {
            _operations = operations;
            _setup = setup;
            _navigation = navigation;
            InitializeComponent();
            UiText.ApplyWindow(this);
            FromPicker.SelectedDate = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
            ToPicker.SelectedDate = DateTime.Today;
            Loaded += async (_, _) =>
            {
                try
                {
                    var all = new List<DelegatePickerItem> { new(null, "كل المندوبين") };
                    all.AddRange((await BusyGuard.RunAsync(this, () => _setup.GetDelegateLookupAsync())).Select(d => new DelegatePickerItem(d.Id, d.Display)));
                    DelegateCombo.ItemsSource = all;
                    DelegateCombo.SelectedIndex = 0;
                }
                catch (Exception ex)
                {
                    MessageBox.Show(UiText.T("تعذر تحميل المندوبين: ", "Failed to load delegates: ") + ex.Message);
                }
                await ReloadAsync();
            };
        }

        private async Task ReloadAsync()
        {
            try
            {
                var from = FromPicker.SelectedDate ?? DateTime.Today;
                var to = ToPicker.SelectedDate ?? DateTime.Today;
                if (to < from) { MessageBox.Show(UiText.T("تاريخ النهاية قبل تاريخ البداية.", "The end date is before the start date.")); return; }
                var rows = await BusyGuard.RunAsync(this, () => _operations.GetSalesReportAsync((DelegateCombo.SelectedItem as DelegatePickerItem)?.Id, from, to));
                ReportGrid.ItemsSource = rows;
                SummaryText.Text = $"عدد الفواتير: {rows.Count}  —  المبيعات: {rows.Where(r => !r.IsReturn).Sum(r => r.Total):0.000}  —  المرتجعات: {Math.Abs(rows.Where(r => r.IsReturn).Sum(r => r.Total)):0.000}  —  الصافي: {rows.Where(r => !r.IsReturn).Sum(r => r.Total) - Math.Abs(rows.Where(r => r.IsReturn).Sum(r => r.Total)):0.000}";
            }
            catch (Exception ex)
            {
                MessageBox.Show(UiText.T("تعذر تحميل التقرير: ", "Failed to load the report: ") + ex.Message);
            }
        }

        private void ExportBtn_Click(object sender, RoutedEventArgs e) => AccountingReportExporter.Run(sender, BuildReport, this);

        private ReportData BuildReport()
            => new ReportData { Title = UiText.T("مبيعات المندوبين التفصيلية", "Delegate sales details"), FileName = "DelegateSales" }
                .AddInfo(UiText.T("المندوب", "Delegate"), DelegateCombo.Text)
                .AddInfo(UiText.T("من تاريخ", "From date"), FromPicker.SelectedDate?.ToString("dd/MM/yyyy"))
                .AddInfo(UiText.T("إلى تاريخ", "To date"), ToPicker.SelectedDate?.ToString("dd/MM/yyyy"))
                .AddInfo(UiText.T("الملخص", "Summary"), SummaryText.Text)
                .AddSection(AccountingReportExporter.FromDataGrid(ReportGrid));

        private async void ReportGrid_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (ReportGrid.SelectedItem is not DelegateSalesReportRow row || row.InvoiceId <= 0) return;
            try { await _navigation.OpenSourceDocument("Invoice", row.InvoiceId); }
            catch (Exception ex) { MessageBox.Show(UiText.T("تعذر فتح الفاتورة: ", "Failed to open the invoice: ") + ex.Message); }
        }

        private async void Show_Click(object sender, RoutedEventArgs e) => await ReloadAsync();
    }
}
