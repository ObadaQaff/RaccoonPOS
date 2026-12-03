using RaccoonWarehouse.Application.Service.Invoices;
using RaccoonWarehouse.Common.Loading;
using RaccoonWarehouse.Helpers.Localization;
using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

namespace RaccoonWarehouse.Reports;

public partial class InvoiceCostRepairPreview : Window
{
    private readonly IInvoiceService _invoiceService;
    private readonly ILoadingService _loadingService;

    public InvoiceCostRepairPreview(IInvoiceService invoiceService, ILoadingService loadingService)
    {
        InitializeComponent();
        _invoiceService = invoiceService;
        _loadingService = loadingService;
        UiText.ApplyWindow(this);
        Loaded += async (_, _) => await LoadPreviewAsync();
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e) => await LoadPreviewAsync();

    private async Task LoadPreviewAsync()
    {
        try
        {
            _loadingService.Show();
            var from = FromDatePicker.SelectedDate?.Date;
            var to = ToDatePicker.SelectedDate?.Date.AddDays(1).AddTicks(-1);
            var result = await _invoiceService.GetZeroCostInvoiceRepairPreviewAsync(from, to);
            if (!result.Success)
                throw new InvalidOperationException(result.Message ?? UiText.T("تعذر تحميل المعاينة.", "Could not load the preview."));

            var rows = result.Data ?? new();
            PreviewGrid.ItemsSource = rows;
            SummaryText.Text = UiText.IsEnglish
                ? $"{rows.Count} line(s); Ready: {rows.Count(row => row.SuggestedUnitCost.HasValue)}"
                : $"عدد السطور: {rows.Count}؛ القابلة للمطابقة: {rows.Count(row => row.SuggestedUnitCost.HasValue)}";
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, UiText.T("خطأ", "Error"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _loadingService.Hide();
        }
    }
}
