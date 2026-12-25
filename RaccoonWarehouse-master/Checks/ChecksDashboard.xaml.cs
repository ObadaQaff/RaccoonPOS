using RaccoonWarehouse.Application.Service.Accounting;
using RaccoonWarehouse.Application.Service.Checks;
using RaccoonWarehouse.Application.Service.Notifications;
using RaccoonWarehouse.Domain.Checks.DTOs;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.Notifications;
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

        private sealed class DueCard
        {
            public string Key { get; init; } = string.Empty;
            public string Title { get; init; } = string.Empty;
            public int Count { get; init; }
            public string IssuedText { get; init; } = string.Empty;
            public string ReceivedText { get; init; } = string.Empty;
            public string Accent { get; init; } = "#087BA8";
            public bool IsSelected { get; init; }
        }

        private sealed class CheckDashboardRow
            : INotifyPropertyChanged
        {
            private readonly CheckReadDto _check;

            public CheckDashboardRow(CheckReadDto check, IReadOnlyDictionary<int, string> userNames, IReadOnlySet<int> supplierIds)
            {
                _check = check;

                if (check.OpeningDirection.HasValue && check.OpeningPartyUserId is int openingPartyId)
                    // The party of an opening check can be any registered party on either side.
                    SetParty(openingPartyId, supplierIds.Contains(openingPartyId) ? "supplier" : "customer", userNames);
                else if (check.Invoice?.CustomerId is int invoiceCustomerId)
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

            public bool IsIssued => CheckWorkflow.IsIssued(
                _check.OpeningDirection, _check.Invoice?.InvoiceType, _check.Voucher?.VoucherType, _check.StockDocument?.Type);
            public string DirectionKey => IsIssued ? "issued" : "received";
            public string DirectionText => IsIssued ? UiText.T("صادر", "Issued") : UiText.T("وارد", "Received");

            public CheckDueGroup DueGroup => CheckReminderRules.IsFollowedUp(_check.Invoice?.InvoiceType, _check.Invoice?.Status)
                ? CheckReminderRules.GetDueGroup(Status, DueDate, DateTime.Today)
                : CheckDueGroup.None;
            public string DueKey => DueGroup.ToString();
            public string RemainingText => DueGroup switch
            {
                CheckDueGroup.None => "-",
                CheckDueGroup.UnderCollection => UiText.T("تحت التحصيل", "Under collection"),
                CheckDueGroup.Today => UiText.T("اليوم", "Today"),
                CheckDueGroup.Overdue => UiText.T("متأخر ", "Late ") + CheckHelpTexts.Days((DateTime.Today - DueDate.Date).Days),
                _ => UiText.T("بعد ", "In ") + CheckHelpTexts.Days((DueDate.Date - DateTime.Today).Days)
            };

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

            public string SourceTypeKey => _check.OpeningDirection.HasValue ? "opening"
                : _check.InvoiceId.HasValue ? "invoice"
                : _check.VoucherId.HasValue ? "voucher"
                : _check.StockDocumentId.HasValue ? "stock"
                : "none";
            public string SourceTypeText => SourceTypeKey switch
            {
                "opening" => UiText.T("أول المدة", "Opening"),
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
                    OnPropertyChanged(nameof(DueKey));
                    OnPropertyChanged(nameof(RemainingText));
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
        private string _dueCardKey = "all";
        private HashSet<int>? _onlyCheckIds;

        /// <summary>Raised after a check is edited or changes status, so the reminders badge can refresh.</summary>
        public static event EventHandler? ChecksChanged;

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

            DirectionFilter.ItemsSource = new[]
            {
                new FilterOption { Key = "all", Display = UiText.T("الكل", "All") },
                new FilterOption { Key = "issued", Display = UiText.T("صادر", "Issued") },
                new FilterOption { Key = "received", Display = UiText.T("وارد", "Received") }
            };
            DirectionFilter.SelectedIndex = 0;

            SourceFilter.ItemsSource = new[]
            {
                new FilterOption { Key = "all", Display = UiText.T("الكل", "All") },
                new FilterOption { Key = "invoice", Display = UiText.T("فواتير", "Invoices") },
                new FilterOption { Key = "voucher", Display = UiText.T("سندات", "Vouchers") },
                new FilterOption { Key = "stock", Display = UiText.T("سندات إدخال", "Stock-in") },
                new FilterOption { Key = "opening", Display = UiText.T("أول المدة", "Opening") },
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
            // Untracked read: a status change is saved through another scope, so a tracked query on this
            // window's long-lived context would keep returning the old values.
            var result = await _checkService.GetAllWithAdvancedIncludeAsync(
                query => query.Include(x => x.Invoice).Include(x => x.Voucher).Include(x => x.StockDocument));
            if (!result.Success || result.Data == null)
            {
                MessageBox.Show(
                    result.Message ?? UiText.T("تعذر تحميل الشيكات.", "Could not load checks."),
                    UiText.T("خطأ", "Error"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                return;
            }

            // One query for names and roles (the party kind of an opening check comes from the role).
            var users = await _db.Set<User>()
                .AsNoTracking()
                .Select(x => new { x.Id, x.Name, x.Role })
                .ToListAsync();
            var userNames = users.ToDictionary(x => x.Id, x => x.Name);
            var supplierIds = users
                .Where(x => x.Role == UserRole.Supplier || x.Role == UserRole.PharmaceuticalWarehouse)
                .Select(x => x.Id)
                .ToHashSet();

            _checks.Clear();
            _checks.AddRange(result.Data
                .Select(x => new CheckDashboardRow(x, userNames, supplierIds))
                // Open checks first, nearest due date on top; closed checks after them, newest first.
                .OrderBy(x => x.DueGroup == CheckDueGroup.None)
                .ThenBy(x => x.DueGroup == CheckDueGroup.None ? -x.DueDate.Ticks : x.DueDate.Ticks)
                .ThenByDescending(x => x.Id));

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
            PartyNameColumn.Header = UiText.T("الجهة", "Party");
            DirectionColumn.Header = UiText.T("الاتجاه", "Direction");
            RemainingColumn.Header = UiText.T("المتبقي", "Remaining");
        }

        private bool FilterChecks(object item)
        {
            if (item is not CheckDashboardRow row)
                return false;

            if (_onlyCheckIds != null && !_onlyCheckIds.Contains(row.Id))
                return false;

            if (_dueCardKey != "all" && row.DueKey != _dueCardKey)
                return false;

            if (DirectionFilter.SelectedItem is FilterOption directionFilter && directionFilter.Key != "all"
                && row.DirectionKey != directionFilter.Key)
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
            var visible = _checksView?.Cast<CheckDashboardRow>().ToList() ?? new List<CheckDashboardRow>();
            var issued = visible.Where(x => x.IsIssued).Sum(x => x.Amount);
            var received = visible.Where(x => !x.IsIssued).Sum(x => x.Amount);
            ResultsText.Text = UiText.T(
                $"المعروض: {visible.Count} من {_checks.Count} | صادر: {issued:N3} | وارد: {received:N3}",
                $"Showing {visible.Count} of {_checks.Count} | Issued: {issued:N3} | Received: {received:N3}");
            RefreshDueCards();
            UpdateActionButtons();
        }

        private void RefreshDueCards()
        {
            DueCard Card(string key, string title, string accent, Func<CheckDashboardRow, bool> matches)
            {
                var rows = _checks.Where(matches).ToList();
                return new DueCard
                {
                    Key = key,
                    Title = title,
                    Accent = accent,
                    Count = rows.Count,
                    IssuedText = UiText.T("صادر: ", "Issued: ") + rows.Where(x => x.IsIssued).Sum(x => x.Amount).ToString("N3"),
                    ReceivedText = UiText.T("وارد: ", "Received: ") + rows.Where(x => !x.IsIssued).Sum(x => x.Amount).ToString("N3"),
                    IsSelected = _onlyCheckIds == null && _dueCardKey == key
                };
            }

            DueCards.ItemsSource = new[]
            {
                Card(nameof(CheckDueGroup.Overdue), UiText.T("متأخرة", "Overdue"), "#B32424", x => x.DueGroup == CheckDueGroup.Overdue),
                Card(nameof(CheckDueGroup.Today), UiText.T("تستحق اليوم", "Due today"), "#C18D00", x => x.DueGroup == CheckDueGroup.Today),
                Card(nameof(CheckDueGroup.Next7Days), UiText.T("خلال 7 أيام", "Next 7 days"), "#087BA8", x => x.DueGroup == CheckDueGroup.Next7Days),
                Card(nameof(CheckDueGroup.UnderCollection), UiText.T("تحت التحصيل", "Under collection"), "#5B2BE0", x => x.DueGroup == CheckDueGroup.UnderCollection),
                Card("all", UiText.T("كل المفتوحة (عرض الكل)", "All open (show all)"), "#087E72", x => x.DueGroup != CheckDueGroup.None)
            };
        }

        private void DueCard_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is not DueCard card)
                return;

            _onlyCheckIds = null;
            _dueCardKey = card.Key;
            FilterChanged(sender, e);
        }

        /// <summary>Shows only the checks a reminder is about. Any card returns to the normal list.</summary>
        public void ShowOnly(IReadOnlyCollection<int> checkIds)
        {
            _onlyCheckIds = new HashSet<int>(checkIds);
            _dueCardKey = "all";
            _checksView?.Refresh();
            UpdateCounters();
        }

        private void ChecksGrid_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateActionButtons();

        private void UpdateActionButtons()
        {
            var row = ChecksGrid.SelectedItem as CheckDashboardRow;
            bool Allowed(CheckStatus target) => row != null
                && CheckWorkflow.Validate(row.IsIssued, row.Status, target) == CheckRuleError.None;

            DepositBtn.IsEnabled = Allowed(CheckStatus.Deposited);
            ClearBtn.IsEnabled = Allowed(CheckStatus.Cleared);
            BounceBtn.IsEnabled = Allowed(CheckStatus.Bounced);
            CancelCheckBtn.IsEnabled = Allowed(CheckStatus.Cancelled);
            EditBtn.IsEnabled = row != null;
            OpenSourceBtn.IsEnabled = row?.CanOpenSource == true;
        }

        private async void DepositBtn_Click(object sender, RoutedEventArgs e) => await ChangeCheckStatusAsync(CheckStatus.Deposited);
        private async void ClearBtn_Click(object sender, RoutedEventArgs e) => await ChangeCheckStatusAsync(CheckStatus.Cleared);
        private async void BounceBtn_Click(object sender, RoutedEventArgs e) => await ChangeCheckStatusAsync(CheckStatus.Bounced);
        private async void CancelCheckBtn_Click(object sender, RoutedEventArgs e) => await ChangeCheckStatusAsync(CheckStatus.Cancelled);
        private async void EditBtn_Click(object sender, RoutedEventArgs e) => await EditSelectedCheckAsync();
        private async void AddOpeningCheckBtn_Click(object sender, RoutedEventArgs e) => await AddOpeningCheckAsync();

        /// <summary>Enters a check that existed before the system was started (no invoice or voucher).</summary>
        private async Task AddOpeningCheckAsync()
        {
            if (IsDenied(PermissionOperation.Create)) return;
            var loadingShown = false;
            try
            {
                var parties = await _db.Set<User>()
                    .AsNoTracking()
                    // No role condition: any registered party can be chosen, as in the receipt and payment vouchers.
                    .OrderBy(x => x.Name)
                    .Select(x => new OpeningCheckParty(x.Id, x.Name, x.Role == UserRole.Supplier))
                    .ToListAsync();

                var window = new OpeningCheckWindow(parties)
                {
                    Owner = this
                };

                // The window saves through this handler while it is still open. On a refusal the
                // loading indicator is hidden first, then the window shows the returned text over
                // itself and stays open with the entered values.
                window.SaveHandler = async request =>
                {
                    _loadingService.Show();
                    try
                    {
                        using var scope = _scopeFactory.CreateScope();
                        var checkService = scope.ServiceProvider.GetRequiredService<ICheckService>();
                        var result = await checkService.CreateOpeningAsync(request);
                        return result.Success
                            ? null
                            : CheckHelpTexts.FromServiceMessage(
                                result.Message,
                                UiText.T("تعذر حفظ شيك أول المدة.", "Could not save the opening check."));
                    }
                    catch (Exception ex)
                    {
                        return ex.Message;
                    }
                    finally
                    {
                        _loadingService.Hide();
                    }
                };

                if (window.ShowDialog() != true)
                    return;

                _loadingService.Show();
                loadingShown = true;

                await LoadChecksAsync();
                ChecksChanged?.Invoke(this, EventArgs.Empty);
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

        private void ApplyHelpTexts()
        {
            SearchLabel.Text = UiText.T("بحث", "Search");
            StatusFilterLabel.Text = UiText.T("الحالة", "Status");
            DirectionFilterLabel.Text = UiText.T("الاتجاه", "Direction");
            AddOpeningCheckBtn.Content = UiText.T("شيك أول المدة", "Opening check");
            DepositBtn.Content = UiText.T("إيداع", "Deposit");
            ClearBtn.Content = UiText.T("تصفية", "Clear");
            BounceBtn.Content = UiText.T("راجع", "Bounced");
            CancelCheckBtn.Content = UiText.T("إلغاء الشيك", "Cancel check");
            EditBtn.Content = UiText.T("تعديل", "Edit");
            OpenSourceBtn.Content = UiText.T("فتح المصدر", "Open source");
            RefreshBtn.Content = UiText.T("تحديث", "Refresh");
            BackBtn.Content = UiText.T("عودة", "Back");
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

                // Whoever marks the check as bounced already knows: stored as read, so it is not shown to them.
                if (targetStatus == CheckStatus.Bounced)
                    await ((App)System.Windows.Application.Current).ServiceProvider.GetRequiredService<IUserNotificationService>().AddOwnAsync(
                        NotificationCategories.Checks, "CheckBounced",
                        DocumentNotificationService.BouncedTitle(preview.CheckNumber, preview.BankName, preview.Amount),
                        selectedRow.Id, DocumentNotificationService.BouncedKey(selectedRow.Id), isRead: true);

                selectedRow.Status = targetStatus;
                await LoadChecksAsync();
                ChecksChanged?.Invoke(this, EventArgs.Empty);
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
                    dto.Status, dto.InvoiceId, dto.VoucherId, dto.StockDocumentId, dto.OpeningDirection.HasValue);
                var editWindow = new CheckEditWindow(dto, amountLocked)
                {
                    Owner = this
                };

                // The window saves through this handler while it is still open, so a refusal is
                // shown over the edit window and the edited values stay. Each attempt uses its own
                // scope, so a refused attempt leaves nothing tracked for the next one.
                editWindow.SaveHandler = async editedCheck =>
                {
                    try
                    {
                        using var saveScope = _scopeFactory.CreateScope();
                        var saveService = saveScope.ServiceProvider.GetRequiredService<ICheckService>();
                        var updateResult = await saveService.UpdateDetailsAsync(editedCheck);
                        return updateResult.Success
                            ? null
                            : CheckHelpTexts.FromServiceMessage(
                                updateResult.Message,
                                UiText.T("تعذر تحديث بيانات الشيك.", "Could not update the check details."));
                    }
                    catch (Exception ex)
                    {
                        return ex.Message;
                    }
                };

                if (editWindow.ShowDialog() != true)
                    return;

                await LoadChecksAsync();
                ChecksChanged?.Invoke(this, EventArgs.Empty);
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
