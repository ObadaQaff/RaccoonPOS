using RaccoonWarehouse.Application.Service.Accounting;
using RaccoonWarehouse.Application.Service.Settings;
using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Common.Loading;
using IPermissionService = RaccoonWarehouse.Core.Permissions.IPermissionService;
using RaccoonWarehouse.Domain.Accounting.Enums;
using RaccoonWarehouse.Domain.Accounting.JournalEntries.DTOs;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Helpers.Localization;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;

namespace RaccoonWarehouse.Accounting
{
    /// <summary>
    /// Opening balances entry: one sheet for GL accounts, one for customers and one for suppliers.
    /// Posts a single balanced journal entry (ReferenceType "OpeningBalance"); any difference goes
    /// to the chosen equity offset account. Party lines carry the customer/supplier so statements
    /// and aging pick them up. Corrections: reverse the entry from the journal browser and re-post.
    /// </summary>
    public partial class OpeningBalancesWindow : Window
    {
        private const string DefaultOffsetAccountCode = "3110000000";

        private readonly IAccountingService _accountingService;
        private readonly IAccountingFeatureService _featureService;
        private readonly ILoadingService _loadingService;
        private readonly IUserService _userService;
        private readonly IPermissionService _permissions;

        private readonly ObservableCollection<OpeningRow> _accountRows = new();
        private readonly ObservableCollection<OpeningRow> _customerRows = new();
        private readonly ObservableCollection<OpeningRow> _supplierRows = new();
        private int _receivableAccountId;
        private int _payableAccountId;
        private bool _loaded;

        public OpeningBalancesWindow(IAccountingService accountingService, IAccountingFeatureService featureService, ILoadingService loadingService, IUserService userService, IPermissionService permissions)
        {
            _permissions = permissions;
            _accountingService = accountingService;
            _featureService = featureService;
            _loadingService = loadingService;
            _userService = userService;

            InitializeComponent();
            UiText.ApplyWindow(this);

            EntryDatePicker.SelectedDate = DateTime.Today;
            DescriptionTextBox.Text = "أرصدة افتتاحية";
            AccountsGrid.ItemsSource = _accountRows;
            CustomersGrid.ItemsSource = _customerRows;
            SuppliersGrid.ItemsSource = _supplierRows;
            Loaded += OpeningBalancesWindow_Loaded;
        }

        private async void OpeningBalancesWindow_Loaded(object sender, RoutedEventArgs e)
        {
            if (_loaded) return;
            _loaded = true;

            string? error = null;
            var disabled = false;
            try
            {
                _loadingService.Show();
                await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
                if (!await _featureService.IsEnabledAsync())
                    disabled = true;
                else
                    error = await LoadAsync();
            }
            catch (Exception ex)
            {
                error = ex.Message;
            }
            finally
            {
                _loadingService.Hide();
            }

            if (disabled)
            {
                MessageBox.Show("نظام المحاسبة متوقف حالياً.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                Close();
                return;
            }

            if (error != null)
                MessageBox.Show($"تعذر تحميل البيانات: {error}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
        }

        private async Task<string?> LoadAsync()
        {
            var controls = await _accountingService.GetPartyControlAccountIdsAsync();
            _receivableAccountId = controls.ReceivableId;
            _payableAccountId = controls.PayableId;

            var accountsResult = await _accountingService.GetAccountsAsync(activeOnly: true);
            if (!accountsResult.Success)
                return accountsResult.Message ?? "فشل تحميل الحسابات.";

            var posting = (accountsResult.Data ?? new()).Where(x => x.IsPosting).OrderBy(x => x.Code).ToList();

            _accountRows.Clear();
            foreach (var account in posting.Where(x => x.Id != _receivableAccountId && x.Id != _payableAccountId))
                _accountRows.Add(Track(new OpeningRow { Id = account.Id, Code = account.Code, Name = account.Name }));

            var equity = posting.Where(x => x.AccountType == AccountType.Equity).ToList();
            OffsetAccountComboBox.ItemsSource = equity
                .Select(x => new OffsetItem(x.Id, $"{x.Code} - {x.Name}"))
                .ToList();
            OffsetAccountComboBox.DisplayMemberPath = nameof(OffsetItem.Label);
            OffsetAccountComboBox.SelectedValuePath = nameof(OffsetItem.Id);
            var defaultOffset = equity.FirstOrDefault(x => x.Code == DefaultOffsetAccountCode) ?? equity.FirstOrDefault();
            if (defaultOffset != null)
                OffsetAccountComboBox.SelectedValue = defaultOffset.Id;

            var usersResult = await _userService.GetAllAsync();
            var users = usersResult.Success ? usersResult.Data ?? new() : new();
            _customerRows.Clear();
            foreach (var user in users.Where(x => x.Role == UserRole.Customer).OrderBy(x => x.Name))
                _customerRows.Add(Track(new OpeningRow { Id = user.Id, Name = user.Name ?? user.Id.ToString() }));
            _supplierRows.Clear();
            foreach (var user in users.Where(x => x.Role == UserRole.Supplier).OrderBy(x => x.Name))
                _supplierRows.Add(Track(new OpeningRow { Id = user.Id, Name = user.Name ?? user.Id.ToString() }));

            var previous = await _accountingService.CountOpeningEntriesAsync();
            PreviousEntriesTextBlock.Text = previous == 0
                ? "لا يوجد قيد أرصدة افتتاحية مرحّل سابقاً."
                : $"تنبيه: يوجد {previous} قيد أرصدة افتتاحية مرحّل سابقاً. لا تدخل نفس الأرصدة مرتين؛ للتصحيح اعكس القيد القديم من سجل القيود.";

            UpdateTotals();
            return null;
        }

        private OpeningRow Track(OpeningRow row)
        {
            row.PropertyChanged += (_, _) => UpdateTotals();
            return row;
        }

        private IEnumerable<OpeningRow> AllRows => _accountRows.Concat(_customerRows).Concat(_supplierRows);

        private void UpdateTotals()
        {
            var debit = AllRows.Sum(x => x.Debit);
            var credit = AllRows.Sum(x => x.Credit);
            var difference = Math.Round(debit - credit, 3);
            TotalsTextBlock.Text = $"مدين: {debit:N3}    دائن: {credit:N3}";
            DifferenceTextBlock.Text = difference == 0m
                ? "متوازن"
                : difference > 0m
                    ? $"الفرق {difference:N3} يرحّل دائن للحساب المقابل"
                    : $"الفرق {-difference:N3} يرحّل مدين للحساب المقابل";
        }

        private void SearchTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            var term = SearchTextBox.Text?.Trim() ?? string.Empty;
            foreach (var grid in new[] { AccountsGrid, CustomersGrid, SuppliersGrid })
            {
                grid.CommitEdit(DataGridEditingUnit.Row, true);
                var view = CollectionViewSource.GetDefaultView(grid.ItemsSource);
                if (view == null) continue;
                view.Filter = term.Length == 0
                    ? null
                    : item => item is OpeningRow row
                        && (row.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
                            || (row.Code ?? string.Empty).Contains(term, StringComparison.Ordinal));
            }
        }

        private const string TransactionsArea = "Accounting.FinancialTransactions";

        // This screen stays section-manager (Admin) only, as before; the operation check lets a detailed role switch one action off.
        private bool IsDenied(PermissionOperation operation)
        {
            if (_permissions.HasPermission(TransactionsArea, PermissionLevel.Admin) && _permissions.Can(TransactionsArea, operation)) return false;
            MessageBox.Show(UiText.T("ليس لديك صلاحية لتنفيذ هذه العملية.", "You do not have permission to perform this operation."), UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return true;
        }

        private async void PostBtn_Click(object sender, RoutedEventArgs e)
        {
            if (IsDenied(PermissionOperation.Create)) return;
            foreach (var grid in new[] { AccountsGrid, CustomersGrid, SuppliersGrid })
                grid.CommitEdit(DataGridEditingUnit.Row, true);

            if (AllRows.Any(x => x.Debit < 0 || x.Credit < 0))
            {
                MessageBox.Show("المبالغ لا يمكن أن تكون سالبة.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (AllRows.Any(x => x.Debit > 0 && x.Credit > 0))
            {
                MessageBox.Show("كل سطر إما مدين أو دائن، مش الاثنين.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (OffsetAccountComboBox.SelectedValue is not int offsetAccountId)
            {
                MessageBox.Show("اختر الحساب المقابل للفرق.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var description = string.IsNullOrWhiteSpace(DescriptionTextBox.Text) ? "أرصدة افتتاحية" : DescriptionTextBox.Text.Trim();
            var lines = new List<JournalEntryLineWriteDto>();
            foreach (var row in _accountRows.Where(x => x.Debit > 0 || x.Credit > 0))
                lines.Add(new JournalEntryLineWriteDto { AccountId = row.Id, Debit = row.Debit, Credit = row.Credit, Description = description });
            foreach (var row in _customerRows.Where(x => x.Debit > 0 || x.Credit > 0))
                lines.Add(new JournalEntryLineWriteDto { AccountId = _receivableAccountId, PartyUserId = row.Id, CustomerId = row.Id, Debit = row.Debit, Credit = row.Credit, Description = $"{description} - {row.Name}" });
            foreach (var row in _supplierRows.Where(x => x.Debit > 0 || x.Credit > 0))
                lines.Add(new JournalEntryLineWriteDto { AccountId = _payableAccountId, PartyUserId = row.Id, SupplierId = row.Id, Debit = row.Debit, Credit = row.Credit, Description = $"{description} - {row.Name}" });

            if (lines.Count == 0)
            {
                MessageBox.Show("ما في أي مبلغ مدخل.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var difference = Math.Round(lines.Sum(x => x.Debit) - lines.Sum(x => x.Credit), 3);
            if (difference != 0m)
            {
                lines.Add(new JournalEntryLineWriteDto
                {
                    AccountId = offsetAccountId,
                    Debit = difference < 0m ? -difference : 0m,
                    Credit = difference > 0m ? difference : 0m,
                    Description = $"{description} - فرق الأرصدة الافتتاحية"
                });
            }

            var entryDate = EntryDatePicker.SelectedDate ?? DateTime.Today;
            var confirm = new StringBuilder()
                .AppendLine($"ترحيل قيد أرصدة افتتاحية بتاريخ {entryDate:dd/MM/yyyy}؟")
                .AppendLine($"عدد السطور: {lines.Count}")
                .AppendLine($"الإجمالي: {lines.Sum(x => x.Debit):N3}");
            if (difference != 0m)
                confirm.AppendLine($"الفرق للحساب المقابل: {Math.Abs(difference):N3}");
            if (MessageBox.Show(confirm.ToString(), "تأكيد", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;

            var dto = new JournalEntryWriteDto
            {
                Description = description,
                EntryDate = entryDate,
                ReferenceType = AccountingService.OpeningBalanceReferenceType,
                Lines = lines
            };

            string? error = null;
            string? entryNumber = null;
            _loadingService.Show();
            try
            {
                var result = await _accountingService.PostJournalEntryAsync(dto);
                if (result.Success)
                    entryNumber = result.Data?.EntryNumber;
                else
                    error = result.Message ?? "فشل ترحيل القيد.";
            }
            catch (Exception ex)
            {
                error = ex.Message;
            }
            finally
            {
                _loadingService.Hide();
            }

            if (error != null)
            {
                MessageBox.Show(error, "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            MessageBox.Show($"تم ترحيل قيد الأرصدة الافتتاحية.\nرقم القيد: {entryNumber}", "تم", MessageBoxButton.OK, MessageBoxImage.Information);
            foreach (var row in AllRows)
            {
                row.Debit = 0m;
                row.Credit = 0m;
            }

            var previous = await _accountingService.CountOpeningEntriesAsync();
            PreviousEntriesTextBlock.Text =
                $"تنبيه: يوجد {previous} قيد أرصدة افتتاحية مرحّل سابقاً. لا تدخل نفس الأرصدة مرتين؛ للتصحيح اعكس القيد القديم من سجل القيود.";
        }

        private void AmountTextBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            if (sender is not TextBox textBox) return;
            e.Handled = true;

            var sb = new StringBuilder();
            foreach (var ch in e.Text)
            {
                if (ch >= '٠' && ch <= '٩') sb.Append((char)('0' + (ch - '٠')));      // ٠-٩
                else if (ch >= '۰' && ch <= '۹') sb.Append((char)('0' + (ch - '۰'))); // ۰-۹
                else if (char.IsDigit(ch) && ch < 128) sb.Append(ch);
                else if (ch == '.' || ch == ',' || ch == '٫' || ch == '٬')                // . , ٫ ٬
                {
                    var rest = textBox.Text.Remove(textBox.SelectionStart, textBox.SelectionLength);
                    if (!rest.Contains('.') && !sb.ToString().Contains('.')) sb.Append('.');
                }
            }

            if (sb.Length == 0) return;
            var start = textBox.SelectionStart;
            textBox.SelectedText = sb.ToString();
            textBox.CaretIndex = start + sb.Length;
        }

        private void BackBtn_Click(object sender, RoutedEventArgs e) => Close();

        private sealed record OffsetItem(int Id, string Label);

        public sealed class OpeningRow : INotifyPropertyChanged
        {
            private decimal _debit;
            private decimal _credit;

            public int Id { get; init; }
            public string? Code { get; init; }
            public string Name { get; init; } = string.Empty;

            public decimal Debit
            {
                get => _debit;
                set
                {
                    var rounded = Math.Round(value, 3);
                    if (_debit == rounded) return;
                    _debit = rounded;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Debit)));
                }
            }

            public decimal Credit
            {
                get => _credit;
                set
                {
                    var rounded = Math.Round(value, 3);
                    if (_credit == rounded) return;
                    _credit = rounded;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Credit)));
                }
            }

            public event PropertyChangedEventHandler? PropertyChanged;
        }
    }
}
