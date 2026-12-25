using RaccoonWarehouse.Helpers.Localization;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;

namespace RaccoonWarehouse.Invoices;

/// <summary>
/// The return quantities of one purchase invoice. It shows the lines held by PurchaseReturnWindow
/// and calls its save; the checks, amounts and posting all stay there.
/// </summary>
public partial class PurchaseReturnLinesWindow : Window
{
    private readonly Func<Task<bool>> _saveReturn;
    private bool _saving;

    public PurchaseReturnLinesWindow(
        string invoiceText,
        string paymentText,
        string supplierText,
        ObservableCollection<PurchaseReturnWindow.PurchaseReturnLineRow> lines,
        Func<Task<bool>> saveReturn)
    {
        _saveReturn = saveReturn;
        InitializeComponent();
        UiText.ApplyWindow(this);
        ApplyTexts();
        SelectedInvoiceText.Text = invoiceText;
        PaymentMethodText.Text = paymentText;
        SupplierText.Text = supplierText;
        LinesGrid.ItemsSource = lines;
        LinesGrid.IsEnabled = lines.Count > 0;
    }

    // Screen texts: Arabic, or English when the program runs in English.
    private void ApplyTexts()
    {
        Title = UiText.T("كميات الإرجاع", "Return Quantities");
        HeaderTitleText.Text = UiText.T("مرتجع مشتريات", "Purchase Return");
        LinesTitleText.Text = UiText.T("كميات الإرجاع", "Return Quantities");
        SaveButton.Content = UiText.T("حفظ مرتجع المشتريات", "Save Purchase Return");
        CloseButton.Content = UiText.T("إغلاق", "Close");

        PurchaseReturnWindow.SetHeaders(LinesGrid,
            UiText.T("الصنف", "Product"),
            UiText.T("المدفوع الأصلي", "Original paid"),
            UiText.T("المدفوع المتبقي", "Remaining paid"),
            UiText.T("المدفوع المرتجع", "Returned paid"),
            UiText.T("المجاني الأصلي", "Original free"),
            UiText.T("المجاني المتبقي", "Remaining free"),
            UiText.T("المجاني المرتجع", "Returned free"),
            UiText.T("الانتهاء", "Expiry"));
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_saving)
            return;

        // Commit a cell that is still being edited so its value is saved.
        LinesGrid.CommitEdit(DataGridEditingUnit.Cell, true);
        LinesGrid.CommitEdit(DataGridEditingUnit.Row, true);

        var saved = false;
        try
        {
            _saving = true;
            SaveButton.IsEnabled = false;
            CloseButton.IsEnabled = false;
            saved = await _saveReturn();
        }
        finally
        {
            _saving = false;
            SaveButton.IsEnabled = true;
            CloseButton.IsEnabled = true;
        }

        // Not saved: the message was shown and the entered quantities stay here.
        if (saved)
            DialogResult = true;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    // The window stays open until a running save has finished.
    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_saving)
            e.Cancel = true;
    }
}
