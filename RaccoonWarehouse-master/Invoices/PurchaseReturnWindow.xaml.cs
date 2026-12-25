using RaccoonWarehouse.Application.Service.Invoices;
using RaccoonWarehouse.Application.Service.Sales;
using RaccoonWarehouse.Application.Service.Stocks;
using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Common.Loading;
using RaccoonWarehouse.Core.Common;
using RaccoonWarehouse.Core.Permissions;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.Checks.DTOs;
using RaccoonWarehouse.Domain.InvoiceLines.DTOs;
using RaccoonWarehouse.Domain.Invoices.DTOs;
using RaccoonWarehouse.Domain.Users.DTOs;
using RaccoonWarehouse.Helpers;
using RaccoonWarehouse.Helpers.Localization;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace RaccoonWarehouse.Invoices;

public partial class PurchaseReturnWindow : Window
{
    private readonly IInvoiceService _invoiceService;
    private readonly ISaleCheckoutService _checkoutService;
    private readonly IUserService _userService;
    private readonly IUserSession _userSession;
    private readonly IPermissionService _permissions;
    private readonly ILoadingService _loadingService;
    private readonly ObservableCollection<PurchaseReturnRow> _invoices = new();
    private readonly ObservableCollection<PurchaseReturnLineRow> _lines = new();
    private InvoiceWriteDto? _sourceInvoice;
    private bool _busy;
    // The return quantities window while it is open; messages are shown over it.
    private PurchaseReturnLinesWindow? _linesWindow;

    public PurchaseReturnWindow(
        IInvoiceService invoiceService,
        ISaleCheckoutService checkoutService,
        IUserService userService,
        IUserSession userSession,
        IPermissionService permissions,
        ILoadingService loadingService)
    {
        _permissions = permissions;
        _loadingService = loadingService;
        InitializeComponent();
        UiText.ApplyWindow(this);
        ApplyTexts();
        _invoiceService = invoiceService;
        _checkoutService = checkoutService;
        _userService = userService;
        _userSession = userSession;
        InvoicesGrid.ItemsSource = _invoices;
        // Typing in the supplier box filters the list by name.
        SupplierComboBoxSearch.Attach(SupplierFilterComboBox);
        Loaded += async (_, _) =>
        {
            await LoadSuppliersAsync();
            await LoadInvoicesAsync();
        };
    }

    private async void Search_Click(object sender, RoutedEventArgs e) => await LoadInvoicesAsync();

    private async void SupplierFilterComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // No selection means the user is still typing a supplier name: wait for a choice.
        if (IsLoaded && !_busy && SupplierFilterComboBox.SelectedItem != null)
            await LoadInvoicesAsync();
    }

    // Screen texts: Arabic, or English when the program runs in English.
    private void ApplyTexts()
    {
        Title = UiText.T("مرتجع مشتريات", "Purchase Return");
        HeaderTitleText.Text = UiText.T("مرتجع مشتريات", "Purchase Return");
        HeaderSubtitleText.Text = UiText.T("اختر فاتورة الشراء ثم أدخل الكميات المراد إرجاعها", "Select a purchase invoice, then enter the quantities to return");
        InvoiceNumberLabelText.Text = UiText.T("رقم الفاتورة", "Invoice number");
        SupplierLabelText.Text = UiText.T("المورد (اكتب للبحث بالاسم)", "Supplier (type to search by name)");
        ProductSearchLabelText.Text = UiText.T("المنتج أو الباركود", "Product or barcode");
        SearchButton.Content = UiText.T("بحث", "Search");
        InvoicesTitleText.Text = UiText.T("فواتير الشراء", "Purchase Invoices");
        LoadProductsButton.Content = UiText.T("تحميل أصناف الفاتورة", "Load Invoice Products");
        CloseButton.Content = UiText.T("إغلاق", "Close");

        SetHeaders(InvoicesGrid,
            UiText.T("الفاتورة", "Invoice"),
            UiText.T("التاريخ", "Date"),
            UiText.T("المورد", "Supplier"),
            UiText.T("الدفع", "Payment"),
            UiText.T("الإجمالي", "Total"),
            UiText.T("الحالة", "Status"));
    }

    internal static void SetHeaders(DataGrid grid, params string[] headers)
    {
        for (var index = 0; index < headers.Length && index < grid.Columns.Count; index++)
            grid.Columns[index].Header = headers[index];
    }

    private async void SearchTextBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;

        e.Handled = true;
        await LoadInvoicesAsync();
    }

    private async Task LoadInvoicesAsync()
    {
        if (_busy)
            return;

        try
        {
            _busy = true;
            var number = SearchTextBox.Text?.Trim();
            var productSearch = ProductSearchTextBox.Text?.Trim();
            var supplierId = SupplierFilterComboBox.SelectedItem is UserReadDto { Id: > 0 } selectedSupplier
                ? selectedSupplier.Id
                : (int?)null;
            var result = await _invoiceService.SearchPurchaseInvoicesForReturnAsync(number, supplierId, productSearch);

            if (!result.Success)
            {
                ShowError(result.Message ?? UiText.T("تعذر تحميل فواتير الشراء.", "Could not load purchase invoices."));
                return;
            }

            _invoices.Clear();
            foreach (var invoice in (result.Data ?? new List<InvoiceWriteDto>()).OrderByDescending(x => x.CreatedDate))
                _invoices.Add(new PurchaseReturnRow(invoice));
        }
        catch (Exception ex)
        {
            ShowError(UiText.T($"تعذر تحميل فواتير الشراء: {ex.Message}", $"Could not load purchase invoices: {ex.Message}"));
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task LoadSuppliersAsync()
    {
        try
        {
            var result = await _userService.GetAllAsync();
            // Id 0 is the "all suppliers" row (the convention of SupplierComboBoxSearch).
            var suppliers = (result.Data ?? new List<UserReadDto>())
                .Where(user => user.Role == UserRole.Supplier)
                .OrderBy(user => user.Name)
                .ToList();
            suppliers.Insert(0, new UserReadDto { Id = 0, Name = UiText.T("كل الموردين", "All suppliers") });

            SupplierComboBoxSearch.SetItems(SupplierFilterComboBox, suppliers);
            SupplierFilterComboBox.SelectedIndex = 0;
        }
        catch (Exception ex)
        {
            ShowError(UiText.T($"تعذر تحميل الموردين: {ex.Message}", $"Could not load suppliers: {ex.Message}"));
        }
    }

    private async void SelectInvoice_Click(object sender, RoutedEventArgs e)
    {
        if (!_busy && InvoicesGrid.SelectedItem is not PurchaseReturnRow)
        {
            ShowError(UiText.T("اختر فاتورة الشراء أولاً.", "Select a purchase invoice first."));
            return;
        }

        await OpenSelectedInvoiceAsync();
    }

    private async void InvoicesGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // Only a double click on an invoice row, not on the headers or the scroll bar.
        if (e.OriginalSource is DependencyObject source
            && ItemsControl.ContainerFromElement(InvoicesGrid, source) is DataGridRow)
            await OpenSelectedInvoiceAsync();
    }

    private async void InvoicesGrid_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || e.KeyboardDevice.Modifiers != ModifierKeys.None)
            return;

        e.Handled = true;
        if (!e.IsRepeat)
            await OpenSelectedInvoiceAsync();
    }

    // Loads the lines of the selected invoice, then opens the return quantities window over this one.
    private async Task OpenSelectedInvoiceAsync()
    {
        if (_busy || _linesWindow != null || InvoicesGrid.SelectedItem is not PurchaseReturnRow selected)
            return;

        if (!await LoadSelectedInvoiceAsync(selected.Invoice) || !IsLoaded)
            return;

        var saved = false;
        try
        {
            _linesWindow = new PurchaseReturnLinesWindow(
                GetInvoiceText(selected.Invoice),
                GetPaymentText(selected.Invoice),
                GetSupplierText(selected.Invoice),
                _lines,
                SaveReturnAsync)
            {
                Owner = this
            };
            saved = _linesWindow.ShowDialog() == true;
        }
        finally
        {
            _linesWindow = null;
            _sourceInvoice = null;
            _lines.Clear();
        }

        if (saved)
            await LoadInvoicesAsync();
    }

    private async Task<bool> LoadSelectedInvoiceAsync(InvoiceWriteDto source)
    {
        try
        {
            _busy = true;
            var previousResult = await _invoiceService.GetAllWriteDtoWithFilteringAndIncludeAsync(
                invoice => invoice.InvoiceType == InvoiceType.PurchaseReturn
                    && invoice.OriginalInvoiceId == source.InvoiceNumber,
                invoice => invoice.InvoiceLines);

            var priorLines = previousResult.Data?.SelectMany(invoice => invoice.InvoiceLines ?? Array.Empty<InvoiceLineWriteDto>())
                .Where(line => invoiceIsActiveReturn(line, previousResult.Data))
                .ToList() ?? new List<InvoiceLineWriteDto>();

            _sourceInvoice = source;
            _lines.Clear();
            foreach (var sourceLine in source.InvoiceLines ?? Array.Empty<InvoiceLineWriteDto>())
            {
                if (sourceLine.ProductId <= 0 || sourceLine.ProductUnitId <= 0 || sourceLine.Quantity <= 0)
                    continue;

                var prior = priorLines.Where(line =>
                        sourceLine.Id > 0 && line.SourcePurchaseLineId == sourceLine.Id
                        || sourceLine.Id <= 0 && line.ProductId == sourceLine.ProductId && line.ProductUnitId == sourceLine.ProductUnitId)
                    .ToList();

                var paidReturned = prior.Sum(line => Math.Abs(line.Quantity));
                var freeReturned = prior.Sum(line => line.FreeQuantity);
                _lines.Add(new PurchaseReturnLineRow(sourceLine, paidReturned, freeReturned));
            }

            return true;
        }
        catch (Exception ex)
        {
            ShowError(UiText.T($"تعذر تحميل أصناف الفاتورة: {ex.Message}", $"Could not load invoice products: {ex.Message}"));
            return false;
        }
        finally
        {
            _busy = false;
        }
    }

    private static bool invoiceIsActiveReturn(InvoiceLineWriteDto line, List<InvoiceWriteDto>? invoices)
    {
        var invoice = invoices?.FirstOrDefault(item => item.InvoiceLines?.Contains(line) == true);
        return invoice?.Status is null or InvoiceStatus.Completed or InvoiceStatus.Posted;
    }

    // Called by the return quantities window (which commits its open cell first). True when the return was saved.
    private async Task<bool> SaveReturnAsync()
    {
        if (_busy || _sourceInvoice == null)
            return false;
        if (!_permissions.Can("Purchasing.PurchaseInvoices", PermissionOperation.Create))
        {
            ShowError(UiText.T("ليس لديك صلاحية لإنشاء مرتجع مشتريات.", "You do not have permission to create a purchase return."));
            return false;
        }

        var session = _userSession.CurrentCashierSession;
        if (session == null)
        {
            ShowError(UiText.T("يجب فتح جلسة الصيدلي قبل حفظ مرتجع المشتريات.", "An open pharmacist session is required before saving the purchase return."));
            return false;
        }

        var selectedLines = _lines.Where(line => line.ReturnedPaid > 0m || line.ReturnedFree > 0m).ToList();
        if (selectedLines.Count == 0)
        {
            ShowError(UiText.T("أدخل كمية مرتجعة واحدة على الأقل.", "Enter at least one returned quantity."));
            return false;
        }

        var invalid = selectedLines.FirstOrDefault(line =>
            line.ReturnedPaid > line.RemainingPaid || line.ReturnedFree > line.RemainingFree
            || line.ReturnedPaid < 0m || line.ReturnedFree < 0m);
        if (invalid != null)
        {
            ShowError(UiText.T($"كمية الإرجاع للصنف {invalid.ProductName} تتجاوز الكمية المتبقية.", $"The returned quantity for {invalid.ProductName} exceeds the remaining quantity."));
            return false;
        }

        // A check already handed to the supplier stays as it is; the return is settled on the supplier balance.
        var paymentType = _sourceInvoice.PaymentType == PaymentType.Check
            ? PaymentType.Credit
            : _sourceInvoice.PaymentType ?? PaymentType.Cash;
        if (paymentType == PaymentType.Credit && !_sourceInvoice.SupplierId.HasValue)
        {
            ShowError(UiText.T("الفاتورة الأصلية بدون مورد، فما بينفع يُخصم المرتجع من رصيده.", "The original invoice has no supplier, so the return cannot be deducted from a supplier balance."));
            return false;
        }
        var invoice = new InvoiceWriteDto
        {
            InvoiceNumber = GenerateInvoiceNumber(),
            OriginalInvoiceId = _sourceInvoice.InvoiceNumber,
            InvoiceType = InvoiceType.PurchaseReturn,
            Status = InvoiceStatus.Completed,
            SupplierId = _sourceInvoice.SupplierId,
            PaymentType = paymentType,
            CostPriceIncludesTax = _sourceInvoice.CostPriceIncludesTax,
            CreatedDate = DateTime.Now,
            UpdatedDate = DateTime.Now,
            CasherId = session.CashierId,
            CashierSessionId = session.Id,
            IsPOS = false,
            InvoiceLines = selectedLines.Select(BuildReturnLine).ToList(),
            Payments = new List<InvoicePaymentWriteDto>(),
            Checks = new List<CheckWriteDto>()
        };

        // Hidden before any message, so the message is never covered by the indicator.
        var loadingShown = false;
        void HideLoadingIfShown()
        {
            if (!loadingShown)
                return;

            _loadingService.Hide();
            loadingShown = false;
        }

        try
        {
            _busy = true;
            _loadingService.Show();
            loadingShown = true;
            var result = await _checkoutService.CompleteAsync(new SaleCheckoutRequest
            {
                Invoice = invoice,
                Session = session,
                StockMovementsFactory = savedInvoiceId => BuildStockMovements(invoice, savedInvoiceId, session)
            });
            HideLoadingIfShown();

            if (!result.Success)
            {
                ShowError(result.Message ?? UiText.T("فشل حفظ مرتجع المشتريات.", "Could not save the purchase return."));
                return false;
            }

            MessageBox.Show(MessageOwner,
                UiText.T("تم حفظ مرتجع المشتريات وتحديث المخزون والحسابات.", "Purchase return saved; stock and accounting were updated."),
                UiText.T("نجاح", "Success"), MessageBoxButton.OK, MessageBoxImage.Information);
            _sourceInvoice = null;
            _lines.Clear();
            return true;
        }
        catch (Exception ex)
        {
            HideLoadingIfShown();
            ShowError(UiText.T($"تعذر حفظ مرتجع المشتريات: {ex.Message}", $"Could not save the purchase return: {ex.Message}"));
            return false;
        }
        finally
        {
            HideLoadingIfShown();
            _busy = false;
        }
    }

    private InvoiceLineWriteDto BuildReturnLine(PurchaseReturnLineRow row)
    {
        var source = row.Source;
        var paidRatio = source.Quantity > 0m ? row.ReturnedPaid / source.Quantity : 0m;
        return new InvoiceLineWriteDto
        {
            SourcePurchaseLineId = source.PurchaseAcquisitionCost.HasValue && source.Id > 0 ? source.Id : null,
            ProductId = source.ProductId,
            ProductName = source.ProductName,
            ProductUnitId = source.ProductUnitId,
            Quantity = -row.ReturnedPaid,
            FreeQuantity = row.ReturnedFree,
            QuantityPerUnitSnapshot = source.QuantityPerUnitSnapshot,
            BaseQuantity = -row.ReturnedPaid * (source.QuantityPerUnitSnapshot > 0m ? source.QuantityPerUnitSnapshot : 1m),
            UnitPrice = source.UnitPrice,
            UnitCost = source.UnitCost,
            PurchaseAcquisitionCost = source.PurchaseAcquisitionCost.HasValue
                ? source.PurchaseAcquisitionCost.Value * paidRatio
                : null,
            TaxExempt = source.TaxExempt,
            TaxRate = source.TaxRate,
            ExpiryDate = source.ExpiryDate,
            LineDiscountAmount = source.LineDiscountAmount * paidRatio,
            LineSubTotal = source.LineSubTotal * paidRatio,
            TaxAmount = source.TaxAmount * paidRatio,
            ProfitBeforeTax = source.ProfitBeforeTax * paidRatio,
            Profit = source.Profit * paidRatio,
            BonusRatio = source.BonusRatio,
            BonusPercentage = source.BonusPercentage,
            OriginalInvoiceId = _sourceInvoice?.InvoiceNumber
        };
    }

    private decimal EstimateReturnTotal(IEnumerable<PurchaseReturnLineRow> lines)
    {
        return Math.Round(lines.Sum(row =>
        {
            var source = row.Source;
            var gross = row.ReturnedPaid * source.UnitPrice;
            var ratio = source.Quantity > 0m ? row.ReturnedPaid / source.Quantity : 0m;
            var discount = source.LineDiscountAmount * ratio;
            var lineTotal = gross - discount;
            var divisor = _sourceInvoice?.CostPriceIncludesTax == true && !source.TaxExempt
                ? 1m + source.TaxRate / 100m
                : 1m;
            var subtotal = source.TaxExempt || divisor <= 0m ? lineTotal : Math.Round(lineTotal / divisor, 3);
            var tax = _sourceInvoice?.CostPriceIncludesTax == true ? Math.Round(lineTotal - subtotal, 3) : 0m;
            return subtotal + tax;
        }), 3);
    }

    private IEnumerable<StockMovementPostDto> BuildStockMovements(InvoiceWriteDto invoice, int invoiceId, RaccoonWarehouse.Domain.Cashiers.DTOs.CashierSessionReadDto session)
    {
        foreach (var line in invoice.InvoiceLines ?? Array.Empty<InvoiceLineWriteDto>())
        {
            var factor = line.QuantityPerUnitSnapshot > 0m ? line.QuantityPerUnitSnapshot : 1m;
            var paid = Math.Abs(line.Quantity);
            var sourceLine = line.SourcePurchaseLineId.HasValue;
            var total = paid + line.FreeQuantity;

            if (total <= 0m)
                continue;

            if (sourceLine)
            {
                yield return BuildMovement(line, invoiceId, session, -total, -total * factor, true);
                continue;
            }

            if (paid > 0m)
                yield return BuildMovement(line, invoiceId, session, -paid, -paid * factor, false);
            if (line.FreeQuantity > 0m)
                yield return BuildMovement(line, invoiceId, session, -line.FreeQuantity, -line.FreeQuantity * factor, false, free: true);
        }
    }

    private static StockMovementPostDto BuildMovement(InvoiceLineWriteDto line, int invoiceId, RaccoonWarehouse.Domain.Cashiers.DTOs.CashierSessionReadDto session, decimal quantity, decimal baseQuantity, bool sourceLine, bool free = false)
        => new()
        {
            ProductId = line.ProductId,
            ProductUnitId = line.ProductUnitId,
            SourcePurchaseLineId = sourceLine ? line.SourcePurchaseLineId : null,
            Quantity = quantity,
            QuantityPerUnitSnapshot = line.QuantityPerUnitSnapshot > 0m ? line.QuantityPerUnitSnapshot : 1m,
            BaseQuantity = baseQuantity,
            UnitPrice = free ? 0m : line.UnitPrice,
            PurchasePrice = free ? 0m : line.UnitCost,
            PurchaseAcquisitionCost = sourceLine ? line.PurchaseAcquisitionCost : null,
            ExpiryDate = line.ExpiryDate,
            TransactionType = TransactionType.Return,
            InvoiceId = invoiceId,
            CasherId = session.CashierId,
            CashierSessionId = session.Id,
            TransactionDate = DateTime.Now,
            Notes = $"Purchase return #{invoiceId}"
        };

    private static string GenerateInvoiceNumber() => (DateTime.Now.Ticks % 90000 + 10000).ToString();

    private static string GetInvoiceText(InvoiceWriteDto source)
        => UiText.T($"الفاتورة: {source.InvoiceNumber}", $"Invoice: {source.InvoiceNumber}");

    private static string GetPaymentText(InvoiceWriteDto source)
        => source.PaymentType == PaymentType.Check
            ? UiText.T("الدفع: شيك ← المرتجع يُخصم من رصيد المورد", "Payment: check → the return is deducted from the supplier balance")
            : UiText.T($"الدفع: {GetPaymentName(source.PaymentType)}", $"Payment: {GetPaymentName(source.PaymentType)}");

    private static string GetSupplierText(InvoiceWriteDto source)
        => UiText.T($"المورد رقم: {source.SupplierId?.ToString() ?? "غير محدد"}", $"Supplier ID: {source.SupplierId?.ToString() ?? "Not specified"}");

    private static string GetPaymentName(PaymentType? paymentType) => paymentType switch
    {
        PaymentType.Cash => UiText.T("نقدي", "Cash"),
        PaymentType.Visa => "Visa",
        PaymentType.Master => "MasterCard",
        PaymentType.Debit => UiText.T("تحويل بنكي", "Bank transfer"),
        PaymentType.Check => UiText.T("شيك", "Check"),
        PaymentType.MobilePayment => UiText.T("دفع إلكتروني", "Mobile payment"),
        PaymentType.Credit => UiText.T("رصيد المورد", "Supplier credit"),
        _ => UiText.T("غير محدد", "Not specified")
    };

    private Window MessageOwner => (Window?)_linesWindow ?? this;
    private void ShowError(string message) => MessageBox.Show(MessageOwner, message, UiText.T("خطأ", "Error"), MessageBoxButton.OK, MessageBoxImage.Warning);
    private void Close_Click(object sender, RoutedEventArgs e) { if (!_busy) Close(); }

    public sealed class PurchaseReturnRow
    {
        public InvoiceWriteDto Invoice { get; }
        public string InvoiceNumber => Invoice.InvoiceNumber;
        public DateTime CreatedDate => Invoice.CreatedDate;
        public string SupplierName => Invoice.SupplierName ?? "—";
        public string PaymentType => GetPaymentName(Invoice.PaymentType);
        public decimal TotalAmount => Invoice.TotalAmount;
        public string Status => Invoice.Status?.ToString() ?? "Finalized";
        public PurchaseReturnRow(InvoiceWriteDto invoice) => Invoice = invoice;
    }

    public sealed record SupplierFilterOption(int? Id, string Name);

    public sealed class PurchaseReturnLineRow : INotifyPropertyChanged
    {
        private decimal _returnedPaid;
        private decimal _returnedFree;
        public InvoiceLineWriteDto Source { get; }
        public string ProductName => Source.ProductName ?? $"#{Source.ProductId}";
        public decimal OriginalPaid => Source.Quantity;
        public decimal OriginalFree => Source.FreeQuantity;
        public decimal RemainingPaid { get; }
        public decimal RemainingFree { get; }
        public decimal ReturnedPaid { get => _returnedPaid; set { _returnedPaid = value; OnPropertyChanged(); } }
        public decimal ReturnedFree { get => _returnedFree; set { _returnedFree = value; OnPropertyChanged(); } }
        public DateTime? ExpiryDate => Source.ExpiryDate == default ? null : Source.ExpiryDate;

        public PurchaseReturnLineRow(InvoiceLineWriteDto source, decimal paidReturned, decimal freeReturned)
        {
            Source = source;
            RemainingPaid = Math.Max(0m, source.Quantity - paidReturned);
            RemainingFree = Math.Max(0m, source.FreeQuantity - freeReturned);
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnPropertyChanged([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
