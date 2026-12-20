using RaccoonWarehouse.Application.Service.GoodsReceipts;
using RaccoonWarehouse.Common.Loading;
using RaccoonWarehouse.Core.Permissions;
using PermissionOperation = RaccoonWarehouse.Domain.Enums.PermissionOperation;
using RaccoonWarehouse.Domain.GoodsReceipts.DTOs;
using RaccoonWarehouse.Helpers.Localization;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using PurchasingText = RaccoonWarehouse.Localization.PurchasingText;

namespace RaccoonWarehouse.GoodsReceipts;

// Goods receipts are documentation only: saving never moves stock.
// Stock is entered only when the purchase invoice is posted.
public partial class GoodsReceiptsWindow : Window
{
    private const string PermissionArea = "Purchasing.PurchaseRequests";
    private readonly IGoodsReceiptService _service;
    private readonly ILoadingService _loading;
    private readonly IPermissionService _permissions;
    private readonly ObservableCollection<ReceivablePurchaseOrderDto> _orders = new();
    private readonly ObservableCollection<EntryRow> _entryLines = new();
    private readonly ObservableCollection<GoodsReceiptListDto> _receipts = new();
    private int? _initialOrderId;
    private bool _saving;
    private bool _loadingOrders;

    public GoodsReceiptsWindow(IGoodsReceiptService service, ILoadingService loading, IPermissionService permissions)
    {
        _service = service;
        _loading = loading;
        _permissions = permissions;
        InitializeComponent();
        PurchaseOrderComboBox.ItemsSource = _orders;
        EntryGrid.ItemsSource = _entryLines;
        ReceiptsGrid.ItemsSource = _receipts;
        ReceiptDatePicker.SelectedDate = DateTime.Today;
        UiText.ApplyWindow(this);
        SaveButton.Visibility = _permissions.Can(PermissionArea, PermissionOperation.Create) ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Opens the window with this purchase order selected (from the PO list).</summary>
    public void SelectOrder(int purchaseOrderId)
    {
        _initialOrderId = purchaseOrderId;
        if (IsLoaded) _ = ReloadAllAsync();
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e) => await ReloadAllAsync();
    private async void Refresh_Click(object sender, RoutedEventArgs e) => await ReloadAllAsync();
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private async Task ReloadAllAsync()
    {
        _loading.Show();
        try
        {
            await LoadOrdersAsync();
            await LoadReceiptsAsync();
            if (_initialOrderId is int id)
            {
                MainTabs.SelectedIndex = 0;
                PurchaseOrderComboBox.SelectedItem = _orders.FirstOrDefault(x => x.Id == id);
                _initialOrderId = null;
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, UiText.T("تعذر تحميل البيانات.", "Could not load data.") + Environment.NewLine + ex.Message,
                UiText.T("خطأ", "Error"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { _loading.Hide(); }
    }

    private async Task LoadOrdersAsync()
    {
        var selectedId = (PurchaseOrderComboBox.SelectedItem as ReceivablePurchaseOrderDto)?.Id;
        var result = await _service.GetReceivablePurchaseOrdersAsync();
        if (!result.Success) { MessageBox.Show(PurchasingText.Message(result.Message), UiText.T("خطأ", "Error")); return; }
        _loadingOrders = true;
        try
        {
            _orders.Clear();
            foreach (var order in result.Data ?? new()) _orders.Add(order);
            PurchaseOrderComboBox.SelectedItem = _orders.FirstOrDefault(x => x.Id == selectedId);
        }
        finally { _loadingOrders = false; }
        await LoadEntryLinesAsync();
    }

    private async Task LoadReceiptsAsync()
    {
        var result = await _service.GetListAsync();
        if (!result.Success) { MessageBox.Show(PurchasingText.Message(result.Message), UiText.T("خطأ", "Error")); return; }
        _receipts.Clear();
        foreach (var receipt in result.Data ?? new()) _receipts.Add(receipt);
        ReceiptLinesGrid.ItemsSource = null;
    }

    private async void PurchaseOrderComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingOrders) return;
        _loading.Show();
        try { await LoadEntryLinesAsync(); }
        finally { _loading.Hide(); }
    }

    private async Task LoadEntryLinesAsync()
    {
        _entryLines.Clear();
        var order = PurchaseOrderComboBox.SelectedItem as ReceivablePurchaseOrderDto;
        SupplierTextBox.Text = order?.SupplierName ?? string.Empty;
        if (order == null) return;
        var result = await _service.GetEntryLinesAsync(order.Id);
        if (!result.Success) { MessageBox.Show(PurchasingText.Message(result.Message), UiText.T("خطأ", "Error")); return; }
        foreach (var line in result.Data ?? new()) _entryLines.Add(new EntryRow(line));
    }

    private void FillRemaining_Click(object sender, RoutedEventArgs e)
    {
        EntryGrid.CommitEdit(DataGridEditingUnit.Row, true);
        foreach (var row in _entryLines.Where(x => x.RemainingQuantity > 0))
            row.QuantityReceived = row.RemainingQuantity;
    }

    private void ReceiptsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        ReceiptLinesGrid.ItemsSource = (ReceiptsGrid.SelectedItem as GoodsReceiptListDto)?.Lines;

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_saving) return;
        EntryGrid.CommitEdit(DataGridEditingUnit.Cell, true);
        EntryGrid.CommitEdit(DataGridEditingUnit.Row, true);

        if (PurchaseOrderComboBox.SelectedItem is not ReceivablePurchaseOrderDto order)
        { Notice(UiText.T("اختر أمر الشراء أولاً.", "Select a purchase order first.")); return; }

        var rows = _entryLines.Where(x => x.QuantityReceived > 0).ToList();
        if (rows.Count == 0)
        { Notice(UiText.T("أدخل الكمية المستلمة لصنف واحد على الأقل.", "Enter a received quantity for at least one item.")); return; }

        foreach (var row in rows)
        {
            if (row.QuantityDamaged < 0 || row.QuantityRejected < 0 || row.FreeQuantity < 0 || row.QuantityAccepted < 0)
            { Notice(UiText.T($"كميات غير صحيحة للصنف: {row.ProductName}", $"Invalid quantities for: {row.ProductName}")); return; }
            if (row.QuantityAccepted > row.RemainingQuantity)
            { Notice(UiText.T($"الكمية المقبولة أكبر من المتبقي للصنف: {row.ProductName}", $"Accepted quantity exceeds the remaining quantity for: {row.ProductName}")); return; }
            if (row.QuantityDamaged + row.QuantityRejected > 0 && string.IsNullOrWhiteSpace(row.RejectionReason))
            { Notice(UiText.T($"اكتب سبب الرفض / التلف للصنف: {row.ProductName}", $"Enter the rejection / damage reason for: {row.ProductName}")); return; }
            if (!row.TryGetExpiry(out var expiry))
            { Notice(UiText.T($"تاريخ الانتهاء غير صحيح للصنف: {row.ProductName} (مثال 31/12/2027 أو 12/2027)", $"Invalid expiry date for: {row.ProductName} (e.g. 31/12/2027 or 12/2027)")); return; }
            if (row.QuantityAccepted > 0 && !expiry.HasValue)
            { Notice(UiText.T($"تاريخ الانتهاء مطلوب للصنف: {row.ProductName}", $"Expiry date is required for: {row.ProductName}")); return; }
        }

        if (MessageBox.Show(this,
                UiText.T("سيتم حفظ الاستلام للتوثيق فقط بدون أي حركة مخزون. هل تريد المتابعة؟",
                         "The receipt will be saved for documentation only, without any stock movement. Continue?"),
                UiText.T("تأكيد الحفظ", "Confirm save"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        var dto = new GoodsReceiptWriteDto
        {
            PurchaseOrderId = order.Id,
            ReceiptDate = ReceiptDatePicker.SelectedDate?.Date.Add(DateTime.Now.TimeOfDay) ?? DateTime.Now,
            Notes = NotesTextBox.Text,
            Lines = rows.Select(row =>
            {
                row.TryGetExpiry(out var expiry);
                return new GoodsReceiptLineWriteDto
                {
                    PurchaseOrderLineId = row.PurchaseOrderLineId,
                    ProductId = row.ProductId,
                    ProductUnitId = row.ProductUnitId,
                    QuantityShipped = row.QuantityReceived,
                    QuantityReceived = row.QuantityReceived,
                    QuantityAccepted = row.QuantityAccepted,
                    QuantityRejected = row.QuantityRejected,
                    QuantityDamaged = row.QuantityDamaged,
                    FreeQuantity = row.FreeQuantity,
                    BatchNumber = row.BatchNumber,
                    ExpiryDate = expiry,
                    RejectionReason = row.RejectionReason
                };
            }).ToList()
        };

        _saving = true;
        _loading.Show();
        try
        {
            var result = await _service.CreateAsync(dto);
            _loading.Hide();
            if (!result.Success) { MessageBox.Show(this, PurchasingText.Message(result.Message), UiText.T("خطأ", "Error"), MessageBoxButton.OK, MessageBoxImage.Error); return; }
            MessageBox.Show(this,
                UiText.T($"تم حفظ الاستلام {result.Data?.ReceiptNumber} للتوثيق. البضاعة تدخل المخزون عند ترحيل فاتورة الشراء.",
                         $"Receipt {result.Data?.ReceiptNumber} saved for documentation. Stock is entered when the purchase invoice is posted."),
                UiText.T("نجاح", "Success"), MessageBoxButton.OK, MessageBoxImage.Information);
            NotesTextBox.Clear();
            await ReloadAllAsync();
        }
        catch (Exception ex)
        {
            _loading.Hide();
            MessageBox.Show(this, ex.Message, UiText.T("خطأ", "Error"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { _loading.Hide(); _saving = false; }
    }

    // Goods receipt note for the receipt selected in the history tab (documentation only; values locked).
    private void PrintReceipt_Click(object sender, RoutedEventArgs e)
    {
        if (ReceiptsGrid.SelectedItem is not GoodsReceiptListDto receipt)
        {
            Notice(UiText.T("اختر استلاماً من تبويب سجل الاستلامات أولاً.", "Select a receipt in the receipts history tab first."));
            return;
        }
        try { RaccoonWarehouse.Helpers.Pdf.DocumentPrintRuntime.Preview(BuildReceiptDocument(receipt), this); }
        catch (Exception ex) { MessageBox.Show(ex.Message, UiText.T("خطأ", "Error")); }
    }

    private static string ReceiptStatusText(RaccoonWarehouse.Domain.Enums.GoodsReceiptStatus status) => status switch
    {
        RaccoonWarehouse.Domain.Enums.GoodsReceiptStatus.Draft => UiText.T("مسودة", "Draft"),
        RaccoonWarehouse.Domain.Enums.GoodsReceiptStatus.QualityCheck => UiText.T("فحص الجودة", "Quality check"),
        RaccoonWarehouse.Domain.Enums.GoodsReceiptStatus.Accepted => UiText.T("مقبول", "Accepted"),
        RaccoonWarehouse.Domain.Enums.GoodsReceiptStatus.Rejected => UiText.T("مرفوض", "Rejected"),
        RaccoonWarehouse.Domain.Enums.GoodsReceiptStatus.Reversed => UiText.T("معكوس", "Reversed"),
        _ => status.ToString()
    };

    private static RaccoonWarehouse.Helpers.Pdf.FormDocument BuildReceiptDocument(GoodsReceiptListDto r)
    {
        static string N(decimal value) => RaccoonWarehouse.Helpers.Pdf.FormDocument.N(value);
        var lines = r.Lines ?? new List<GoodsReceiptLineViewDto>();
        return new RaccoonWarehouse.Helpers.Pdf.FormDocument
        {
            FileName = "GoodsReceipt-" + r.ReceiptNumber,
            Title = UiText.T("سند استلام بضاعة — GRN", "Goods Receipt Note — GRN"),
            Number = r.ReceiptNumber,
            Landscape = true,
            Branding = RaccoonWarehouse.Helpers.Pdf.DocumentPrintRuntime.Branding(),
            Info = new()
            {
                new(UiText.T("أمر الشراء", "Purchase order"), r.OrderNumber ?? "—"),
                new(UiText.T("المورد", "Supplier"), r.SupplierName ?? "—"),
                new(UiText.T("تاريخ الاستلام", "Receipt date"), RaccoonWarehouse.Helpers.Pdf.FormDocument.D(r.ReceiptDate, true)),
                new(UiText.T("استلمها", "Received by"), r.ReceivedByName ?? "—"),
                new(UiText.T("الحالة", "Status"), ReceiptStatusText(r.Status)),
                new(UiText.T("عدد الأصناف", "Items"), lines.Count.ToString(CultureInfo.InvariantCulture)),
            },
            Tables = new()
            {
                new RaccoonWarehouse.Helpers.Pdf.FormTable
                {
                    Headers = new[]
                    {
                        UiText.T("الصنف / الباركود", "Item / Barcode"), UiText.T("الوحدة", "Unit"), UiText.T("المستلم", "Received"), UiText.T("المقبول", "Accepted"),
                        UiText.T("تالف", "Damaged"), UiText.T("مرفوض", "Rejected"), UiText.T("مجاني", "Free"), UiText.T("تاريخ الانتهاء", "Expiry"),
                        UiText.T("التشغيلة", "Batch"), UiText.T("سبب الرفض / التلف", "Rejection / damage reason")
                    },
                    Widths = new float[] { 4f, 1f, 1.1f, 1.1f, 1f, 1f, 1f, 1.3f, 1.2f, 2.2f },
                    Rows = lines.Select(l => new[]
                    {
                        (l.ProductName ?? "—") + (string.IsNullOrWhiteSpace(l.Barcode) ? "" : "\n" + l.Barcode), l.UnitName ?? "—",
                        N(l.QuantityReceived), N(l.QuantityAccepted), N(l.QuantityDamaged), N(l.QuantityRejected), N(l.FreeQuantity),
                        RaccoonWarehouse.Helpers.Pdf.FormDocument.D(l.ExpiryDate), l.BatchNumber ?? "—", l.RejectionReason ?? ""
                    }).ToList()
                }
            },
            Totals = new()
            {
                new(UiText.T("إجمالي المستلم", "Total received"), N(lines.Sum(x => x.QuantityReceived))),
                new(UiText.T("إجمالي التالف والمرفوض", "Total damaged and rejected"), N(lines.Sum(x => x.QuantityDamaged + x.QuantityRejected))),
                new(UiText.T("إجمالي المقبول", "Total accepted"), N(lines.Sum(x => x.QuantityAccepted))),
            },
            Notes = r.Notes,
            ClosingText = UiText.T("سند توثيق فقط: لا يحرّك المخزون. المخزون يدخل عند ترحيل فاتورة المشتريات.",
                "Documentation only: this receipt does not move stock. Stock is entered when the purchase invoice is posted."),
            Signatures = new[] { UiText.T("المستلم / أمين المستودع", "Received by / storekeeper"), UiText.T("مندوب المورد", "Supplier representative"), UiText.T("المراجعة والاعتماد", "Reviewed and approved") }
        };
    }

    private void Notice(string message) =>
        MessageBox.Show(this, message, UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);

    /// <summary>Editable grid row. Accepted = received − damaged − rejected.</summary>
    private sealed class EntryRow : INotifyPropertyChanged
    {
        private static readonly string[] DayFormats = { "dd/MM/yyyy", "d/M/yyyy", "dd-MM-yyyy", "d-M-yyyy", "yyyy-MM-dd" };
        private static readonly string[] MonthFormats = { "MM/yyyy", "M/yyyy", "MM-yyyy", "M-yyyy" };
        private decimal _received, _damaged, _rejected, _free;
        private string? _expiryText, _batch, _reason;

        public EntryRow(GoodsReceiptEntryLineDto line)
        {
            PurchaseOrderLineId = line.PurchaseOrderLineId;
            ProductId = line.ProductId;
            ProductUnitId = line.ProductUnitId;
            ProductName = line.ProductName;
            Barcode = line.Barcode;
            UnitName = line.UnitName;
            OrderedQuantity = line.OrderedQuantity;
            PreviouslyReceived = line.PreviouslyReceived;
            RemainingQuantity = line.RemainingQuantity;
            _expiryText = line.ExpiryDate?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        }

        public int PurchaseOrderLineId { get; }
        public int ProductId { get; }
        public int ProductUnitId { get; }
        public string? ProductName { get; }
        public string? Barcode { get; }
        public string? UnitName { get; }
        public decimal OrderedQuantity { get; }
        public decimal PreviouslyReceived { get; }
        public decimal RemainingQuantity { get; }
        public decimal QuantityAccepted => _received - _damaged - _rejected;

        public decimal QuantityReceived { get => _received; set { _received = value; Changed(); Changed(nameof(QuantityAccepted)); } }
        public decimal QuantityDamaged { get => _damaged; set { _damaged = value; Changed(); Changed(nameof(QuantityAccepted)); } }
        public decimal QuantityRejected { get => _rejected; set { _rejected = value; Changed(); Changed(nameof(QuantityAccepted)); } }
        public decimal FreeQuantity { get => _free; set { _free = value; Changed(); } }
        public string? ExpiryText { get => _expiryText; set { _expiryText = value; Changed(); } }
        public string? BatchNumber { get => _batch; set { _batch = value; Changed(); } }
        public string? RejectionReason { get => _reason; set { _reason = value; Changed(); } }

        /// <summary>Empty text → true with null. Month/year → last day of that month. Arabic digits accepted.</summary>
        public bool TryGetExpiry(out DateTime? expiry)
        {
            expiry = null;
            var text = NormalizeDigits(_expiryText)?.Trim();
            if (string.IsNullOrEmpty(text)) return true;
            if (DateTime.TryParseExact(text, DayFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            { expiry = day.Date; return true; }
            if (DateTime.TryParseExact(text, MonthFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var month))
            { expiry = new DateTime(month.Year, month.Month, DateTime.DaysInMonth(month.Year, month.Month)); return true; }
            return false;
        }

        private static string? NormalizeDigits(string? text)
        {
            if (text == null) return null;
            var chars = text.ToCharArray();
            for (var i = 0; i < chars.Length; i++)
            {
                if (chars[i] >= '\u0660' && chars[i] <= '\u0669') chars[i] = (char)('0' + (chars[i] - '\u0660'));
                else if (chars[i] >= '\u06F0' && chars[i] <= '\u06F9') chars[i] = (char)('0' + (chars[i] - '\u06F0'));
            }
            return new string(chars);
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
