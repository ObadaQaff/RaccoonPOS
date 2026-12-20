using RaccoonWarehouse.Application.Service.Products;
using RaccoonWarehouse.Application.Service.PurchaseOrders;
using RaccoonWarehouse.Application.Service.Stocks;
using RaccoonWarehouse.Common.Loading;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.PurchaseOrders.DTOs;
using RaccoonWarehouse.Helpers;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Invoices;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using PurchasingText = RaccoonWarehouse.Localization.PurchasingText;

namespace RaccoonWarehouse.PurchaseOrders;

/// <summary>
/// Edits a Submitted or Rejected purchase order (documentation only, no stock/accounting).
/// Saving a Rejected order sends it back for approval. PayInvoice is not involved.
/// </summary>
public partial class PurchaseOrderEditWindow : Window
{
    private readonly IPurchaseOrderService _service;
    private readonly IProductService _productService;
    private readonly IStockService _stockService;
    private readonly ILoadingService _loading;
    private readonly ObservableCollection<EditLine> _lines = new();
    private PurchaseOrderWriteDto? _order;
    private bool _saving;

    public PurchaseOrderEditWindow(
        IPurchaseOrderService service,
        IProductService productService,
        IStockService stockService,
        ILoadingService loading)
    {
        _service = service;
        _productService = productService;
        _stockService = stockService;
        _loading = loading;
        InitializeComponent();
        LinesGrid.ItemsSource = _lines;
        UiText.ApplyWindow(this);
    }

    /// <summary>Loads the order; returns false (with a message) when it cannot be edited.</summary>
    public async Task<bool> LoadAsync(int orderId)
    {
        _loading.Show();
        try
        {
            var result = await _service.GetByIdAsync(orderId);
            if (!result.Success || result.Data == null)
            {
                _loading.Hide();
                MessageBox.Show(PurchasingText.Message(result.Message), UiText.T("خطأ", "Error"), MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }

            var order = result.Data;
            if (order.Status is not (PurchaseOrderStatus.Submitted or PurchaseOrderStatus.Rejected))
            {
                _loading.Hide();
                MessageBox.Show(PurchasingText.Message("Only submitted or rejected purchase orders can be edited."),
                    UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            _order = order;
            OrderSummaryText.Text = order.OrderNumber;
            StatusText.Text = PurchasingText.Label(order.Status);
            SupplierTextBox.Text = order.SupplierName ?? "-";
            OrderNumberTextBox.Text = order.OrderNumber;
            DocumentDatePicker.SelectedDate = order.DocumentDate ?? DateTime.Today;
            OrderDiscountTextBox.Text = (order.DiscountAmount ?? 0m).ToString("0.###", CultureInfo.InvariantCulture);
            TaxBasisTextBox.Text = order.CostPriceIncludesTax ? UiText.T("نعم", "Yes") : UiText.T("لا", "No");
            NotesTextBox.Text = order.Notes ?? string.Empty;

            _lines.Clear();
            foreach (var line in order.Lines)
                AddLine(EditLine.FromDto(line));
            UpdateTotals();
            return true;
        }
        catch (Exception ex)
        {
            _loading.Hide();
            MessageBox.Show(UiText.T("تعذر تحميل أمر الشراء.", "Could not load the purchase order.") + Environment.NewLine + ex.Message,
                UiText.T("خطأ", "Error"), MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
        finally
        {
            _loading.Hide();
        }
    }

    private void AddLine(EditLine line)
    {
        line.PropertyChanged += (_, _) => UpdateTotals();
        _lines.Add(line);
    }

    private void UpdateTotals()
    {
        if (TotalAmountText == null || LineCountText == null)
            return;
        var subtotal = _lines.Sum(x => x.NetAmount);
        EditableDocumentGrid.TryParseDecimal(OrderDiscountTextBox?.Text, out var discount);
        discount = Math.Clamp(discount, 0m, subtotal);
        LineCountText.Text = _lines.Count.ToString(CultureInfo.InvariantCulture);
        TotalAmountText.Text = (subtotal - discount).ToString("N3", CultureInfo.InvariantCulture);
    }

    private void OrderDiscount_TextChanged(object sender, TextChangedEventArgs e) => UpdateTotals();

    // ===================== Lines =====================

    private void AddProduct_Click(object sender, RoutedEventArgs e)
    {
        if (_order == null)
            return;
        try
        {
            var searchWindow = new PurchaseProductSearchWindow(
                _productService,
                _stockService,
                AddProductAsync,
                supplierId: _order.SupplierId)
            {
                Owner = this
            };
            searchWindow.ShowDialog();
        }
        catch (Exception ex)
        {
            MessageBox.Show(UiText.T($"تعذر فتح شاشة اختيار الأصناف: {ex.Message}", $"Could not open the product selector: {ex.Message}"),
                UiText.T("خطأ", "Error"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private Task<bool> AddProductAsync(PurchaseProductSearchWindow.PurchaseProductSearchRow row)
    {
        if (row.ProductUnitId <= 0)
        {
            MessageBox.Show(UiText.T("الصنف المختار ليس له وحدة شراء.", "The selected product has no purchase unit."),
                UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return Task.FromResult(false);
        }

        var quantity = row.Quantity > 0m ? row.Quantity : 1m;
        var existing = _lines.FirstOrDefault(x => x.ProductId == row.Product.Id && x.ProductUnitId == row.ProductUnitId);
        if (existing != null)
        {
            existing.Quantity += quantity;
            LinesGrid.SelectedItem = existing;
            LinesGrid.ScrollIntoView(existing);
            return Task.FromResult(true);
        }

        var cost = row.PurchasePrice > 0m ? row.PurchasePrice : row.SelectedUnit?.PurchasePrice ?? 0m;
        var line = new EditLine
        {
            ProductId = row.Product.Id,
            ProductUnitId = row.ProductUnitId,
            ProductName = row.ProductName,
            UnitName = row.UnitName,
            Quantity = quantity,
            UnitCost = cost
        };
        if (row.ExpiryDate > DateTime.MinValue && row.ExpiryDate.Date > DateTime.Today)
            line.ExpiryDate = row.ExpiryDate.Date;
        AddLine(line);
        LinesGrid.SelectedItem = line;
        LinesGrid.ScrollIntoView(line);
        return Task.FromResult(true);
    }

    private void RemoveLine_Click(object sender, RoutedEventArgs e)
    {
        if (LinesGrid.SelectedItem is not EditLine line)
        {
            MessageBox.Show(UiText.T("اختر سطراً أولاً.", "Select a line first."), UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (MessageBox.Show(UiText.T($"حذف الصنف {line.ProductName} من الأمر؟", $"Remove {line.ProductName} from the order?"),
                UiText.T("تأكيد الحذف", "Confirm delete"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        _lines.Remove(line);
        UpdateTotals();
    }

    // Validates numeric cells (Arabic digits allowed) before the binding updates the row.
    private void LinesGrid_CellEditEnding(object? sender, DataGridCellEditEndingEventArgs e)
    {
        if (e.EditAction != DataGridEditAction.Commit || e.EditingElement is not TextBox textBox || e.Row.Item is not EditLine line)
            return;

        var path = ((e.Column as DataGridBoundColumn)?.Binding as System.Windows.Data.Binding)?.Path?.Path;
        var isQuantity = path == nameof(EditLine.Quantity);
        var isCost = path == nameof(EditLine.UnitCost);
        var isDiscount = path == nameof(EditLine.LineDiscountAmount);
        if (!isQuantity && !isCost && !isDiscount)
            return;

        if (!EditableDocumentGrid.TryParseDecimal(textBox.Text, out var value)
            || (isQuantity && value <= 0m)
            || (isCost && value < 0m)
            || (isDiscount && (value < 0m || value > line.Quantity * line.UnitCost)))
        {
            var message = isQuantity
                ? UiText.T("الكمية يجب أن تكون أكبر من صفر.", "Quantity must be greater than zero.")
                : isCost
                    ? UiText.T("التكلفة يجب أن تكون صفراً أو أكثر.", "Cost must be zero or more.")
                    : UiText.T("الخصم يجب أن يكون بين صفر وإجمالي السطر.", "Discount must be between zero and the line total.");
            MessageBox.Show(message, UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
            e.Cancel = true;
            return;
        }

        // Hand the binding an invariant number so it parses the same in every UI culture.
        textBox.Text = value.ToString(CultureInfo.InvariantCulture);
    }

    // ===================== Save =====================

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_order == null || _saving)
            return;

        LinesGrid.CommitEdit(DataGridEditingUnit.Cell, true);
        LinesGrid.CommitEdit(DataGridEditingUnit.Row, true);

        if (_lines.Count == 0)
        {
            MessageBox.Show(UiText.T("أضف صنفاً واحداً على الأقل.", "Add at least one line."), UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (_lines.Any(x => x.Quantity <= 0m || x.UnitCost < 0m))
        {
            MessageBox.Show(UiText.T("تأكد أن كل الكميات أكبر من صفر والتكاليف غير سالبة.", "Make sure every quantity is above zero and no cost is negative."),
                UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (_lines.Any(x => x.HasInvalidExpiry))
        {
            MessageBox.Show(UiText.T("تاريخ الانتهاء غير صحيح. استخدم الصيغة يوم/شهر/سنة.", "Invalid expiry date. Use day/month/year."),
                UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var discountText = OrderDiscountTextBox.Text.Trim();
        var discount = 0m;
        if (discountText.Length > 0 && (!EditableDocumentGrid.TryParseDecimal(discountText, out discount) || discount < 0m))
        {
            MessageBox.Show(UiText.T("خصم الأمر غير صحيح.", "Invalid order discount."), UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var confirm = _order.Status == PurchaseOrderStatus.Rejected
            ? UiText.T("سيتم حفظ التعديلات وإعادة إرسال الأمر للاعتماد. هل تريد المتابعة؟", "Changes will be saved and the order sent for approval again. Continue?")
            : UiText.T("هل تريد حفظ التعديلات على أمر الشراء؟", "Save the changes to the purchase order?");
        if (MessageBox.Show(confirm, UiText.T("تأكيد الحفظ", "Confirm save"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        var dto = new PurchaseOrderWriteDto
        {
            Id = _order.Id,
            OrderNumber = _order.OrderNumber,
            SupplierId = _order.SupplierId,
            WarehouseId = _order.WarehouseId,
            CurrencyId = _order.CurrencyId,
            PaymentType = _order.PaymentType,
            CostPriceIncludesTax = _order.CostPriceIncludesTax,
            DocumentDate = DocumentDatePicker.SelectedDate ?? _order.DocumentDate,
            DueDate = _order.DueDate,
            Notes = string.IsNullOrWhiteSpace(NotesTextBox.Text) ? null : NotesTextBox.Text.Trim(),
            DiscountAmount = discount,
            Lines = _lines.Select(x => x.ToDto()).ToList()
        };

        _saving = true;
        SaveButton.IsEnabled = false;
        _loading.Show();
        try
        {
            var result = await _service.UpdateAsync(dto);
            _loading.Hide();
            MessageBox.Show(PurchasingText.Message(result.Message),
                result.Success ? UiText.T("تم الحفظ", "Saved") : UiText.T("خطأ", "Error"),
                MessageBoxButton.OK, result.Success ? MessageBoxImage.Information : MessageBoxImage.Error);
            if (result.Success)
            {
                DialogResult = true;
                Close();
            }
        }
        catch (Exception ex)
        {
            _loading.Hide();
            MessageBox.Show(UiText.T("تعذر حفظ أمر الشراء.", "Could not save the purchase order.") + Environment.NewLine + ex.Message,
                UiText.T("خطأ", "Error"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _loading.Hide();
            _saving = false;
            SaveButton.IsEnabled = true;
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    // ===================== Row model =====================

    public sealed class EditLine : INotifyPropertyChanged
    {
        private decimal _quantity;
        private decimal _unitCost;
        private decimal _lineDiscountAmount;
        private string _expiryText = string.Empty;

        public int Id { get; init; }
        public int? PurchaseRequestLineId { get; init; }
        public int ProductId { get; init; }
        public int ProductUnitId { get; init; }
        public string ProductName { get; init; } = string.Empty;
        public string UnitName { get; init; } = string.Empty;
        public decimal UnitPrice { get; init; }
        public decimal FreeQuantity { get; init; }

        public decimal Quantity { get => _quantity; set { _quantity = value; Changed(); Changed(nameof(NetAmount)); } }
        public decimal UnitCost { get => _unitCost; set { _unitCost = value; Changed(); Changed(nameof(NetAmount)); } }
        public decimal LineDiscountAmount { get => _lineDiscountAmount; set { _lineDiscountAmount = value; Changed(); Changed(nameof(NetAmount)); } }

        public DateTime? ExpiryDate { get; set; }
        public bool HasInvalidExpiry { get; private set; }
        public string ExpiryText
        {
            get => _expiryText;
            set
            {
                _expiryText = value?.Trim() ?? string.Empty;
                if (_expiryText.Length == 0)
                {
                    ExpiryDate = null;
                    HasInvalidExpiry = false;
                }
                else if (DateInputParser.TryParse(_expiryText, out var date))
                {
                    ExpiryDate = date.Date;
                    HasInvalidExpiry = false;
                    _expiryText = date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
                }
                else
                {
                    HasInvalidExpiry = true;
                }
                Changed();
            }
        }

        public decimal NetAmount => Math.Max(0m, Math.Round(Quantity * UnitCost, 3) - LineDiscountAmount);
        public string SourceText => PurchaseRequestLineId.HasValue ? UiText.T("من طلب شراء", "From PR") : string.Empty;

        public static EditLine FromDto(PurchaseOrderLineWriteDto line)
        {
            var row = new EditLine
            {
                Id = line.Id,
                PurchaseRequestLineId = line.PurchaseRequestLineId,
                ProductId = line.ProductId,
                ProductUnitId = line.ProductUnitId,
                ProductName = line.ProductName ?? string.Empty,
                UnitName = line.UnitName ?? string.Empty,
                UnitPrice = line.UnitPrice,
                FreeQuantity = line.FreeQuantity,
                Quantity = line.Quantity,
                UnitCost = line.UnitCost,
                LineDiscountAmount = line.LineDiscountAmount
            };
            row.ExpiryDate = line.ExpiryDate;
            row._expiryText = line.ExpiryDate?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? string.Empty;
            return row;
        }

        public PurchaseOrderLineWriteDto ToDto() => new()
        {
            Id = Id,
            PurchaseRequestLineId = PurchaseRequestLineId,
            ProductId = ProductId,
            ProductUnitId = ProductUnitId,
            Quantity = Quantity,
            UnitPrice = UnitPrice,
            UnitCost = UnitCost,
            LineDiscountAmount = LineDiscountAmount,
            FreeQuantity = FreeQuantity,
            ExpiryDate = ExpiryDate
        };

        public event PropertyChangedEventHandler? PropertyChanged;
        private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
