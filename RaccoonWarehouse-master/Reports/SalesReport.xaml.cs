using RaccoonWarehouse.Application.Service.Invoices;
using RaccoonWarehouse.Application.Service.FinancialTransactions;
using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Common.Loading;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.Reports.Financial.Filters;
using RaccoonWarehouse.Domain.Reports.Financial.Dtos;
using RaccoonWarehouse.Domain.Reports.Sales.Dtos;
using RaccoonWarehouse.Domain.Users.DTOs;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Helpers;
using RaccoonWarehouse.Helpers.Pdf;
using RaccoonWarehouse.Helpers.Pdf.Reports;
using RaccoonWarehouse.Helpers.Printing;
using RaccoonWarehouse.Helpers.Reports;
using System.Globalization;
using RaccoonWarehouse.Navigation;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace RaccoonWarehouse.Reports
{
    public partial class SalesReport : Window
    {
        private readonly IInvoiceService _invoiceService;   // ✅ real invoices query
        private readonly IUserService _userService;
        private readonly ILoadingService _loadingService;
        private readonly IFinancialTransactionService _financialTransactionService;
        private readonly SourceDocumentNavigationService _sourceDocumentNavigationService;

        private List<UserReadDto> _customers = new();
        private List<UserReadDto> _cashiers = new();
        private List<UserReadDto> _suppliers = new();
        private List<SalesReportRowDto> _currentRows = new();
        private bool _purchaseReportMode;
        private bool _isFilteringSuppliers;
        private bool _isNavigatingSuppliers;
        private string _supplierSearchText = string.Empty;

        public SalesReport(
            IInvoiceService invoiceService,
            IUserService userService,
            ILoadingService loadingService,
            SourceDocumentNavigationService sourceDocumentNavigationService,
            IFinancialTransactionService financialTransactionService)
        {
            
            InitializeComponent();
            UiText.ApplyWindow(this);

            _invoiceService = invoiceService;
            _userService = userService;
            _loadingService = loadingService;
            _financialTransactionService = financialTransactionService;
            _sourceDocumentNavigationService = sourceDocumentNavigationService;

            Loaded += SalesReport_Loaded;
        }

        private void SupplierComboBox_Loaded(object sender, RoutedEventArgs e)
        {
            if (SupplierComboBox.Template.FindName("PART_EditableTextBox", SupplierComboBox) is TextBox textBox)
                textBox.TextChanged += SupplierComboBox_TextChanged;
        }

        private void SupplierComboBox_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key is not (System.Windows.Input.Key.Down or System.Windows.Input.Key.Up or System.Windows.Input.Key.Enter)
                || SupplierComboBox.Items.Count == 0)
                return;

            _isNavigatingSuppliers = true;
            try
            {
                if (e.Key == System.Windows.Input.Key.Down)
                    SupplierComboBox.SelectedIndex = Math.Min(SupplierComboBox.SelectedIndex + 1, SupplierComboBox.Items.Count - 1);
                else if (e.Key == System.Windows.Input.Key.Up)
                    SupplierComboBox.SelectedIndex = Math.Max(SupplierComboBox.SelectedIndex - 1, 0);
                else
                {
                    SupplierComboBox.IsDropDownOpen = false;
                    e.Handled = true;
                    return;
                }

                RestoreSupplierSearchText();
                e.Handled = true;
            }
            finally
            {
                _isNavigatingSuppliers = false;
            }
        }

        private void RestoreSupplierSearchText()
        {
            if (SupplierComboBox.Template.FindName("PART_EditableTextBox", SupplierComboBox) is not TextBox textBox)
                return;

            textBox.Text = _supplierSearchText;
            textBox.CaretIndex = textBox.Text.Length;
            SupplierComboBox.IsDropDownOpen = true;
        }

        private void SupplierComboBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_isFilteringSuppliers || _isNavigatingSuppliers || !SupplierComboBox.IsKeyboardFocusWithin)
                return;

            if (SupplierComboBox.Template.FindName("PART_EditableTextBox", SupplierComboBox) is not TextBox textBox)
                return;

            _supplierSearchText = textBox.Text.Trim();
            _isFilteringSuppliers = true;
            try
            {
                SupplierComboBox.SelectedValue = null;
                SupplierComboBox.ItemsSource = string.IsNullOrWhiteSpace(_supplierSearchText)
                    ? _suppliers.ToList()
                    : _suppliers.Where(user =>
                            (user.Name ?? string.Empty).Contains(_supplierSearchText, StringComparison.CurrentCultureIgnoreCase)
                            || (user.PhoneNumber ?? string.Empty).Contains(_supplierSearchText, StringComparison.CurrentCultureIgnoreCase))
                        .ToList();
                textBox.Text = _supplierSearchText;
                textBox.CaretIndex = textBox.Text.Length;
                SupplierComboBox.IsDropDownOpen = true;
            }
            finally
            {
                _isFilteringSuppliers = false;
            }
        }

        public void ConfigureAsPurchaseReport()
        {
            _purchaseReportMode = true;
            Title = UiText.T("تقرير المشتريات", "Purchase Report");
        }

        private async void SalesReportGrid_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (SalesReportGrid.SelectedItem is not SalesReportRowDto row || row.InvoiceId <= 0)
                return;

            await _sourceDocumentNavigationService.OpenSourceDocument("Invoice", row.InvoiceId);
        }

        private async void SalesReport_Loaded(object sender, RoutedEventArgs e)
        {
            string? errorMessage = null;

            try
            {
                _loadingService.Show();

                InvoiceTypeComboBox.Items.Clear();
                InvoiceTypeComboBox.Items.Add(new ComboBoxItem { Content = UiText.T("الكل", "All"), Tag = (InvoiceType?)null });
                if (_purchaseReportMode)
                {
                    InvoiceTypeComboBox.Items.Add(new ComboBoxItem { Content = UiText.T("فواتير شراء", "Purchase invoices"), Tag = (InvoiceType?)InvoiceType.Purchase });
                    InvoiceTypeComboBox.Items.Add(new ComboBoxItem { Content = UiText.T("مرتجع شراء", "Purchase returns"), Tag = (InvoiceType?)InvoiceType.PurchaseReturn });
                    CustomerFilterPanel.Visibility = Visibility.Collapsed;
                    SupplierFilterPanel.Visibility = Visibility.Visible;
                    PosFilterPanel.Visibility = Visibility.Collapsed;
                    VoucherSummaryGrid.Visibility = Visibility.Collapsed;
                    TotalDisplayedAmountCard.Visibility = Visibility.Visible;
                    SummaryCardsGrid.Columns = 7;
                    TotalCogsCard.Visibility = Visibility.Collapsed;
                    GrossProfitCard.Visibility = Visibility.Collapsed;
                    if (SalesReportGrid.Columns.Count > 9)
                    {
                        SalesReportGrid.Columns[8].Visibility = Visibility.Collapsed;
                        SalesReportGrid.Columns[9].Visibility = Visibility.Collapsed;
                    }
                    ReportHeaderText.Text = UiText.T("تقرير المشتريات", "Purchase Report");
                    TotalSalesLabel.Text = UiText.T("إجمالي الشراء", "Total purchases");
                    TotalDocumentsLabel.Text = UiText.T("عدد فواتير الشراء", "Purchase invoice count");
                    AverageInvoiceLabel.Text = UiText.T("متوسط فاتورة الشراء", "Average purchase invoice");
                    TotalReturnsLabel.Text = UiText.T("مرتجعات الشراء", "Purchase returns");
                }
                else
                {
                    InvoiceTypeComboBox.Items.Add(new ComboBoxItem { Content = UiText.T("مبيعات", "Sales"), Tag = (InvoiceType?)InvoiceType.Sale });
                    InvoiceTypeComboBox.Items.Add(new ComboBoxItem { Content = UiText.T("مرتجع", "Return"), Tag = (InvoiceType?)InvoiceType.Return });
                    InvoiceTypeComboBox.Items.Add(new ComboBoxItem { Content = UiText.T("طلبات API", "Endpoint orders"), Tag = (InvoiceType?)InvoiceType.EndpointOrder });
                }
                if (!_purchaseReportMode)
                {
                    CustomerFilterPanel.Visibility = Visibility.Visible;
                    SupplierFilterPanel.Visibility = Visibility.Collapsed;
                    PosFilterPanel.Visibility = Visibility.Visible;
                    VoucherSummaryGrid.Visibility = Visibility.Visible;
                    TotalDisplayedAmountCard.Visibility = Visibility.Collapsed;
                    SummaryCardsGrid.Columns = 9;
                    TotalDocumentsLabel.Text = UiText.T("عدد الفواتير", "Invoice count");
                    AverageInvoiceLabel.Text = UiText.T("متوسط الفاتورة", "Average invoice");
                }

                OrderSummaryCards();

                InvoiceTypeComboBox.SelectedIndex = 0;

                PosFilterComboBox.Items.Clear();
                PosFilterComboBox.Items.Add(new ComboBoxItem { Content = UiText.T("الكل", "All"), Tag = null });
                PosFilterComboBox.Items.Add(new ComboBoxItem { Content = UiText.T("فواتير POS فقط", "POS invoices only"), Tag = true });
                PosFilterComboBox.Items.Add(new ComboBoxItem { Content = UiText.T("فواتير غير POS", "Non-POS invoices"), Tag = false });
                PosFilterComboBox.SelectedIndex = 0;

                PaymentMethodComboBox.Items.Clear();
                PaymentMethodComboBox.Items.Add(new ComboBoxItem { Content = UiText.T("الكل", "All"), Tag = null });
                PaymentMethodComboBox.Items.Add(new ComboBoxItem { Content = UiText.T("نقدي", "Cash"), Tag = PaymentType.Cash });
                PaymentMethodComboBox.Items.Add(new ComboBoxItem { Content = UiText.T("آجل", "Credit"), Tag = PaymentType.Credit });
                PaymentMethodComboBox.Items.Add(new ComboBoxItem { Content = "Debit", Tag = PaymentType.Debit });
                PaymentMethodComboBox.Items.Add(new ComboBoxItem { Content = UiText.T("شيك", "Check"), Tag = PaymentType.Check });
                PaymentMethodComboBox.Items.Add(new ComboBoxItem { Content = UiText.T("موبايل", "Mobile"), Tag = PaymentType.MobilePayment });
                PaymentMethodComboBox.Items.Add(new ComboBoxItem { Content = "MasterCard", Tag = PaymentType.Master });
                PaymentMethodComboBox.Items.Add(new ComboBoxItem { Content = "Visa", Tag = PaymentType.Visa });
                PaymentMethodComboBox.SelectedIndex = 0;

                var rangeResult = await _invoiceService.GetSalesReportDateRangeAsync(_purchaseReportMode);
                if (!rangeResult.Success)
                    errorMessage = rangeResult.Message;

                FromDatePicker.SelectedDate = rangeResult.Success
                    ? rangeResult.Data.from?.Date ?? DateTime.Today
                    : DateTime.Today;
                ToDatePicker.SelectedDate = rangeResult.Success
                    ? rangeResult.Data.to?.Date ?? DateTime.Today
                    : DateTime.Today;

                var usersRes = await _userService.GetAllAsync();
                if (!usersRes.Success)
                    errorMessage ??= usersRes.Message;

                var allUsers = usersRes.Data ?? new List<UserReadDto>();
                _customers = allUsers
                    .OrderBy(x => x.Name)
                    .ToList();
                _cashiers = allUsers
                    .Where(x => x.Role == UserRole.Casher)
                    .OrderBy(x => x.Name)
                    .ToList();
                _suppliers = allUsers
                    .OrderBy(x => x.Name)
                    .ToList();

                CustomerComboBox.ItemsSource = new List<UserReadDto>
                {
                    new() { Id = 0, Name = UiText.T("الكل", "All") }
                }.Concat(_customers).ToList();
                CustomerComboBox.SelectedValue = 0;

                CashierComboBox.ItemsSource = new List<UserReadDto>
                {
                    new() { Id = 0, Name = UiText.T("الكل", "All") }
                }.Concat(_cashiers).ToList();
                CashierComboBox.SelectedValue = 0;

                SupplierComboBox.ItemsSource = new List<UserReadDto>
                {
                    new() { Id = 0, Name = UiText.T("الكل", "All") }
                }.Concat(_suppliers).ToList();
                SupplierComboBox.SelectedValue = 0;

                UiText.ApplyTranslations(this);
                ClearSummary();
            }
            catch (Exception ex)
            {
                errorMessage = $"{UiText.T("تعذر تهيئة تقرير المبيعات", "Failed to initialize the sales report")}: {ex.Message}";
            }
            finally
            {
                _loadingService.Hide();
            }

            if (!string.IsNullOrWhiteSpace(errorMessage))
            {
                MessageBox.Show(errorMessage, UiText.T("خطأ", "Error"));
                return;
            }

            await LoadReportAsync();
        }

        private async void GenerateReportBtn_Click(object sender, RoutedEventArgs e)
        {
            await LoadReportAsync();
        }

        private async System.Threading.Tasks.Task LoadReportAsync()
        {
            string? errorMessage = null;

            try
            {
                if (FromDatePicker.SelectedDate == null || ToDatePicker.SelectedDate == null)
                {
                    MessageBox.Show(UiText.T("يرجى اختيار تاريخ البداية والنهاية.", "Please choose the start and end dates."));
                    return;
                }

                _loadingService.Show();

                var from = FromDatePicker.SelectedDate.Value.Date;
                var to = ToDatePicker.SelectedDate.Value.Date.AddDays(1).AddTicks(-1); // include full day

                int? customerId = null;
                if (!_purchaseReportMode && CustomerComboBox.SelectedValue is int cid && cid != 0)
                    customerId = cid;

                int? supplierId = null;
                if (_purchaseReportMode && SupplierComboBox.SelectedValue is int sid && sid != 0)
                    supplierId = sid;

                int? cashierId = null;
                if (CashierComboBox.SelectedValue is int cashierValue && cashierValue != 0)
                    cashierId = cashierValue;

                // ✅ get selected invoice type from Tag
                InvoiceType? invoiceType = null;

                if (InvoiceTypeComboBox.SelectedItem is ComboBoxItem it)
                {
                    if (it.Tag != null)
                        invoiceType = (InvoiceType)it.Tag;
                }

                bool? isPOS = null;
                if (PosFilterComboBox.SelectedItem is ComboBoxItem posItem && posItem.Tag != null)
                    isPOS = (bool)posItem.Tag;

                PaymentType? paymentType = null;
                if (PaymentMethodComboBox.SelectedItem is ComboBoxItem paymentItem && paymentItem.Tag is PaymentType selectedPaymentType)
                    paymentType = selectedPaymentType;

                var filter = new FinancialSummaryFilterDto
                {
                    From = from,
                    To = to,
                    CustomerId = customerId,
                    SupplierId = supplierId,
                    CashierId = cashierId,
                    PaymentType = paymentType,
                    IncludeReturns = true
                };

                var res = await _invoiceService.GetSalesReportAsync(filter, invoiceType, isPOS, _purchaseReportMode);

                if (!res.Success)
                {
                    errorMessage = res.Message ?? UiText.T("فشل تحميل التقرير", "Failed to load the report.");
                }
                else
                {
                    var rows = res.Data.rows ?? new List<SalesReportRowDto>();
                    _currentRows = rows;
                    SalesReportGrid.ItemsSource = rows;
                    FillSummary(rows);

                    if (!_purchaseReportMode)
                    {
                        var voucherReport = await _financialTransactionService.GetVoucherPaymentsReceiptsAsync(new CashFlowFilterDto
                        {
                            From = from,
                            To = ToDatePicker.SelectedDate.Value.Date,
                            IncludeVoided = false
                        });
                        FillVoucherSummary(voucherReport.summary);
                    }
                }
            }
            catch (Exception ex)
            {
                errorMessage = $"{UiText.T("تعذر تحميل تقرير المبيعات", "Failed to load the sales report")}: {ex.Message}";
            }
            finally
            {
                _loadingService.Hide();
            }

            if (!string.IsNullOrWhiteSpace(errorMessage))
            {
                MessageBox.Show(errorMessage, UiText.T("خطأ", "Error"));
            }
        }

        private void OrderSummaryCards()
        {
            var discountCard = (UIElement)((FrameworkElement)TotalDiscountText.Parent!).Parent!;
            var returnsCard = (UIElement)((FrameworkElement)TotalReturnsText.Parent!).Parent!;

            var orderedCards = new UIElement[]
            {
                TotalSalesCard,
                TotalDocumentsCard,
                GrossProfitCard,
                TotalCogsCard,
                TotalTaxCard,
                discountCard,
                returnsCard,
                AverageInvoiceCard,
                TotalDisplayedAmountCard
            };

            foreach (var card in orderedCards)
                SummaryCardsGrid.Children.Remove(card);

            foreach (var card in orderedCards)
                SummaryCardsGrid.Children.Add(card);
        }

        private void FillSummary(List<SalesReportRowDto> data)
        {
            if (_purchaseReportMode)
            {
                var purchases = data.Where(x => string.Equals(x.InvoiceType, InvoiceType.Purchase.ToString(), StringComparison.OrdinalIgnoreCase)).ToList();
                var purchaseReturns = data.Where(x => string.Equals(x.InvoiceType, InvoiceType.PurchaseReturn.ToString(), StringComparison.OrdinalIgnoreCase)).ToList();
                var totalPurchases = purchases.Sum(x => Math.Abs(x.Total));
                var totalPurchaseReturns = purchaseReturns.Sum(x => Math.Abs(x.Total));
                var totalPurchaseTax = purchases.Sum(x => Math.Abs(x.TotalTax));
                var totalPurchaseDiscount = purchases.Sum(x => Math.Abs(x.Discount));
                var netPurchaseAmount = totalPurchases - totalPurchaseReturns;

                TotalSalesText.Text = totalPurchases.ToString("N2");
                TotalDocumentsText.Text = purchases.Count.ToString("N0");
                AverageInvoiceText.Text = (purchases.Count == 0 ? 0m : totalPurchases / purchases.Count).ToString("N2");
                TotalReturnsText.Text = totalPurchaseReturns.ToString("N2");
                TotalTaxText.Text = totalPurchaseTax.ToString("N2");
                TotalDiscountText.Text = totalPurchaseDiscount.ToString("N2");
                TotalDisplayedAmountText.Text = netPurchaseAmount.ToString("N2");
                TotalCogsText.Text = "0";
                GrossProfitText.Text = "0";

                decimal PurchasePaymentTotal(PaymentType paymentType) => data
                    .Sum(x => x.PaymentAmounts.TryGetValue(paymentType, out var amount)
                        ? (string.Equals(x.InvoiceType, InvoiceType.PurchaseReturn.ToString(), StringComparison.OrdinalIgnoreCase)
                            ? -Math.Abs(amount)
                            : Math.Abs(amount))
                        : 0m);

                CashTotalText.Text = PurchasePaymentTotal(PaymentType.Cash).ToString("N2");
                VisaTotalText.Text = PurchasePaymentTotal(PaymentType.Visa).ToString("N2");
                MasterTotalText.Text = PurchasePaymentTotal(PaymentType.Master).ToString("N2");
                DebitTotalText.Text = PurchasePaymentTotal(PaymentType.Debit).ToString("N2");
                CheckTotalText.Text = PurchasePaymentTotal(PaymentType.Check).ToString("N2");
                MobileTotalText.Text = PurchasePaymentTotal(PaymentType.MobilePayment).ToString("N2");
                CreditTotalText.Text = PurchasePaymentTotal(PaymentType.Credit).ToString("N2");
                return;
            }

            bool IsReturn(SalesReportRowDto x)
            {
                var t = x.InvoiceType ?? "";
                return t.Contains("Return", StringComparison.OrdinalIgnoreCase)
                       || t.Contains("مرت", StringComparison.OrdinalIgnoreCase);
            }

            bool IsCountedSale(SalesReportRowDto x)
            {
                if (string.Equals(x.InvoiceType, InvoiceType.Sale.ToString(), StringComparison.OrdinalIgnoreCase))
                    return true;

                return string.Equals(x.InvoiceType, InvoiceType.EndpointOrder.ToString(), StringComparison.OrdinalIgnoreCase) &&
                       (string.Equals(x.Status, InvoiceStatus.Completed.ToString(), StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(x.Status, InvoiceStatus.Posted.ToString(), StringComparison.OrdinalIgnoreCase));
            }

            var countedSales = data.Where(IsCountedSale).ToList();
            decimal totalSales = countedSales.Sum(x => x.Total);
            decimal totalReturns = data.Where(IsReturn).Sum(x => x.ReturnAmount);
            decimal totalTax = countedSales.Sum(x => x.TotalTax);
            decimal totalDiscount = countedSales.Sum(x => x.Discount);
            decimal totalCogs = countedSales.Sum(x => x.Cogs);

            decimal netSales = (totalSales - totalReturns) - totalDiscount;
            decimal grossProfit = netSales - totalCogs;

            decimal PaymentTotal(PaymentType paymentType) => data
                .Sum(x => x.PaymentAmounts.TryGetValue(paymentType, out var amount) ? amount : 0m);

            CashTotalText.Text = PaymentTotal(PaymentType.Cash).ToString("N2");
            VisaTotalText.Text = PaymentTotal(PaymentType.Visa).ToString("N2");
            MasterTotalText.Text = PaymentTotal(PaymentType.Master).ToString("N2");
            DebitTotalText.Text = PaymentTotal(PaymentType.Debit).ToString("N2");
            CheckTotalText.Text = PaymentTotal(PaymentType.Check).ToString("N2");
            MobileTotalText.Text = PaymentTotal(PaymentType.MobilePayment).ToString("N2");
            CreditTotalText.Text = PaymentTotal(PaymentType.Credit).ToString("N2");

            TotalSalesText.Text = totalSales.ToString("N2");
            TotalDocumentsText.Text = countedSales.Count.ToString("N0");
            AverageInvoiceText.Text = (countedSales.Count == 0 ? 0m : totalSales / countedSales.Count).ToString("N2");
            TotalReturnsText.Text = totalReturns.ToString("N2");
            TotalTaxText.Text = totalTax.ToString("N2");
            TotalDiscountText.Text = totalDiscount.ToString("N2");
            TotalCogsText.Text = totalCogs.ToString("N2");
            GrossProfitText.Text = grossProfit.ToString("N2");
        }

        private void ClearSummary()
        {
            TotalSalesText.Text = "0";
            TotalDocumentsText.Text = "0";
            AverageInvoiceText.Text = "0.00";
            TotalReturnsText.Text = "0";
            TotalDisplayedAmountText.Text = "0";
            TotalTaxText.Text = "0";
            TotalDiscountText.Text = "0";
            TotalCogsText.Text = "0";
            GrossProfitText.Text = "0";
            CashTotalText.Text = "0";
            VisaTotalText.Text = "0";
            MasterTotalText.Text = "0";
            DebitTotalText.Text = "0";
            CheckTotalText.Text = "0";
            MobileTotalText.Text = "0";
            CreditTotalText.Text = "0";
            VoucherReceiptsText.Text = "0";
            VoucherPaymentsText.Text = "0";
            VoucherNetText.Text = "0";
        }

        private void FillVoucherSummary(CashFlowSummaryDto summary)
        {
            VoucherReceiptsText.Text = summary.TotalIn.ToString("N2");
            VoucherPaymentsText.Text = summary.TotalOut.ToString("N2");
            VoucherNetText.Text = summary.Net.ToString("N2");
        }

        private void BackBtn_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void ExportPdfBtn_Click(object sender, RoutedEventArgs e) => ShowPreview(PreviewAction.Pdf);

        private void PrintBtn_Click(object sender, RoutedEventArgs e) => ShowPreview(PreviewAction.Print);

        // Sales / purchase report in the shared preview: print, PDF, Excel, columns and totals check.
        private void ShowPreview(PreviewAction action)
        {
            if (_currentRows.Count == 0)
            {
                MessageBox.Show(UiText.T("اعرض التقرير أولاً قبل التصدير أو الطباعة.", "Generate the report before exporting or printing."));
                return;
            }
            AccountingReportExporter.Show(action, BuildReport, this);
        }

        private static string? ComboText(ComboBox combo)
            => combo.SelectedItem is ComboBoxItem item ? item.Content?.ToString() : combo.Text;

        private ReportData BuildReport()
        {
            var inv = CultureInfo.InvariantCulture;
            var report = new ReportData
            {
                Title = _purchaseReportMode ? UiText.T("تقرير المشتريات", "Purchase Report") : UiText.T("تقرير المبيعات", "Sales Report"),
                FileName = _purchaseReportMode ? "PurchaseReport" : "SalesReport"
            }
            .AddInfo(UiText.T("من تاريخ", "From"), FromDatePicker.SelectedDate?.ToString("dd/MM/yyyy", inv))
            .AddInfo(UiText.T("إلى تاريخ", "To"), ToDatePicker.SelectedDate?.ToString("dd/MM/yyyy", inv));
            if (_purchaseReportMode)
                report.AddInfo(UiText.T("المورد", "Supplier"), ComboText(SupplierComboBox));
            else
                report.AddInfo(UiText.T("الزبون", "Customer"), ComboText(CustomerComboBox));
            report.AddInfo(UiText.T("الصيدلي", "Pharmacist"), ComboText(CashierComboBox))
                  .AddInfo(UiText.T("نوع الفاتورة", "Invoice type"), ComboText(InvoiceTypeComboBox));
            if (PosFilterPanel.Visibility == Visibility.Visible)
                report.AddInfo(UiText.T("مصدر الفاتورة", "Invoice source"), ComboText(PosFilterComboBox));
            report.AddInfo(UiText.T("طريقة الدفع", "Payment method"), ComboText(PaymentMethodComboBox));

            report.AddSection(AccountingReportExporter.FromDataGrid(SalesReportGrid));

            // Summary as shown on screen: visible cards only (cost/profit stay hidden when hidden), payments, vouchers.
            var summary = new List<(string Item, string Value)>();
            foreach (var card in SummaryCardsGrid.Children.OfType<Border>().Where(x => x.Visibility == Visibility.Visible))
                if (card.Child is StackPanel panel && panel.Children.Count >= 2
                    && panel.Children[0] is TextBlock label && panel.Children[1] is TextBlock value)
                    summary.Add((label.Text, value.Text));
            summary.Add((UiText.T("النقدي", "Cash"), CashTotalText.Text));
            summary.Add(("Visa", VisaTotalText.Text));
            summary.Add(("MasterCard", MasterTotalText.Text));
            summary.Add(("Debit", DebitTotalText.Text));
            summary.Add(("Check", CheckTotalText.Text));
            summary.Add(("Mobile", MobileTotalText.Text));
            summary.Add((UiText.T("آجل", "Credit"), CreditTotalText.Text));
            if (VoucherSummaryGrid.Visibility == Visibility.Visible)
            {
                summary.Add((UiText.T("سندات القبض", "Receipt vouchers"), VoucherReceiptsText.Text));
                summary.Add((UiText.T("سندات الصرف", "Payment vouchers"), VoucherPaymentsText.Text));
                summary.Add((UiText.T("صافي السندات", "Voucher net"), VoucherNetText.Text));
            }
            return report.AddSection(ReportSection.Create(
                new[] { UiText.T("البند", "Item"), UiText.T("القيمة", "Value") },
                summary.Where(x => !string.IsNullOrWhiteSpace(x.Value)),
                x => new object?[] { x.Item, x.Value },
                UiText.T("الملخص", "Summary")));
        }
    }
}
