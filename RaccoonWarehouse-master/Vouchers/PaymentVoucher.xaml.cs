using RaccoonWarehouse.Application.Service.FinancialTransactions;
using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Application.Service.Warehouses;
using RaccoonWarehouse.Application.Service.Vouchers;
using RaccoonWarehouse.Navigation;
using RaccoonWarehouse.Common.Loading;
using IPermissionService = RaccoonWarehouse.Core.Permissions.IPermissionService;
using RaccoonWarehouse.Core.Common;
using RaccoonWarehouse.Domain.Cashiers.DTOs;
using RaccoonWarehouse.Domain.Checks.DTOs;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.FinancialTransactions.DTOs;
using RaccoonWarehouse.Domain.Users.DTOs;
using RaccoonWarehouse.Domain.Vouchers.DTOs;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using RaccoonWarehouse.Helpers.Localization;

namespace RaccoonWarehouse.Vouchers
{
    /// <summary>
    /// Interaction logic for PaymentVoucher.xaml
    /// </summary>
    public partial class PaymentVoucher : Window
    {

        private List<CheckWriteDto> _checks = new();
        private readonly IVoucherService _voucherService;
        private readonly IUserService _userService;
        private int? _currentVoucherId = null;
        private List<CheckReadDto> _originalChecks = new();
        private readonly IFinancialTransactionService _financialService;
        private readonly IUserSession _userSession;
        private readonly ILoadingService _loadingService;
        private readonly IWarehouseService _warehouseService;
        private readonly IPermissionService _permissions;
        private int? _initialSupplierId;
        private decimal? _maximumSupplierPaymentAmount;
        private bool _supplierPaymentMode;
        private List<UserReadDto> _allAccountUsers = new();
        private bool _isFilteringAccountUsers;
        private bool _isNavigatingAccountChoices;

        public PaymentVoucher(
            IVoucherService voucherService,
            IUserService userService,
            IFinancialTransactionService financialService,
            IUserSession userSession,
            IWarehouseService warehouseService,
            ILoadingService loadingService,
            IPermissionService permissions)
        {
            _permissions = permissions;
            _voucherService = voucherService;
            _userService = userService;
            _financialService = financialService;
            _userSession = userSession;
            _warehouseService = warehouseService;
            _loadingService = loadingService;


            InitializeComponent();
            ApplyVoucherPermissions();
            AccountComboBox.Loaded += AccountComboBox_Loaded;
            AccountComboBox.PreviewKeyDown += AccountComboBox_PreviewKeyDown;
            AccountComboBox.PreviewTextInput += AccountComboBox_PreviewTextInput;
            AccountComboBox.KeyUp += AccountComboBox_KeyUp;
            UiText.ApplyWindow(this);
            ReasonCombo.ItemsSource = FinancialReasonCatalog.Payments;
            ReasonCombo.SelectedIndex = FinancialReasonCatalog.Payments.Count - 1;
            Loaded += async (s, e) => await CreateVoucher_Loaded();
            ReceiptNumber.Text = GenerateDocumentNumber();
        }

        public void InitializeSupplierPayment(int supplierId, decimal outstandingBalance)
        {
            if (supplierId <= 0)
                throw new ArgumentOutOfRangeException(nameof(supplierId));
            if (outstandingBalance <= 0)
                throw new ArgumentOutOfRangeException(nameof(outstandingBalance));

            _supplierPaymentMode = true;
            _initialSupplierId = supplierId;
            _maximumSupplierPaymentAmount = outstandingBalance;
            Amount.Text = outstandingBalance.ToString("0.000");
            ReceiptDescription.Text = UiText.T("سداد ذمم مورد", "Supplier credit payment");
            Title = UiText.T("دفع مستحقات مورد", "Pay Supplier Balance");
            ReasonCombo.SelectedItem = FinancialReasonCatalog.Payments.First(x => x.Code == FinancialReasonCode.SupplierDebtPayment);

            var creditItem = PaymentTypeCombo.Items.OfType<ComboBoxItem>()
                .FirstOrDefault(item => string.Equals(item.Tag?.ToString(), ((int)PaymentType.Credit).ToString(), StringComparison.Ordinal));
            if (creditItem != null)
                PaymentTypeCombo.Items.Remove(creditItem);
            PaymentTypeCombo.SelectedIndex = 0;
        }
        private string GenerateDocumentNumber()
        {
            return (DateTime.Now.Ticks % 90000 + 10000).ToString();
        }

        private async Task CreateVoucher_Loaded()
        {
            try
            {
                _loadingService.Show();
                ReceiptDate.SelectedDate = DateTime.Now;
                var users = await _userService.GetAllAsync();
                _allAccountUsers = users.Data?.ToList() ?? new List<UserReadDto>();
                AccountComboBox.ItemsSource = _allAccountUsers.ToList();
                AccountComboBox.DisplayMemberPath = "Name";
                AccountComboBox.SelectedValuePath = "Id";
                if (_initialSupplierId.HasValue)
                {
                    AccountComboBox.SelectedValue = _initialSupplierId.Value;
                    AccountComboBox.IsEnabled = false;
                }

                var warehouses = await _warehouseService.GetAllAsync();
                WarehouseComboBox.ItemsSource = warehouses.Data;
                WarehouseComboBox.DisplayMemberPath = "Name";
                WarehouseComboBox.SelectedValuePath = "Id";
                RaccoonWarehouse.Helpers.WarehousePicker.Apply(WarehouseComboBox);
                UiText.ApplyTranslations(this);
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    Amount.Focus();
                    Amount.SelectAll();
                }), System.Windows.Threading.DispatcherPriority.Input);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"{UiText.T("حدث خطأ أثناء تحميل البيانات", "An error occurred while loading data")}:\n{ex.Message}", UiText.T("خطأ", "Error"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                _loadingService.Hide();
            }

        }
        private bool TryGetActiveCashierSession(out CashierSessionReadDto? session)
        {
            session = _userSession.CurrentCashierSession;
            return session != null;
        }
        private async void SaveReceiptBtn_Click(object sender, RoutedEventArgs e)
        {
            if (!EnsureCanSaveVoucher()) return;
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
                if (!decimal.TryParse(Amount.Text, out decimal amount) || amount <= 0)
                {
                    MessageBox.Show(UiText.T("يرجى إدخال مبلغ صالح.", "Please enter a valid amount."), UiText.T("تحذير", "Warning"), MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                if (PaymentTypeCombo.SelectedItem is not ComboBoxItem paymentItem || paymentItem.Tag == null)
                {
                    MessageBox.Show(UiText.T("يرجى اختيار طريقة الدفع.", "Please choose a payment method."), UiText.T("تنبيه", "Notice"));
                    return;
                }

                if (MessageBox.Show(
                        UiText.T("هل تريد حفظ سند الدفع؟", "Do you want to save the payment voucher?"),
                        UiText.T("تأكيد الحفظ", "Confirm save"),
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Question) != MessageBoxResult.Yes)
                    return;

                TryGetActiveCashierSession(out var session);
                _loadingService.Show();
                loadingShown = true;

                var paymentType = (PaymentType)int.Parse(paymentItem.Tag.ToString());
                var selectedReason = ReasonCombo.SelectedItem as FinancialReasonOption;
                if (selectedReason?.RequiresSupplier == true && AccountComboBox.SelectedValue == null)
                {
                    HideLoadingIfShown();
                    MessageBox.Show(UiText.T("يرجى اختيار المورد لسداد ذمته.", "Select the supplier whose debt is being paid."), UiText.T("تنبيه", "Notice"));
                    return;
                }

                if (_supplierPaymentMode && paymentType == PaymentType.Credit)
                {
                    HideLoadingIfShown();
                    MessageBox.Show(UiText.T("لا يمكن استخدام طريقة الذمم لسداد رصيد المورد.", "Credit cannot be used to settle a supplier balance."), UiText.T("تنبيه", "Notice"));
                    return;
                }

                if (_supplierPaymentMode && _maximumSupplierPaymentAmount.HasValue && amount > _maximumSupplierPaymentAmount.Value)
                {
                    HideLoadingIfShown();
                    MessageBox.Show(
                        string.Format(UiText.T("لا يمكن أن يتجاوز مبلغ الدفع الرصيد المستحق ({0:N3}).", "The payment cannot exceed the outstanding balance ({0:N3})."), _maximumSupplierPaymentAmount.Value),
                        UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                if (_supplierPaymentMode && AccountComboBox.SelectedValue == null)
                {
                    HideLoadingIfShown();
                    MessageBox.Show(UiText.T("يرجى اختيار المورد.", "Please select a supplier."), UiText.T("تنبيه", "Notice"));
                    return;
                }

                // Commit DataGrid edits
                ChecksGrid.CommitEdit(DataGridEditingUnit.Cell, true);
                ChecksGrid.CommitEdit(DataGridEditingUnit.Row, true);

                _checks = ChecksGrid.Items.OfType<CheckWriteDto>().ToList();

                bool isUpdate = _currentVoucherId != null;

                var dto = new VoucherWriteDto
                {
                    VoucherNumber = ReceiptNumber.Text,
                    VoucherType = VoucherType.Payment,
                    Amount = amount,
                    CasherId = session?.CashierId,
                    CashierSessionId = session?.Id,
                    SupplierId = AccountComboBox.SelectedValue != null ? (int)AccountComboBox.SelectedValue : null,
                    WarehouseId = WarehouseComboBox.SelectedValue != null ? (int)WarehouseComboBox.SelectedValue : null,
                    Notes = ReceiptDescription.Text,
                    CreatedDate = ReceiptDate.SelectedDate ?? DateTime.Now,
                    UpdatedDate = DateTime.Now,
                    PaymentType = paymentType,
                    ReasonCode = selectedReason?.Code ?? FinancialReasonCode.DefaultPayment,
                    Checks = paymentType == PaymentType.Check ? _checks.ToList() : null
                };

                if (paymentType == PaymentType.Check && (dto.Checks == null || dto.Checks.Count == 0))
                {
                    HideLoadingIfShown();
                    MessageBox.Show(UiText.T("يرجى إضافة شيك واحد على الأقل.", "Please add at least one check."), UiText.T("تنبيه", "Notice"));
                    return;
                }

                if (paymentType == PaymentType.Check && !ValidatePaymentByCheck(dto.Amount, HideLoadingIfShown))
                {
                    HideLoadingIfShown();
                    return;
                }

                // =========================
                // 1) Save Voucher (Create / Update)
                // =========================
                Result<VoucherWriteDto> saveResult;

                if (!isUpdate)
                {
                    saveResult = await _voucherService.CreateAsync(dto);
                }
                else
                {
                    dto.Id = _currentVoucherId!.Value;
                    saveResult = await _voucherService.UpdateAsync(dto);
                }

                if (!saveResult.Success)
                {
                    HideLoadingIfShown();
                    MessageBox.Show(saveResult.Message ?? UiText.T("فشل حفظ السند", "Failed to save the voucher"), UiText.T("خطأ", "Error"));
                    return;
                }

                var savedVoucherId = saveResult.Data.Id;

                // =========================
                // 2) Financial Handling
                // =========================

                if (isUpdate)
                {
                    // ✅ Void old posted financial transactions for this voucher
                    var voidResult = await _financialService.VoidBySourceAsync(
                        FinancialSourceType.PaymentVoucher,
                        savedVoucherId,
                        "Voucher updated"
                    );

                    if (!voidResult.Success)
                    {
                        HideLoadingIfShown();
                        MessageBox.Show(voidResult.Message ?? UiText.T("تم تحديث السند لكن فشل إلغاء الحركة المالية السابقة", "The voucher was updated, but voiding the previous financial transaction failed."), UiText.T("تحذير", "Warning"));
                        return;
                    }
                }

                // ✅ Post new transaction (Payment = OUT)
                var postDto = new FinancialPostDto
                {
                    Direction = TransactionDirection.Out,
                    Method = MapPaymentMethod(paymentType),
                    Amount = dto.Amount,
                    TransactionDate = DateTime.Now,

                    SourceType = FinancialSourceType.PaymentVoucher,
                    SourceId = savedVoucherId,

                    CashierSessionId = session?.Id,
                    CashierId = session?.CashierId,

                    Notes = $"Payment Voucher #{dto.VoucherNumber}",
                    ReasonCode = dto.ReasonCode,
                    SupplierId = dto.SupplierId
                };

                var postResult = await _financialService.PostAsync(postDto);

                if (!postResult.Success)
                {
                    HideLoadingIfShown();
                    MessageBox.Show(postResult.Message ?? UiText.T("تم حفظ السند لكن فشل تسجيل الحركة المالية", "The voucher was saved, but posting the financial transaction failed."), UiText.T("تحذير", "Warning"));
                    return;
                }

                // =========================
                // 3) UI Success
                // =========================
                HideLoadingIfShown();
                MessageBox.Show(
                    isUpdate
                        ? UiText.T("تم تحديث السند وتسجيل الحركة المالية ✅", "The voucher was updated and the financial transaction was posted successfully.")
                        : UiText.T("تم حفظ السند وتسجيل الحركة المالية ✅", "The voucher was saved and the financial transaction was posted successfully."),
                    UiText.T("نجاح", "Success"));

                _currentVoucherId = savedVoucherId;
                PrintBtn.Visibility = Visibility.Visible;
                NewVoucherBtn.Visibility = Visibility.Visible;
                if (_supplierPaymentMode)
                {
                    try
                    {
                        SavePaymentVoucherPdf(await RaccoonWarehouse.Helpers.Pdf.VoucherPrintRuntime.LoadAsync(savedVoucherId,VoucherType.Payment));
                    }
                    catch (Exception pdfEx)
                    {
                        MessageBox.Show(
                            $"{UiText.T("تم حفظ الدفعة، ولكن تعذر تصدير ملف PDF", "The payment was saved, but the PDF could not be exported")}:\n{pdfEx.Message}",
                            UiText.T("تحذير", "Warning"), MessageBoxButton.OK, MessageBoxImage.Warning);
                    }

                    DialogResult = true;
                    Close();
                }

                NewVoucherBtn_Click(this, new RoutedEventArgs());
            }
            catch (Exception ex)
            {
                HideLoadingIfShown();
                MessageBox.Show($"{UiText.T("حدث خطأ أثناء حفظ السند", "An error occurred while saving the voucher")}:\n{ex.Message}", UiText.T("خطأ", "Error"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                HideLoadingIfShown();
            }
        }

        private void NewVoucherBtn_Click(object sender, RoutedEventArgs e)
        {
            ClearFields();

            // Hide buttons after clearing
            PrintBtn.Visibility = Visibility.Collapsed;
            NewVoucherBtn.Visibility = Visibility.Collapsed;
            ApplyVoucherPermissions();
        }

        private const string PaymentsArea = "Accounting.Payments";

        // Saving a voucher stays section-manager (Admin) only, exactly as before; the operation check
        // lets a detailed role take create or edit away. F1 goes through the same check.
        private bool CanWriteCurrentVoucher =>
            _permissions.HasPermission(PaymentsArea, PermissionLevel.Admin)
            && _permissions.Can(PaymentsArea, _currentVoucherId.HasValue ? PermissionOperation.Edit : PermissionOperation.Create);

        private void ApplyVoucherPermissions()
        {
            SaveReceiptBtn.Visibility = CanWriteCurrentVoucher ? Visibility.Visible : Visibility.Collapsed;
            if (!_permissions.Can(PaymentsArea, PermissionOperation.Print)) PrintBtn.Visibility = Visibility.Collapsed;
        }

        private bool EnsureCanSaveVoucher()
        {
            if (CanWriteCurrentVoucher) return true;
            MessageBox.Show(UiText.T("ليس لديك صلاحية لتنفيذ هذه العملية.", "You do not have permission to perform this operation."), UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        private void ClearFields()
        {
            _currentVoucherId = null;
            _originalChecks.Clear();

            // Reset voucher fields
            ReceiptNumber.Text = GenerateDocumentNumber();
            Amount.Text = string.Empty;
            AccountComboBox.SelectedIndex = -1;
            RaccoonWarehouse.Helpers.WarehousePicker.Reset(WarehouseComboBox);
            ReceiptDescription.Text = string.Empty;
            ReceiptDate.SelectedDate = DateTime.Now;
            // Reset payment method
            PaymentTypeCombo.SelectedIndex = -1;
            // Clear check input fields
            CheckNumberBox.Text = string.Empty;
            BankNameBox.Text = string.Empty;
            CheckAmountBox.Text = string.Empty;
            CheckNotesBox.Text = string.Empty;
            CheckDueDatePicker.SelectedDate = null;
            // Clear check list
            _checks.Clear();

            // Clear DataGrid
            ChecksGrid.ItemsSource = null;

            // Hide check UI
            CheckFieldsPanel.Visibility = Visibility.Collapsed;
            ChecksGrid.Visibility = Visibility.Collapsed;
            AddCheckButton.Visibility = Visibility.Collapsed;
            UiText.ApplyTranslations(this);

            Dispatcher.BeginInvoke(new Action(() =>
            {
                Amount.Focus();
                Amount.SelectAll();
            }), System.Windows.Threading.DispatcherPriority.Input);
        }


        private void BackBtn_ClickBackBtn_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void PaymentVoucher_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.F1)
                return;

            e.Handled = true;
            SaveReceiptBtn_Click(SaveReceiptBtn, new RoutedEventArgs());
        }

        private void Amount_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter)
                return;

            e.Handled = true;
            AccountComboBox.Focus();
            AccountComboBox.IsDropDownOpen = true;
        }

        private void FormField_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter)
                return;

            e.Handled = true;
            if (sender == WarehouseComboBox)
                PaymentTypeCombo.Focus();
            else if (sender == PaymentTypeCombo)
                (CheckFieldsPanel.Visibility == Visibility.Visible ? CheckNumberBox : ReceiptDescription).Focus();
        }
        private void PaymentTypeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (PaymentTypeCombo.SelectedItem is ComboBoxItem selected)
            {
                if (selected.Tag == null || !int.TryParse(selected.Tag.ToString(), out int paymentType))
                    return;

                // Show check fields only if user selected "Check = 4"
                ChecksGrid.Visibility = (paymentType == (int)PaymentType.Check)
                                              ? Visibility.Visible
                                              : Visibility.Collapsed;
                AddCheckButton.Visibility = (paymentType == (int)PaymentType.Check)
                                              ? Visibility.Visible
                                              : Visibility.Collapsed;
                CheckFieldsPanel.Visibility = (paymentType == (int)PaymentType.Check)
                                              ? Visibility.Visible
                                              : Visibility.Collapsed;
                RefreshChecksSummary();

            }
        }

        private async void AddSupplierBtn_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                int? createdSupplierId = null;
                var initialName = AccountComboBox.Text?.Trim();
                WindowManager.ShowDialog<CreateUser>(WindowSizeType.MediumRectangle, window =>
                {
                    window.InitializeForSupplierQuickCreate(initialName);
                    window.Closed += (_, __) => createdSupplierId = window.CreatedUserId;
                });

                var users = await _userService.GetAllAsync();
                _allAccountUsers = users.Data?.ToList() ?? new List<UserReadDto>();
                AccountComboBox.ItemsSource = _allAccountUsers.ToList();
                if (createdSupplierId.HasValue)
                    AccountComboBox.SelectedValue = createdSupplierId.Value;
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"{UiText.T("تعذر إضافة المورد", "Could not add the supplier")}: {ex.Message}",
                    UiText.T("خطأ", "Error"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
        private void AccountComboBox_Loaded(object sender, RoutedEventArgs e)
        {
            AccountComboBox.DisplayMemberPath = "Name";
            AccountComboBox.SelectedValuePath = "Id";
        }
        private void AccountComboBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key is not (Key.Down or Key.Up or Key.Enter))
                return;

            if (AccountComboBox.Template.FindName("PART_EditableTextBox", AccountComboBox) is not TextBox textBox)
                return;

            if (e.Key == Key.Enter)
            {
                var selected = AccountComboBox.SelectedItem as UserReadDto
                    ?? AccountComboBox.Items.OfType<UserReadDto>().FirstOrDefault();

                if (selected == null)
                {
                    AccountComboBox.IsDropDownOpen = true;
                    return;
                }

                _isNavigatingAccountChoices = true;
                try
                {
                    textBox.Text = selected.Name;
                    AccountComboBox.SelectedItem = selected;
                    AccountComboBox.SelectedValue = selected.Id;
                }
                finally { _isNavigatingAccountChoices = false; }
                textBox.CaretIndex = textBox.Text.Length;
                AccountComboBox.IsDropDownOpen = false;
                e.Handled = true;
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    AccountComboBox.IsDropDownOpen = false;
                    WarehouseComboBox.Focus();
                    Keyboard.Focus(WarehouseComboBox);
                }), System.Windows.Threading.DispatcherPriority.ContextIdle);
                return;
            }

            var typedText = textBox.Text ?? string.Empty;
            if (!AccountComboBox.IsDropDownOpen)
                AccountComboBox.IsDropDownOpen = true;

            var nextIndex = AccountComboBox.SelectedIndex;
            nextIndex = e.Key == Key.Down
                ? Math.Min(nextIndex + 1, AccountComboBox.Items.Count - 1)
                : Math.Max(nextIndex - 1, 0);

            if (AccountComboBox.Items.Count > 0)
            {
                _isNavigatingAccountChoices = true;
                try { AccountComboBox.SelectedIndex = nextIndex; }
                finally { _isNavigatingAccountChoices = false; }
                textBox.Text = typedText;
                textBox.CaretIndex = textBox.Text.Length;
            }

            e.Handled = true;
        }
        private void AccountComboBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            AccountComboBox.SelectedItem = null;
            Dispatcher.BeginInvoke(new Action(() => FilterAccountList(AccountComboBox.Text)), System.Windows.Threading.DispatcherPriority.Input);
        }

        private void AccountComboBox_KeyUp(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Back || e.Key == Key.Delete)
            {
                AccountComboBox.SelectedItem = null;
                FilterAccountList(AccountComboBox.Text);
            }
        }

        private void FilterAccountList(string text)
        {
            var filtered = _allAccountUsers
                .Where(user => !string.IsNullOrEmpty(user.Name) && user.Name.Contains(text ?? string.Empty, StringComparison.OrdinalIgnoreCase))
                .GroupBy(user => user.Id)
                .Select(group => group.First())
                .ToList();

            _isFilteringAccountUsers = true;
            try
            {
                AccountComboBox.ItemsSource = filtered;
                AccountComboBox.SelectedItem = null;
                AccountComboBox.SelectedIndex = -1;
                AccountComboBox.Text = text ?? string.Empty;
                AccountComboBox.IsDropDownOpen = filtered.Count > 0;
                if (AccountComboBox.Template.FindName("PART_EditableTextBox", AccountComboBox) is TextBox editableTextBox)
                {
                    editableTextBox.SelectionLength = 0;
                    editableTextBox.CaretIndex = editableTextBox.Text.Length;
                }
            }
            finally { _isFilteringAccountUsers = false; }
        }
        private void AccountComboBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_isFilteringAccountUsers || _isNavigatingAccountChoices)
                return;

            var textBox = e.OriginalSource as TextBox ?? Keyboard.FocusedElement as TextBox;
            if (textBox == null || !textBox.IsKeyboardFocusWithin)
                return;

            var searchText = textBox.Text ?? string.Empty;
            var filterText = searchText.Trim();
            _isFilteringAccountUsers = true;
            try
            {
                AccountComboBox.SelectedItem = null;
                AccountComboBox.SelectedValue = null;
                AccountComboBox.ItemsSource = string.IsNullOrWhiteSpace(filterText)
                    ? _allAccountUsers.ToList()
                    : _allAccountUsers.Where(user => (user.Name ?? string.Empty).Contains(filterText, StringComparison.CurrentCultureIgnoreCase)).ToList();
                AccountComboBox.SelectedIndex = -1;
                AccountComboBox.IsDropDownOpen = true;
                textBox.Text = searchText;
                textBox.SelectionLength = 0;
                textBox.CaretIndex = textBox.Text.Length;
            }
            finally
            {
                _isFilteringAccountUsers = false;
            }
        }
        #region Check Handle 
        private void AddCheck_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(CheckNumberBox.Text))
                {
                    MessageBox.Show(UiText.T("يرجى إدخال رقم الشيك.", "Please enter the check number."), UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                if (!decimal.TryParse(CheckAmountBox.Text, out var checkAmount) || checkAmount <= 0)
                {
                    MessageBox.Show(UiText.T("يرجى إدخال مبلغ شيك صالح.", "Please enter a valid check amount."), UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                if (!CheckDueDatePicker.SelectedDate.HasValue)
                {
                    MessageBox.Show(UiText.T("يرجى اختيار تاريخ استحقاق الشيك.", "Please choose the check due date."), UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                var checkNumber = CheckNumberBox.Text.Trim();
                if (_checks.Any(c => string.Equals(c.CheckNumber, checkNumber, StringComparison.OrdinalIgnoreCase)))
                {
                    MessageBox.Show(UiText.T("رقم الشيك مكرر.", "The check number is duplicated."), UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                var check = new CheckWriteDto
                {
                    CheckNumber = checkNumber,
                    BankName = string.IsNullOrWhiteSpace(BankNameBox.Text) ? "-" : BankNameBox.Text.Trim(),
                    DueDate = CheckDueDatePicker.SelectedDate ?? DateTime.Now,
                    Amount = checkAmount,
                    Status = CheckStatus.Pending,
                    Notes = string.IsNullOrWhiteSpace(CheckNotesBox.Text) ? null : CheckNotesBox.Text.Trim(),
                    CreatedDate = DateTime.Now,
                    UpdatedDate = DateTime.Now
                };

                _checks.Add(check);

                ChecksGrid.ItemsSource = null;
                ChecksGrid.ItemsSource = _checks;

                ChecksGrid.Visibility = Visibility.Visible;
                UiText.ApplyTranslations(ChecksGrid);

                // Clear input fields
                CheckNumberBox.Text = "";
                BankNameBox.Text = "";
                CheckAmountBox.Text = "";
                CheckNotesBox.Text = "";
                CheckDueDatePicker.SelectedDate = null;
                RefreshChecksSummary(prefillRemaining: true);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"{UiText.T("حدث خطأ أثناء إضافة الشيك", "An error occurred while adding the check")}:\n{ex.Message}", UiText.T("خطأ", "Error"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
        private string? _autoAmountText;

        // Shows the checks list and their total, and keeps the voucher amount in step with
        // the checks while the amount box was left empty by the user.
        private void RefreshChecksSummary(bool prefillRemaining = false)
        {
            var total = _checks.Sum(c => c.Amount);
            var amountIsAuto = string.IsNullOrWhiteSpace(Amount.Text) || Amount.Text == _autoAmountText;
            if (amountIsAuto)
            {
                Amount.Text = total > 0 ? total.ToString("0.000") : string.Empty;
                _autoAmountText = Amount.Text;
            }

            var hasVoucherAmount = decimal.TryParse(Amount.Text, out var voucherAmount) && voucherAmount > 0;
            var isCheckPayment = CheckFieldsPanel.Visibility == Visibility.Visible;

            ChecksGrid.Visibility = isCheckPayment && _checks.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            ChecksTotalText.Visibility = ChecksGrid.Visibility;
            ChecksTotalText.Text = hasVoucherAmount
                ? UiText.T($"مجموع الشيكات: {total:0.000} من {voucherAmount:0.000}", $"Checks total: {total:0.000} of {voucherAmount:0.000}")
                : UiText.T($"مجموع الشيكات: {total:0.000}", $"Checks total: {total:0.000}");

            if (prefillRemaining && hasVoucherAmount && !amountIsAuto && voucherAmount > total)
                CheckAmountBox.Text = (voucherAmount - total).ToString("0.###");
        }

        private void DeleteCheck_Click(object sender, RoutedEventArgs e)
        {
            var check = (sender as Button).DataContext as CheckWriteDto;
            if (check == null)
                return;

            _checks.Remove(check);

            ChecksGrid.ItemsSource = null;
            ChecksGrid.ItemsSource = _checks;

            RefreshChecksSummary();
        }
        #endregion
        #region Print handle 
        private void PrintVoucher(VoucherWriteDto dto)
        {
            // Create FlowDocument
            var doc = new FlowDocument
            {
                FlowDirection = FlowDirection.RightToLeft,
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 14,
                PagePadding = new Thickness(40),
                ColumnWidth = double.PositiveInfinity // single column
            };

            // ==== HEADER ====
            var header = new Paragraph
            {
                TextAlignment = TextAlignment.Center,
                FontSize = 20,
                FontWeight = FontWeights.Bold
            };
            header.Inlines.Add("The System");
            doc.Blocks.Add(header);

            var subHeader = new Paragraph
            {
                TextAlignment = TextAlignment.Center,
                FontSize = 18,
                FontWeight = FontWeights.Bold
            };
            subHeader.Inlines.Add(UiText.T("سند دفع", "Payment Voucher"));
            doc.Blocks.Add(subHeader);

            doc.Blocks.Add(new Paragraph(new Run("────────────────────────────────────────")));

            // ==== BASIC INFO TABLE ====
            var infoTable = new Table();
            infoTable.Columns.Add(new TableColumn { Width = new GridLength(150) });
            infoTable.Columns.Add(new TableColumn());

            var infoRowGroup = new TableRowGroup();
            infoTable.RowGroups.Add(infoRowGroup);

            void AddInfoRow(string label, string value)
            {
                var row = new TableRow();
                row.Cells.Add(new TableCell(new Paragraph(new Run(label)) { FontWeight = FontWeights.Bold }));
                row.Cells.Add(new TableCell(new Paragraph(new Run(value ?? ""))));
                infoRowGroup.Rows.Add(row);
            }

            AddInfoRow(UiText.T("رقم السند:", "Voucher No:"), ReceiptNumber.Text);
            AddInfoRow(UiText.T("التاريخ:", "Date:"), (dto.CreatedDate).ToString("yyyy/MM/dd"));
            AddInfoRow(UiText.T("العميل / الجهة:", "Customer / Party:"), (AccountComboBox.Text ?? ""));
            AddInfoRow(UiText.T("المبلغ:", "Amount:"), dto.Amount.ToString("N3"));
            AddInfoRow(UiText.T("طريقة الدفع:", "Payment Method:"), dto.PaymentType.ToString());

            doc.Blocks.Add(infoTable);

            doc.Blocks.Add(new Paragraph(new Run(" ")));// spacer
            doc.Blocks.Add(new Paragraph(new Run(UiText.T("تفاصيل الشيكات:", "Check Details:")))
            {
                FontWeight = FontWeights.Bold,
                FontSize = 16
            });

            // ==== CHECKS TABLE (IF ANY) ====
            if (dto.Checks != null && dto.Checks.Count > 0)
            {
                var checkTable = new Table();
                checkTable.CellSpacing = 0;
                checkTable.Columns.Add(new TableColumn { Width = new GridLength(120) }); // check number
                checkTable.Columns.Add(new TableColumn { Width = new GridLength(120) }); // bank
                checkTable.Columns.Add(new TableColumn { Width = new GridLength(80) });  // amount
                checkTable.Columns.Add(new TableColumn { Width = new GridLength(100) }); // due date
                checkTable.Columns.Add(new TableColumn());                               // notes

                var checkHeaderGroup = new TableRowGroup();
                checkTable.RowGroups.Add(checkHeaderGroup);

                // Header row
                var headerRow = new TableRow();
                string[] headers =
                {
                    UiText.T("رقم الشيك", "Check Number"),
                    UiText.T("البنك", "Bank"),
                    UiText.T("المبلغ", "Amount"),
                    UiText.T("تاريخ الاستحقاق", "Due Date"),
                    UiText.T("ملاحظات", "Notes")
                };
                foreach (var h in headers)
                {
                    var cell = new TableCell(new Paragraph(new Run(h)))
                    {
                        FontWeight = FontWeights.Bold,
                        Padding = new Thickness(3),
                        BorderBrush = Brushes.Black,
                        BorderThickness = new Thickness(0, 0, 0, 1)
                    };
                    headerRow.Cells.Add(cell);
                }
                checkHeaderGroup.Rows.Add(headerRow);

                // Data rows
                foreach (var c in dto.Checks)
                {
                    var row = new TableRow();

                    TableCell MakeCell(string text)
                    {
                        return new TableCell(new Paragraph(new Run(text ?? "")))
                        {
                            Padding = new Thickness(3),
                            BorderBrush = Brushes.LightGray,
                            BorderThickness = new Thickness(0, 0, 0, 0.5)
                        };
                    }

                    row.Cells.Add(MakeCell(c.CheckNumber));
                    row.Cells.Add(MakeCell(c.BankName));
                    row.Cells.Add(MakeCell(c.Amount.ToString("N3")));
                    row.Cells.Add(MakeCell(c.DueDate.ToString("yyyy/MM/dd")));
                    row.Cells.Add(MakeCell(c.Notes));

                    checkHeaderGroup.Rows.Add(row);
                }

                doc.Blocks.Add(checkTable);
            }
            else
            {
                doc.Blocks.Add(new Paragraph(new Run(UiText.T("لا يوجد شيكات.", "There are no checks."))));
            }

            // ==== NOTES ====
            doc.Blocks.Add(new Paragraph(new Run(" ")));// spacer
            doc.Blocks.Add(new Paragraph(new Run(UiText.T("ملاحظات:", "Notes:")))
            {
                FontWeight = FontWeights.Bold
            });
            doc.Blocks.Add(new Paragraph(new Run(dto.Notes ?? "")));

            doc.Blocks.Add(new Paragraph(new Run("────────────────────────────────────────")));
            doc.Blocks.Add(new Paragraph(new Run(UiText.T("شكراً لتعاملكم", "Thank you for your business")))
            {
                TextAlignment = TextAlignment.Center,
                FontStyle = FontStyles.Italic
            });
            UiText.ApplyDocument(doc);

            // ==== PRINT DIALOG ====
            var printDialog = new PrintDialog();
            if (printDialog.ShowDialog() == true)
            {
                IDocumentPaginatorSource dps = doc;
                printDialog.PrintDocument(dps.DocumentPaginator, UiText.T("طباعة سند دفع", "Print Payment Voucher"));
            }
        }

        private void PrintVoucherA4(VoucherWriteDto dto)
        {
            FlowDocument doc = new FlowDocument
            {
                FlowDirection = FlowDirection.RightToLeft,
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 16,
                PagePadding = new Thickness(50),
                ColumnWidth = double.PositiveInfinity
            };

            // HEADER
            Paragraph header = new Paragraph
            {
                TextAlignment = TextAlignment.Center,
                FontSize = 26,
                FontWeight = FontWeights.Bold
            };
            header.Inlines.Add("The System");
            doc.Blocks.Add(header);

            Paragraph title = new Paragraph
            {
                TextAlignment = TextAlignment.Center,
                FontSize = 24,
                FontWeight = FontWeights.Bold
            };
            title.Inlines.Add(UiText.T("سند دفع", "Payment Voucher"));
            doc.Blocks.Add(title);

            doc.Blocks.Add(new Paragraph(new Run("-----------------------------------------------------------")));

            // BASIC INFORMATION TABLE
            Table infoTable = new Table();
            infoTable.CellSpacing = 10;
            infoTable.Columns.Add(new TableColumn());
            infoTable.Columns.Add(new TableColumn());

            var group = new TableRowGroup();
            infoTable.RowGroups.Add(group);

            void AddInfo(string label, string value)
            {
                var row = new TableRow();
                row.Cells.Add(new TableCell(new Paragraph(new Run(label)) { FontWeight = FontWeights.Bold }));
                row.Cells.Add(new TableCell(new Paragraph(new Run(value))));
                group.Rows.Add(row);
            }

            AddInfo(UiText.T("رقم السند:", "Voucher No:"), dto.Id.ToString());
            AddInfo(UiText.T("التاريخ:", "Date:"), dto.CreatedDate.ToString("yyyy/MM/dd"));
            AddInfo(UiText.T("العميل:", "Customer:"), AccountComboBox.Text);
            AddInfo(UiText.T("طريقة الدفع:", "Payment Method:"), dto.PaymentType.ToString());
            AddInfo(UiText.T("المبلغ:", "Amount:"), dto.Amount.ToString("N3"));

            doc.Blocks.Add(infoTable);

            doc.Blocks.Add(new Paragraph(new Run(" ")));


            // CHECKS SECTION
            Paragraph checkTitle = new Paragraph(new Run(UiText.T("تفاصيل الشيكات", "Check Details")))
            {
                FontWeight = FontWeights.Bold,
                FontSize = 20
            };
            doc.Blocks.Add(checkTitle);

            if (dto.Checks != null && dto.Checks.Count > 0)
            {
                Table tbl = new Table();
                tbl.CellSpacing = 0;

                string[] headers =
                {
                    UiText.T("رقم الشيك", "Check Number"),
                    UiText.T("البنك", "Bank"),
                    UiText.T("المبلغ", "Amount"),
                    UiText.T("تاريخ الاستحقاق", "Due Date"),
                    UiText.T("ملاحظات", "Notes")
                };

                foreach (var _ in headers)
                    tbl.Columns.Add(new TableColumn());

                TableRowGroup tgroup = new TableRowGroup();
                tbl.RowGroups.Add(tgroup);

                // Header row
                TableRow headerRow = new TableRow();
                foreach (var h in headers)
                {
                    headerRow.Cells.Add(new TableCell(new Paragraph(new Run(h)))
                    {
                        FontWeight = FontWeights.Bold,
                        Padding = new Thickness(5),
                        BorderBrush = Brushes.Black,
                        BorderThickness = new Thickness(0, 0, 0, 1)
                    });
                }
                tgroup.Rows.Add(headerRow);

                // Data rows
                foreach (var ch in dto.Checks)
                {
                    TableRow r = new TableRow();
                    r.Cells.Add(new TableCell(new Paragraph(new Run(ch.CheckNumber))) { Padding = new Thickness(5) });
                    r.Cells.Add(new TableCell(new Paragraph(new Run(ch.BankName))) { Padding = new Thickness(5) });
                    r.Cells.Add(new TableCell(new Paragraph(new Run(ch.Amount.ToString("N3")))) { Padding = new Thickness(5) });
                    r.Cells.Add(new TableCell(new Paragraph(new Run(ch.DueDate.ToString("yyyy/MM/dd")))) { Padding = new Thickness(5) });
                    r.Cells.Add(new TableCell(new Paragraph(new Run(ch.Notes ?? ""))) { Padding = new Thickness(5) });

                    tgroup.Rows.Add(r);
                }

                doc.Blocks.Add(tbl);
            }
            else
            {
                doc.Blocks.Add(new Paragraph(new Run(UiText.T("لا يوجد شيكات.", "There are no checks."))));
            }

            doc.Blocks.Add(new Paragraph(new Run(" ")));
            doc.Blocks.Add(new Paragraph(new Run(UiText.T("ملاحظات:", "Notes:"))) { FontWeight = FontWeights.Bold });
            doc.Blocks.Add(new Paragraph(new Run(dto.Notes ?? "")));

            doc.Blocks.Add(new Paragraph(new Run("-----------------------------------------------------------")));

            var footer = new Paragraph
            {
                TextAlignment = TextAlignment.Left,
                FontSize = 18,
                FontWeight = FontWeights.Bold
            };
            footer.Inlines.Add(UiText.T("توقيع الموظف: ________________________", "Employee Signature: ________________________"));
            doc.Blocks.Add(footer);
            UiText.ApplyDocument(doc);

            // PRINT
            PrintDialog dialog = new PrintDialog();
            if (dialog.ShowDialog() == true)
            {
                IDocumentPaginatorSource dps = doc;
                dialog.PrintDocument(dps.DocumentPaginator, "Print Voucher A4");
            }
        }





        private void SavePaymentVoucherPdf(RaccoonWarehouse.Domain.Vouchers.DTOs.VoucherPrintData data)
            => RaccoonWarehouse.Helpers.Pdf.DocumentPrintRuntime.Preview(new RaccoonWarehouse.Helpers.Pdf.Reports.PaymentVoucherReportDocument(data), this);




        private FlowDocument BuildVoucherA4Document(VoucherWriteDto dto)
        {
            FlowDocument doc = new FlowDocument
            {
                FlowDirection = FlowDirection.RightToLeft,
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 16,
                PagePadding = new Thickness(50),
                ColumnWidth = double.PositiveInfinity
            };

            // ---- HEADER ----
            Paragraph header = new Paragraph
            {
                TextAlignment = TextAlignment.Center,
                FontSize = 26,
                FontWeight = FontWeights.Bold
            };
            header.Inlines.Add("The System");
            doc.Blocks.Add(header);

            Paragraph title = new Paragraph
            {
                TextAlignment = TextAlignment.Center,
                FontSize = 24,
                FontWeight = FontWeights.Bold
            };
            title.Inlines.Add(UiText.T("سند دفع", "Payment Voucher"));
            doc.Blocks.Add(title);

            doc.Blocks.Add(new Paragraph(new Run("-----------------------------------------------------------")));

            // BASIC INFO
            Table infoTable = new Table();
            infoTable.CellSpacing = 10;
            infoTable.Columns.Add(new TableColumn());
            infoTable.Columns.Add(new TableColumn());

            var group = new TableRowGroup();
            infoTable.RowGroups.Add(group);

            void AddInfo(string label, string value)
            {
                var row = new TableRow();
                row.Cells.Add(new TableCell(new Paragraph(new Run(label)) { FontWeight = FontWeights.Bold }));
                row.Cells.Add(new TableCell(new Paragraph(new Run(value))));
                group.Rows.Add(row);
            }

            AddInfo(UiText.T("رقم السند:", "Voucher No:"), dto.Id.ToString());
            AddInfo(UiText.T("التاريخ:", "Date:"), dto.CreatedDate.ToString("yyyy/MM/dd"));
            AddInfo(UiText.T("العميل:", "Customer:"), AccountComboBox.Text);
            AddInfo(UiText.T("طريقة الدفع:", "Payment Method:"), dto.PaymentType.ToString());
            AddInfo(UiText.T("المبلغ:", "Amount:"), dto.Amount.ToString("N3"));

            doc.Blocks.Add(infoTable);
            doc.Blocks.Add(new Paragraph(new Run(" ")));

            // CHECKS TABLE
            Paragraph checkTitle = new Paragraph(new Run(UiText.T("تفاصيل الشيكات", "Check Details")))
            {
                FontWeight = FontWeights.Bold,
                FontSize = 20
            };
            doc.Blocks.Add(checkTitle);

            if (dto.Checks != null && dto.Checks.Count > 0)
            {
                Table tbl = new Table();
                tbl.CellSpacing = 0;

                string[] headers =
                {
                    UiText.T("رقم الشيك", "Check Number"),
                    UiText.T("البنك", "Bank"),
                    UiText.T("المبلغ", "Amount"),
                    UiText.T("تاريخ الاستحقاق", "Due Date"),
                    UiText.T("ملاحظات", "Notes")
                };
                foreach (var _ in headers)
                    tbl.Columns.Add(new TableColumn());

                TableRowGroup tgroup = new TableRowGroup();
                tbl.RowGroups.Add(tgroup);

                // Header row
                TableRow hr = new TableRow();
                foreach (var h in headers)
                {
                    hr.Cells.Add(new TableCell(new Paragraph(new Run(h)))
                    {
                        FontWeight = FontWeights.Bold,
                        Padding = new Thickness(5),
                        BorderBrush = Brushes.Black,
                        BorderThickness = new Thickness(0, 0, 0, 2)
                    });
                }
                tgroup.Rows.Add(hr);

                // Data rows
                foreach (var ch in dto.Checks)
                {
                    TableRow r = new TableRow();
                    r.Cells.Add(new TableCell(new Paragraph(new Run(ch.CheckNumber))) { Padding = new Thickness(5) });
                    r.Cells.Add(new TableCell(new Paragraph(new Run(ch.BankName))) { Padding = new Thickness(5) });
                    r.Cells.Add(new TableCell(new Paragraph(new Run(ch.Amount.ToString("N3")))) { Padding = new Thickness(5) });
                    r.Cells.Add(new TableCell(new Paragraph(new Run(ch.DueDate.ToString("yyyy/MM/dd")))) { Padding = new Thickness(5) });
                    r.Cells.Add(new TableCell(new Paragraph(new Run(ch.Notes ?? ""))) { Padding = new Thickness(5) });

                    tgroup.Rows.Add(r);
                }

                doc.Blocks.Add(tbl);
            }

            // NOTES
            doc.Blocks.Add(new Paragraph(new Run(" ")));
            doc.Blocks.Add(new Paragraph(new Run(UiText.T("ملاحظات:", "Notes:"))) { FontWeight = FontWeights.Bold });
            doc.Blocks.Add(new Paragraph(new Run(dto.Notes ?? "")));

            doc.Blocks.Add(new Paragraph(new Run("-----------------------------------------------------------")));

            var footer = new Paragraph
            {
                TextAlignment = TextAlignment.Left,
                FontSize = 18,
                FontWeight = FontWeights.Bold
            };
            footer.Inlines.Add(UiText.T("توقيع الموظف: ________________________", "Employee Signature: ________________________"));
            doc.Blocks.Add(footer);
            UiText.ApplyDocument(doc);

            return doc;
        }
        private FixedDocument ConvertFlowDocumentToFixed(FlowDocument flowDoc)
        {
            DocumentPaginator paginator = ((IDocumentPaginatorSource)flowDoc).DocumentPaginator;

            paginator.PageSize = new Size(793, 1122); // A4 size

            FixedDocument fixedDoc = new FixedDocument();

            for (int i = 0; i < paginator.PageCount; i++)
            {
                DocumentPage page = paginator.GetPage(i);

                FixedPage fixedPage = new FixedPage();
                fixedPage.Width = paginator.PageSize.Width;
                fixedPage.Height = paginator.PageSize.Height;

                // WRAP VISUAL INSIDE RECTANGLE → UIElement
                Rectangle rect = new Rectangle
                {
                    Width = paginator.PageSize.Width,
                    Height = paginator.PageSize.Height,
                    Fill = new VisualBrush(page.Visual)
                };

                // add rectangle to page
                fixedPage.Children.Add(rect);

                PageContent pageContent = new PageContent();
                ((IAddChild)pageContent).AddChild(fixedPage);

                fixedDoc.Pages.Add(pageContent);
            }

            return fixedDoc;
        }

        private void ForceRenderDocument(FlowDocument doc)
        {
            // Create hidden RichTextBox to render the document
            RichTextBox rtb = new RichTextBox();
            rtb.Document = doc;
            rtb.Width = 800;
            rtb.Height = 1122;

            // Force layout pass
            rtb.Measure(new Size(800, 1122));
            rtb.Arrange(new Rect(new Size(800, 1122)));
            rtb.UpdateLayout();
        }


        private async void PrintBtn_Click(object sender, RoutedEventArgs e)
        {
            if (!_permissions.Can(PaymentsArea, PermissionOperation.Print)) return;
            var button=sender as System.Windows.Controls.Button;
            if(button!=null)button.IsEnabled=false;
            try
            {
                if(!_currentVoucherId.HasValue)throw new InvalidOperationException(UiText.T("احفظ السند قبل الطباعة.","Save the voucher before printing."));
                var data=await RaccoonWarehouse.Helpers.Pdf.VoucherPrintRuntime.LoadAsync(_currentVoucherId.Value,VoucherType.Payment);
                SavePaymentVoucherPdf(data);
            }
            catch(Exception ex){MessageBox.Show(UiText.T("تعذرت طباعة السند: ","Voucher printing failed: ")+ex.Message,UiText.T("خطأ","Error"),MessageBoxButton.OK,MessageBoxImage.Error);}
            finally{if(button!=null)button.IsEnabled=true;}
        }

        #endregion
        #region search voucher 
        private async void SearchVoucherBtn_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var search = new SearchVoucherWindow(_voucherService, _allAccountUsers, false);
                if (search.ShowDialog() == true && search.Result != null)
                {
                    await LoadVoucherWithLoadingAsync(search.Result);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"{UiText.T("حدث خطأ أثناء البحث عن السند", "An error occurred while searching for the voucher")}:\n{ex.Message}", UiText.T("خطأ", "Error"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async Task LoadVoucherWithLoadingAsync(VoucherReadDto dto)
        {
            _loadingService.Show();
            try
            {
                await Task.Delay(1);
                LoadVoucher(dto);
            }
            finally
            {
                _loadingService.Hide();
            }
        }

        private void LoadVoucher(VoucherReadDto dto)
        {
            if (dto == null)
                return;

            _currentVoucherId = dto.Id;
            _originalChecks = dto.Checks?.ToList() ?? new();

            ReceiptNumber.Text = dto.VoucherNumber;
            ReceiptDate.SelectedDate = dto.CreatedDate;
            Amount.Text = dto.Amount.ToString();
            ReceiptDescription.Text = dto.Notes;

            var accountId = dto.SupplierId ?? dto.CustomerId;
            AccountComboBox.SelectedValue = accountId;
            if (accountId.HasValue)
                AccountComboBox.SelectedItem = _allAccountUsers.FirstOrDefault(user => user.Id == accountId.Value);
            WarehouseComboBox.SelectedValue = dto.WarehouseId;

            PaymentTypeCombo.SelectedIndex = (int)dto.PaymentType - 1;

            _checks = dto.Checks?.Select(c => new CheckWriteDto
            {
                Id = c.Id,
                BankName = c.BankName,
                CheckNumber = c.CheckNumber,
                Amount = c.Amount,
                Status = c.Status,
                Notes = c.Notes,
                DueDate = c.DueDate
            }).ToList() ?? new();

            ChecksGrid.ItemsSource = _checks;
            ChecksGrid.Visibility = dto.PaymentType == PaymentType.Check ? Visibility.Visible : Visibility.Collapsed;
            AddCheckButton.Visibility = dto.PaymentType == PaymentType.Check ? Visibility.Visible : Visibility.Collapsed;
            CheckFieldsPanel.Visibility = dto.PaymentType == PaymentType.Check ? Visibility.Visible : Visibility.Collapsed;
            _autoAmountText = null;
            RefreshChecksSummary();
            UiText.ApplyTranslations(this);

            PrintBtn.Visibility = Visibility.Visible;
            NewVoucherBtn.Visibility = Visibility.Visible;
            ApplyVoucherPermissions();
        }
        #endregion
        #region payment method handle 
        private PaymentMethod MapPaymentMethod(PaymentType paymentType)
        {
            return paymentType switch
            {
                PaymentType.Cash => PaymentMethod.Cash,
                PaymentType.Visa => PaymentMethod.Visa,
                PaymentType.Master => PaymentMethod.Master,
                PaymentType.Debit => PaymentMethod.BankTransfer,
                PaymentType.Check => PaymentMethod.Check,
                PaymentType.MobilePayment => PaymentMethod.MobilePayment,
                PaymentType.Credit => PaymentMethod.Credit,
                _ => PaymentMethod.Cash
            };
        }

        private FinancialSourceType GetSourceType(VoucherType voucherType)
        {
            return voucherType switch
            {
                VoucherType.Receipt => FinancialSourceType.ReceiptVoucher,
                VoucherType.Payment => FinancialSourceType.PaymentVoucher,
                _ => FinancialSourceType.Manual
            };
        }

        private TransactionDirection GetDirection(VoucherType voucherType)
        {
            // سند قبض = In ، سند صرف = Out
            return voucherType switch
            {
                VoucherType.Receipt => TransactionDirection.In,
                VoucherType.Payment => TransactionDirection.Out,
                _ => TransactionDirection.In
            };
        }

        // hideLoading: the loading window is topmost, so it is hidden before a message is shown.
        private bool ValidatePaymentByCheck(decimal voucherAmount, Action? hideLoading = null)
        {
            if (_checks.Count == 0)
            {
                hideLoading?.Invoke();
                MessageBox.Show(UiText.T("يرجى إضافة شيك واحد على الأقل.", "Please add at least one check."), UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            if (_checks.Any(c => string.IsNullOrWhiteSpace(c.CheckNumber) || c.Amount <= 0))
            {
                hideLoading?.Invoke();
                MessageBox.Show(UiText.T("بيانات الشيك غير مكتملة أو تحتوي مبالغ غير صالحة.", "The check data is incomplete or contains invalid amounts."), UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            var duplicateCheck = _checks
                .Where(c => !string.IsNullOrWhiteSpace(c.CheckNumber))
                .GroupBy(c => c.CheckNumber.Trim(), StringComparer.OrdinalIgnoreCase)
                .Any(g => g.Count() > 1);

            if (duplicateCheck)
            {
                hideLoading?.Invoke();
                MessageBox.Show(UiText.T("لا يمكن تكرار رقم الشيك داخل نفس السند.", "The check number cannot be duplicated within the same voucher."), UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            var totalChecks = _checks.Sum(c => c.Amount);
            if (totalChecks != voucherAmount)
            {
                hideLoading?.Invoke();
                MessageBox.Show(UiText.T("مجموع مبالغ الشيكات يجب أن يساوي مبلغ السند.", "The total of the checks must equal the voucher amount."), UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            return true;
        }

        #endregion
        private void BackBtn_Click(object sender, RoutedEventArgs e)
        {
            this.Close();
        }
    }
}
