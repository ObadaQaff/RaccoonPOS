using RaccoonWarehouse.Application.Service.Accounting;
using RaccoonWarehouse.Application.Service.Checks;
using RaccoonWarehouse.Domain.Checks.DTOs;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Core.Interface;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Domain.Accounting.JournalEntries.DTOs;
using RaccoonWarehouse.Domain.Settings;
using RaccoonWarehouse.Domain.Vouchers;
using RaccoonWarehouse.Domain.Users;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Navigation;
using RaccoonWarehouse.Invoices;
using RaccoonWarehouse.Common.Loading;
using IPermissionService = RaccoonWarehouse.Core.Permissions.IPermissionService;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace RaccoonWarehouse
{
    public partial class ChecksDashboard : Window
    {
        private sealed class FilterOption
        {
            public string Key { get; init; } = string.Empty;
            public string Display { get; init; } = string.Empty;
        }

        private sealed class PartyFilterOption
        {
            public int? UserId { get; init; }
            public string Display { get; init; } = string.Empty;
        }

        private sealed class CheckDashboardRow
            : INotifyPropertyChanged
        {
            private readonly CheckReadDto _check;

            public CheckDashboardRow(CheckReadDto check, IReadOnlyDictionary<int, string> userNames)
            {
                _check = check;

                if (check.Invoice?.CustomerId is int invoiceCustomerId)
                    SetParty(invoiceCustomerId, "customer", userNames);
                else if (check.Invoice?.SupplierId is int invoiceSupplierId)
                    SetParty(invoiceSupplierId, "supplier", userNames);
                else if (check.Voucher?.CustomerId is int voucherCustomerId)
                    SetParty(voucherCustomerId, "customer", userNames);
                else if (check.Voucher?.SupplierId is int voucherSupplierId)
                    SetParty(voucherSupplierId, "supplier", userNames);
                else if (check.StockDocument?.SupplierId is int stockSupplierId)
                    SetParty(stockSupplierId, "supplier", userNames);
            }

            public int? PartyUserId { get; private set; }
            public string PartyName { get; private set; } = "-";
            public string PartyTypeKey { get; private set; } = "none";
            public string PartyTypeText => PartyTypeKey switch
            {
                "customer" => UiText.T("عميل", "Customer"),
                "supplier" => UiText.T("مورد", "Supplier"),
                _ => UiText.T("غير مرتبط", "Unlinked")
            };

            public int Id => _check.Id;
            public string CheckNumber => _check.CheckNumber ?? string.Empty;
            public string BankName => _check.BankName ?? string.Empty;
            public DateTime DueDate => _check.DueDate;
            public decimal Amount => _check.Amount;
            public string Notes => _check.Notes ?? string.Empty;
            public DateTime CreatedDate => _check.CreatedDate;

            public string SourceTypeKey => _check.InvoiceId.HasValue ? "invoice"
                : _check.VoucherId.HasValue ? "voucher"
                : _check.StockDocumentId.HasValue ? "stock"
                : "none";
            public string SourceTypeText => SourceTypeKey switch
            {
                "invoice" => UiText.T("فاتورة", "Invoice"),
                "voucher" => UiText.T("سند", "Voucher"),
                "stock" => _check.StockDocument?.Type == StockVoucherType.Out
                    ? UiText.T("سند إخراج", "Stock-out")
                    : UiText.T("سند إدخال", "Stock-in"),
                _ => UiText.T("بدون مصدر", "No source")
            };

            public string SourceNumber => _check.Invoice?.InvoiceNumber
                ?? _check.Voucher?.VoucherNumber
                ?? (string.IsNullOrWhiteSpace(_check.StockDocument?.DocumentNumber) ? null : _check.StockDocument!.DocumentNumber)
                ?? "-";

            public string SourceReferenceType => _check.InvoiceId.HasValue ? "Invoice"
                : _check.VoucherId.HasValue ? "Voucher"
                : _check.StockDocumentId.HasValue ? "StockDocument"
                : string.Empty;

            public int? SourceReferenceId => _check.InvoiceId ?? _check.VoucherId ?? _check.StockDocumentId;
            public bool CanOpenSource => SourceReferenceId.HasValue && !string.IsNullOrWhiteSpace(SourceReferenceType);

            public event PropertyChangedEventHandler? PropertyChanged;

            public CheckStatus Status
            {
                get => Enum.IsDefined(typeof(CheckStatus), _check.Status) ? _check.Status : CheckStatus.Pending;
                set
                {
                    if (_check.Status == value)
                        return;

                    _check.Status = value;
                    OnPropertyChanged(nameof(Status));
                    OnPropertyChanged(nameof(StatusKey));
                    OnPropertyChanged(nameof(StatusText));
                }
            }

            public string StatusKey => Status.ToString().ToLowerInvariant();

            public string StatusText => StatusKey switch
            {
                "pending" => UiText.T("معلق", "Pending"),
                "deposited" => UiText.T("مودع", "Deposited"),
                "cleared" => UiText.T("مصفّى", "Cleared"),
                "bounced" => UiText.T("راجع", "Bounced"),
                "cancelled" => UiText.T("ملغى", "Cancelled"),
                _ => UiText.T("معلق", "Pending")
            };

            public bool MatchesSearch(string search)
            {
                if (string.IsNullOrWhiteSpace(search))
                    return true;

                return (CheckNumber?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false)
                    || (BankName?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false)
                    || (Notes?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false)
                    || (SourceNumber?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false)
                    || PartyName.Contains(search, StringComparison.OrdinalIgnoreCase)
                    || PartyTypeText.Contains(search, StringComparison.OrdinalIgnoreCase)
                    || StatusKey.Contains(search, StringComparison.OrdinalIgnoreCase)
                    || StatusText.Contains(search, StringComparison.OrdinalIgnoreCase)
                    || Amount.ToString("N2").Contains(search, StringComparison.OrdinalIgnoreCase)
                    || Id.ToString().Contains(search, StringComparison.OrdinalIgnoreCase);
            }

            private void SetParty(int userId, string typeKey, IReadOnlyDictionary<int, string> userNames)
            {
                PartyUserId = userId;
                PartyTypeKey = typeKey;
                PartyName = userNames.TryGetValue(userId, out var name) && !string.IsNullOrWhiteSpace(name)
                    ? name
                    : $"#{userId}";
            }

            private void OnPropertyChanged(string propertyName)
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
            }
        }

        private readonly ICheckService _checkService;
        private readonly IAccountingService _accountingService;
        private readonly IUOW _uow;
        private readonly ApplicationDbContext _db;
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly SourceDocumentNavigationService _sourceDocumentNavigationService;
        private readonly ILoadingService _loadingService;
        private readonly IPermissionService _permissions;
        private readonly List<CheckDashboardRow> _checks = new();
        private ICollectionView? _checksView;
        private bool _isLoaded;
        private bool _isRefreshingPartyFilter;
        private string _partyNameSearch = string.Empty;

        public ChecksDashboard(
            ICheckService checkService,
            IAccountingService accountingService,
            IUOW uow,
            ApplicationDbContext db,
            IServiceScopeFactory scopeFactory,
            SourceDocumentNavigationService sourceDocumentNavigationService,
            ILoadingService loadingService,
            IPermissionService permissions)
        {
            _permissions = permissions;
            _checkService = checkService;
            _accountingService = accountingService;
            _uow = uow;
            _db = db;
            _scopeFactory = scopeFactory;
            _sourceDocumentNavigationService = sourceDocumentNavigationService;
            _loadingService = loadingService;


            InitializeComponent();
            PartyFilter.AddHandler(TextBox.TextChangedEvent, new TextChangedEventHandler(PartyFilter_TextChanged));
            UiText.ApplyWindow(this);
            InitializeFilters();
            ApplyHelpTexts();
            FeatureStateText.Text = UiText.T(
                "استعرض الشيكات وانتقل إلى الفاتورة أو السند المرتبط بها مباشرة.",
                "Browse checks and jump to the linked invoice or voucher directly.");

            Loaded += async (_, _) =>
            {
                if (_isLoaded)
                    return;

                _isLoaded = true;
                await LoadChecksAsync();
            };
        }

        private void InitializeFilters()
        {
            StatusFilter.ItemsSource = new[]
            {
                new FilterOption { Key = "all", Display = UiText.T("الكل", "All") },
                new FilterOption { Key = "pending", Display = UiText.T("معلق", "Pending") },
                new FilterOption { Key = "deposited", Display = UiText.T("مودع", "Deposited") },
                new FilterOption { Key = "cleared", Display = UiText.T("مصفّى", "Cleared") },
                new FilterOption { Key = "bounced", Display = UiText.T("راجع", "Bounced") },
                new FilterOption { Key = "cancelled", Display = UiText.T("ملغى", "Cancelled") }
            };
            StatusFilter.SelectedIndex = 0;

            SourceFilter.ItemsSource = new[]
            {
                new FilterOption { Key = "all", Display = UiText.T("الكل", "All") },
                new FilterOption { Key = "invoice", Display = UiText.T("فواتير", "Invoices") },
                new FilterOption { Key = "voucher", Display = UiText.T("سندات", "Vouchers") },
                new FilterOption { Key = "stock", Display = UiText.T("سندات إدخال", "Stock-in") },
                new FilterOption { Key = "none", Display = UiText.T("بدون مصدر", "No source") }
            };
            SourceFilter.SelectedIndex = 0;

            PartyTypeFilter.ItemsSource = new[]
            {
                new FilterOption { Key = "all", Display = UiText.T("كل الجهات", "All parties") },
                new FilterOption { Key = "customer", Display = UiText.T("العملاء", "Customers") },
                new FilterOption { Key = "supplier", Display = UiText.T("الموردون", "Suppliers") },
                new FilterOption { Key = "none", Display = UiText.T("غير مرتبط", "Unlinked") }
            };
            PartyTypeFilter.SelectedIndex = 0;
        }

        private async Task LoadChecksAsync()
        {
            var result = await _checkService.GetAllWithIncludeAsync(x => x.Invoice, x => x.Voucher, x => x.StockDocument);
            if (!result.Success || result.Data == null)
            {
                MessageBox.Show(
                    result.Message ?? UiText.T("تعذر تحميل الشيكات.", "Could not load checks."),
                    UiText.T("خطأ", "Error"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                return;
            }

            var userNames = await _db.Set<User>()
                .AsNoTracking()
                .ToDictionaryAsync(x => x.Id, x => x.Name);

            _checks.Clear();
            _checks.AddRange(result.Data
                .OrderByDescending(x => x.DueDate)
                .ThenByDescending(x => x.Id)
                .Select(x => new CheckDashboardRow(x, userNames)));

            RefreshPartyFilterOptions();

            _checksView = CollectionViewSource.GetDefaultView(_checks);
            _checksView.Filter = FilterChecks;
            ChecksGrid.ItemsSource = _checksView;

            ApplyTranslations();
            UpdateCounters();
        }

        private void ApplyTranslations()
        {
            UiText.ApplyTranslations(this);
            PartyTypeColumn.Header = UiText.T("نوع الجهة", "Party type");
            PartyNameColumn.Header = UiText.T("المستخدم", "User");
        }

        private bool FilterChecks(object item)
        {
            if (item is not CheckDashboardRow row)
                return false;

            var search = SearchBox.Text?.Trim() ?? string.Empty;
            if (!row.MatchesSearch(search))
                return false;

            if (StatusFilter.SelectedItem is FilterOption statusFilter && statusFilter.Key != "all")
            {
                if (!string.Equals(row.StatusKey, statusFilter.Key, StringComparison.OrdinalIgnoreCase))
                    return false;
            }

            if (SourceFilter.SelectedItem is FilterOption sourceFilter && sourceFilter.Key != "all")
            {
                if (!string.Equals(row.SourceTypeKey, sourceFilter.Key, StringComparison.OrdinalIgnoreCase))
                    return false;
            }

            if (PartyTypeFilter.SelectedItem is FilterOption partyTypeFilter && partyTypeFilter.Key != "all")
            {
                if (!string.Equals(row.PartyTypeKey, partyTypeFilter.Key, StringComparison.OrdinalIgnoreCase))
                    return false;
            }

            if (PartyFilter.SelectedItem is PartyFilterOption partyFilter && partyFilter.UserId.HasValue &&
                string.IsNullOrWhiteSpace(_partyNameSearch))
            {
                if (row.PartyUserId != partyFilter.UserId.Value)
                    return false;
            }

            if (!string.IsNullOrWhiteSpace(_partyNameSearch) &&
                !row.PartyName.Contains(_partyNameSearch, StringComparison.OrdinalIgnoreCase))
                return false;

            if (DueFromPicker.SelectedDate.HasValue && row.DueDate.Date < DueFromPicker.SelectedDate.Value.Date)
                return false;

            if (DueToPicker.SelectedDate.HasValue && row.DueDate.Date > DueToPicker.SelectedDate.Value.Date)
                return false;

            return true;
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            FilterChanged(sender, e);
        }

        private void FilterChanged(object sender, RoutedEventArgs e)
        {
            _checksView?.Refresh();
            UpdateCounters();
        }

        private void PartyTypeFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            RefreshPartyFilterOptions();
            FilterChanged(sender, e);
        }

        private void PartyFilter_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_isRefreshingPartyFilter || !PartyFilter.IsEditable)
                return;

            var text = PartyFilter.Text?.Trim() ?? string.Empty;
            if (PartyFilter.SelectedItem is PartyFilterOption selected && !selected.UserId.HasValue &&
                string.Equals(text, selected.Display, StringComparison.Ordinal))
                text = string.Empty;

            _partyNameSearch = text;
            _checksView?.Refresh();
            UpdateCounters();

            if (PartyFilter.IsKeyboardFocusWithin && !string.IsNullOrWhiteSpace(text))
                PartyFilter.IsDropDownOpen = true;
        }

        private void RefreshPartyFilterOptions()
        {
            if (PartyFilter == null)
                return;

            _isRefreshingPartyFilter = true;

            try
            {
                var selectedType = (PartyTypeFilter?.SelectedItem as FilterOption)?.Key ?? "all";
                var options = new List<PartyFilterOption>
                {
                    new() { UserId = null, Display = UiText.T("كل المستخدمين", "All users") }
                };
                options.AddRange(_checks
                    .Where(x => x.PartyUserId.HasValue && (selectedType == "all" || x.PartyTypeKey == selectedType))
                    .GroupBy(x => new { x.PartyUserId, x.PartyName })
                    .OrderBy(x => x.Key.PartyName)
                    .Select(x => new PartyFilterOption { UserId = x.Key.PartyUserId, Display = x.Key.PartyName }));

                PartyFilter.ItemsSource = options;
                PartyFilter.SelectedIndex = 0;
                _partyNameSearch = string.Empty;
            }
            finally
            {
                _isRefreshingPartyFilter = false;
            }
        }

        private void UpdateCounters()
        {
            TotalChecksText.Text = _checks.Count.ToString();
            VisibleChecksText.Text = _checksView?.Cast<object>().Count().ToString() ?? "0";
            DueChecksText.Text = _checksView?.Cast<CheckDashboardRow>()
                .Count(x => x.Status is CheckStatus.Pending or CheckStatus.Deposited)
                .ToString() ?? "0";
        }

        private void ApplyHelpTexts()
        {
            SearchLabel.Text = UiText.T("بحث", "Search");
            StatusFilterLabel.Text = UiText.T("الحالة", "Status");
            SourceFilterLabel.Text = UiText.T("المصدر", "Source");
            PartyTypeFilterLabel.Text = UiText.T("نوع الجهة", "Party type");
            PartyFilterLabel.Text = UiText.T("الجهة", "Party");
            DueFromLabel.Text = UiText.T("الاستحقاق من", "Due from");
            DueToLabel.Text = UiText.T("الاستحقاق إلى", "Due to");

            SetHelp(WorkflowHelp, CheckHelpTexts.Workflow);
            SetHelp(SearchHelp, CheckHelpTexts.Search);
            SetHelp(StatusHelp, CheckHelpTexts.Statuses);
            SetHelp(SourceHelp, CheckHelpTexts.Source);
            SetHelp(PartyTypeHelp, CheckHelpTexts.PartyType);
            SetHelp(PartyHelp, CheckHelpTexts.Party);
            SetHelp(DueDatesHelp, CheckHelpTexts.DueDates);
        }

        private static void SetHelp(RaccoonWarehouse.Common.HelpHint hint, (string Title, string Text) help)
        {
            hint.SetHelp(help.Title, help.Text);
        }

        private const string TransactionsArea = "Accounting.FinancialTransactions";

        private bool IsDenied(PermissionOperation operation)
        {
            if (_permissions.Can(TransactionsArea, operation)) return false;
            MessageBox.Show(UiText.T("ليس لديك صلاحية لتنفيذ هذه العملية.", "You do not have permission to perform this operation."), UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return true;
        }

        private async Task ChangeCheckStatusAsync(CheckStatus targetStatus)
        {
            if (IsDenied(PermissionOperation.Post)) return;
            var loadingShown = false;
            try
            {
                if (ChecksGrid.SelectedItem is not CheckDashboardRow selectedRow)
                {
                    MessageBox.Show(
                        UiText.T("يجب تحديد شيك أولاً.", "You must select a check first."),
                        UiText.T("تنبيه", "Notice"),
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                    return;
                }

                using var scope = _scopeFactory.CreateScope();
                var checkService = scope.ServiceProvider.GetRequiredService<ICheckService>();

                // The service owns the rules and the posting; the screen only explains and confirms.
                var previewResult = await checkService.GetStatusChangePreviewAsync(selectedRow.Id, targetStatus);
                if (!previewResult.Success || previewResult.Data == null)
                {
                    MessageBox.Show(
                        CheckHelpTexts.FromServiceMessage(
                            previewResult.Message,
                            UiText.T("تعذر تحميل الشيك.", "Could not load the check.")),
                        UiText.T("خطأ", "Error"),
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                    return;
                }

                var preview = previewResult.Data;
                if (preview.Error != CheckRuleError.None)
                {
                    MessageBox.Show(
                        CheckHelpTexts.RuleMessage(preview.Error),
                        UiText.T("تنبيه", "Notice"),
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                    return;
                }

                var confirmWindow = new CheckStatusChangeWindow(preview)
                {
                    Owner = this
                };

                if (confirmWindow.ShowDialog() != true)
                    return;

                _loadingService.Show();
                loadingShown = true;

                var updateResult = await checkService.ChangeStatusAsync(selectedRow.Id, targetStatus, confirmWindow.MovementDate);
                if (!updateResult.Success)
                {
                    MessageBox.Show(
                        CheckHelpTexts.FromServiceMessage(
                            updateResult.Message,
                            UiText.T("تعذر تحديث حالة الشيك.", "Could not update the check status.")),
                        UiText.T("خطأ", "Error"),
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                    return;
                }

                selectedRow.Status = targetStatus;
                await LoadChecksAsync();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    ex.Message,
                    UiText.T("خطأ", "Error"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            finally
            {
                if (loadingShown)
                    _loadingService.Hide();
            }
        }

        private async Task EditSelectedCheckAsync()
        {
            if (IsDenied(PermissionOperation.Edit)) return;
            try
            {
                if (ChecksGrid.SelectedItem is not CheckDashboardRow selectedRow)
                {
                    MessageBox.Show(
                        UiText.T("يجب تحديد شيك أولاً.", "You must select a check first."),
                        UiText.T("تنبيه", "Notice"),
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                    return;
                }

                using var scope = _scopeFactory.CreateScope();
                var checkService = scope.ServiceProvider.GetRequiredService<ICheckService>();

                var writeDtoResult = await checkService.GetWriteDtoByIdAsync(selectedRow.Id);
                if (!writeDtoResult.Success || writeDtoResult.Data == null)
                {
                    MessageBox.Show(
                        writeDtoResult.Message ?? UiText.T("تعذر تحميل الشيك.", "Could not load the check."),
                        UiText.T("خطأ", "Error"),
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                    return;
                }

                var dto = writeDtoResult.Data;
                var amountLocked = CheckService.IsAmountLocked(
                    dto.Status, dto.InvoiceId, dto.VoucherId, dto.StockDocumentId);
                var editWindow = new CheckEditWindow(dto, amountLocked)
                {
                    Owner = this
                };

                if (editWindow.ShowDialog() != true)
                    return;

                var updateResult = await checkService.UpdateDetailsAsync(editWindow.EditedCheck);
                if (!updateResult.Success)
                {
                    MessageBox.Show(
                        CheckHelpTexts.FromServiceMessage(
                            updateResult.Message,
                            UiText.T("تعذر تحديث بيانات الشيك.", "Could not update the check details.")),
                        UiText.T("خطأ", "Error"),
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                    return;
                }

                await LoadChecksAsync();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    ex.Message,
                    UiText.T("خطأ", "Error"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private async Task OpenSelectedSourceAsync()
        {
            if (ChecksGrid.SelectedItem is not CheckDashboardRow row)
            {
                MessageBox.Show(
                    UiText.T("يجب تحديد شيك أولاً.", "You must select a check first."),
                    UiText.T("تنبيه", "Notice"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            if (!row.CanOpenSource)
            {
                MessageBox.Show(
                    UiText.T("لا يوجد مصدر مرتبط بهذا الشيك.", "This check does not have a linked source document."),
                    UiText.T("تنبيه", "Notice"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            try
            {
                await _sourceDocumentNavigationService.OpenSourceDocument(row.SourceReferenceType, row.SourceReferenceId);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    ex.Message,
                    UiText.T("خطأ", "Error"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private async void OpenSourceBtn_Click(object sender, RoutedEventArgs e)
        {
            await OpenSelectedSourceAsync();
        }

        private async void OpenSourceMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is CheckDashboardRow row)
            {
                ChecksGrid.SelectedItem = row;
                await OpenSelectedSourceAsync();
            }
        }

        private async void EditCheckMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is CheckDashboardRow row)
            {
                ChecksGrid.SelectedItem = row;
                await EditSelectedCheckAsync();
            }
        }

        private async void MarkDepositedMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is CheckDashboardRow row)
            {
                ChecksGrid.SelectedItem = row;
                await ChangeCheckStatusAsync(CheckStatus.Deposited);
            }
        }

        private async void MarkClearedMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is CheckDashboardRow row)
            {
                ChecksGrid.SelectedItem = row;
                await ChangeCheckStatusAsync(CheckStatus.Cleared);
            }
        }

        private async void MarkBouncedMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is CheckDashboardRow row)
            {
                ChecksGrid.SelectedItem = row;
                await ChangeCheckStatusAsync(CheckStatus.Bounced);
            }
        }

        private async void MarkCancelledMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is CheckDashboardRow row)
            {
                ChecksGrid.SelectedItem = row;
                await ChangeCheckStatusAsync(CheckStatus.Cancelled);
            }
        }

        private async void ChecksGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            await OpenSelectedSourceAsync();
        }

        private async void RefreshBtn_Click(object sender, RoutedEventArgs e)
        {
            await LoadChecksAsync();
        }

        private void BackBtn_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
