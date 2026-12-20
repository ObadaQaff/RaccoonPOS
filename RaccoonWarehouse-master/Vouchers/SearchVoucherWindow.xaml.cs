using RaccoonWarehouse.Application.Service.Vouchers;
using RaccoonWarehouse.Common.Loading;
using RaccoonWarehouse.Domain.Accounting.Enums;
using RaccoonWarehouse.Domain.Checks.DTOs;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.Users.DTOs;
using RaccoonWarehouse.Domain.Vouchers.DTOs;
using RaccoonWarehouse.Helpers;
using RaccoonWarehouse.Helpers.Localization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace RaccoonWarehouse.Vouchers
{
    public partial class SearchVoucherWindow : Window
    {
        private const int MaxResults = 200;

        private readonly IVoucherService _voucherService;
        private readonly List<UserReadDto> _allUsers;
        private readonly Dictionary<int, string> _userNames;
        private readonly ILoadingService _loadingService;
        private bool _isBusy;

        public VoucherReadDto? Result { get; private set; }
        public List<CheckReadDto> Checks { get; set; }
        public UserReadDto? Customer { get; set; }
        private readonly bool _isSale = false;

        public SearchVoucherWindow(IVoucherService voucherService, IEnumerable<UserReadDto> users, bool Sale)
        {

            InitializeComponent();
            _voucherService = voucherService;
            _allUsers = users?.GroupBy(x => x.Id).Select(x => x.First()).ToList() ?? new();
            _userNames = _allUsers
                .Where(x => !string.IsNullOrWhiteSpace(x.Name))
                .ToDictionary(x => x.Id, x => x.Name);
            _isSale = Sale;
            _loadingService = new LoadingService();

            Title = _isSale ? "بحث عن سند قبض" : "بحث عن سند دفع";
            HeaderTitleText.Text = _isSale ? "بحث عن سند قبض" : "بحث عن سند دفع";

            SupplierComboBoxSearch.Attach(CustomerTxt);
            SupplierComboBoxSearch.SetItems(CustomerTxt, _allUsers);

            UiText.ApplyWindow(this);

            Loaded += async (_, _) =>
            {
                DocNumberTxt.Focus();
                await SearchVouchersAsync();
            };
        }

        private void CustomerTxt_Loaded(object sender, RoutedEventArgs e)
        {
            CustomerTxt.DisplayMemberPath = "Name";
            CustomerTxt.SelectedValuePath = "Id";
        }

        private async void SearchBtn_Click(object sender, RoutedEventArgs e)
        {
            await SearchVouchersAsync();
        }

        private async void ClearFiltersBtn_Click(object sender, RoutedEventArgs e)
        {
            DocNumberTxt.Clear();
            CustomerTxt.SelectedItem = null;
            CustomerTxt.Text = string.Empty;
            DateFrom.SelectedDate = null;
            DateTo.SelectedDate = null;
            PaymentTypeCombo.SelectedIndex = 0;
            await SearchVouchersAsync();
            DocNumberTxt.Focus();
        }

        private async Task SearchVouchersAsync()
        {
            if (_isBusy)
                return;

            DateTime? from = DateFrom.SelectedDate?.Date;
            DateTime? to = DateTo.SelectedDate?.Date;
            if (from.HasValue && to.HasValue && from > to)
            {
                MessageBox.Show(
                    UiText.T("تاريخ البداية يجب أن يكون قبل تاريخ النهاية.", "The start date must be before the end date."),
                    UiText.T("تنبيه", "Notice"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            // Include the whole selected "to" day (DatePicker gives midnight).
            DateTime? toInclusive = to?.AddDays(1).AddTicks(-1);

            _isBusy = true;
            _loadingService.Show();
            try
            {
                var results = await _voucherService.SearchVouchersAsync(
                    voucherNumber: DocNumberTxt.Text?.Trim(),
                    customerName: CustomerTxt.Text?.Trim(),
                    dateFrom: from,
                    dateTo: toInclusive,
                    paymentType: GetSelectedPaymentType(),
                    type: _isSale ? VoucherType.Receipt : VoucherType.Payment,
                    maxResults: MaxResults);

                var rows = results.Select(v => new VoucherSearchRow(v, ResolveAccountName(v))).ToList();
                ResultsGrid.ItemsSource = rows;
                if (rows.Count > 0)
                    ResultsGrid.SelectedIndex = 0;

                ResultsStatusText.Text = rows.Count == 0
                    ? UiText.T("لا توجد سندات مطابقة. جرّب تغيير الفلاتر.", "No matching documents were found. Try changing the filters.")
                    : rows.Count >= MaxResults
                        ? string.Format(UiText.T("يتم عرض آخر {0} سند. استخدم الفلاتر لتضييق البحث.", "Showing the latest {0} documents. Use the filters to narrow the search."), rows.Count)
                        : string.Format(UiText.T("تم العثور على {0} سند. اختر سنداً للمتابعة.", "{0} document(s) found. Select one to continue."), rows.Count);
                UiText.ApplyTranslations(ResultsGrid);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"{UiText.T("حدث خطأ أثناء البحث عن السند", "An error occurred while searching for the voucher")}:\n{ex.Message}", UiText.T("خطأ", "Error"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                _loadingService.Hide();
                _isBusy = false;
            }
        }

        private PaymentType? GetSelectedPaymentType()
        {
            if (PaymentTypeCombo.SelectedItem is not ComboBoxItem item)
                return null;

            return Enum.TryParse<PaymentType>(item.Tag?.ToString(), out var paymentType)
                ? paymentType
                : null;
        }

        private string ResolveAccountName(VoucherReadDto voucher)
        {
            if (voucher.CustomerId is int customerId && _userNames.TryGetValue(customerId, out var customerName))
                return customerName;
            if (voucher.SupplierId is int supplierId && _userNames.TryGetValue(supplierId, out var supplierName))
                return supplierName;
            return string.Empty;
        }

        private static string GetPaymentTypeName(PaymentType paymentType) => paymentType switch
        {
            PaymentType.Cash => UiText.T("نقدي", "Cash"),
            PaymentType.Credit => UiText.T("آجل", "Credit"),
            PaymentType.Debit => UiText.T("شبكة", "Debit"),
            PaymentType.Check => UiText.T("شيك", "Check"),
            PaymentType.MobilePayment => UiText.T("دفع إلكتروني", "Mobile payment"),
            PaymentType.Master => UiText.T("ماستر", "Master"),
            PaymentType.Visa => UiText.T("فيزا", "Visa"),
            PaymentType.InsuranceReceivable => UiText.T("ذمم تأمين", "Insurance receivable"),
            _ => paymentType.ToString()
        };

        private static string GetPostingStatusName(AccountingPostingStatus status) => status switch
        {
            AccountingPostingStatus.Posted => UiText.T("مرحّل", "Posted"),
            AccountingPostingStatus.Pending => UiText.T("قيد الترحيل", "Pending"),
            AccountingPostingStatus.Reversed => UiText.T("معكوس", "Reversed"),
            _ => UiText.T("غير مرحّل", "Not posted")
        };

        private async void SearchVoucherWindow_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter)
                return;

            if (CustomerTxt.IsDropDownOpen || PaymentTypeCombo.IsDropDownOpen)
                return;

            e.Handled = true;
            if (ResultsGrid.IsKeyboardFocusWithin)
                await SelectVoucherAsync();
            else
                await SearchVouchersAsync();
        }

        private async void ResultsGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            await SelectVoucherAsync();
        }

        private async void SelectBtn_Click(object sender, RoutedEventArgs e)
        {
            await SelectVoucherAsync();
        }

        private async Task SelectVoucherAsync()
        {
            if (_isBusy)
                return;

            Result = (ResultsGrid.SelectedItem as VoucherSearchRow)?.Voucher;
            if (Result == null)
            {
                MessageBox.Show(
                    UiText.T("يرجى اختيار سند.", "Please select a voucher."),
                    UiText.T("تنبيه", "Notice"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            _isBusy = true;
            _loadingService.Show();
            try
            {
                await Task.Yield();
            }
            finally
            {
                _loadingService.Hide();
                _isBusy = false;
            }

            DialogResult = true;
            Close();
        }

        public sealed class VoucherSearchRow
        {
            public VoucherSearchRow(VoucherReadDto voucher, string accountName)
            {
                Voucher = voucher;
                AccountName = accountName;
                PaymentTypeName = GetPaymentTypeName(voucher.PaymentType);
                PostingStatusName = GetPostingStatusName(voucher.PostingStatus);
            }

            public VoucherReadDto Voucher { get; }
            public string Number => string.IsNullOrWhiteSpace(Voucher.VoucherNumber) ? Voucher.Id.ToString() : Voucher.VoucherNumber!;
            public DateTime CreatedDate => Voucher.CreatedDate;
            public string AccountName { get; }
            public string PaymentTypeName { get; }
            public decimal Amount => Voucher.Amount;
            public string? ReferenceNumber => Voucher.ReferenceNumber;
            public string PostingStatusName { get; }
            public string? Notes => Voucher.Notes;
            public int ChecksCount => Voucher.Checks?.Count ?? 0;
        }
    }
}
