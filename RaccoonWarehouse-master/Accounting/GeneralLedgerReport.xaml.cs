using RaccoonWarehouse.Application.Service.Accounting;
using RaccoonWarehouse.Application.Service.Settings;
using RaccoonWarehouse.Common.Loading;
using RaccoonWarehouse.Domain.Accounting.Accounts.DTOs;
using RaccoonWarehouse.Domain.Reports.Accounting.Filters;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Navigation;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using RaccoonWarehouse.Helpers.Reports;

namespace RaccoonWarehouse.Accounting
{
    public partial class GeneralLedgerReport : Window
    {
        private readonly IAccountingService _accountingService;
        private readonly IAccountingFeatureService _featureService;
        private readonly ILoadingService _loadingService;
        private readonly SourceDocumentNavigationService _sourceDocumentNavigationService;
        private int? _initialAccountId;

        public ObservableCollection<AccountReadDto> Accounts { get; } = new();
        public ObservableCollection<ChildAccountFilterItem> ChildAccounts { get; } = new();

        public GeneralLedgerReport(
            IAccountingService accountingService,
            IAccountingFeatureService featureService,
            ILoadingService loadingService,
            SourceDocumentNavigationService sourceDocumentNavigationService)
        {
            _accountingService = accountingService;
            _featureService = featureService;
            _loadingService = loadingService;
            _sourceDocumentNavigationService = sourceDocumentNavigationService;

            InitializeComponent();
            UiText.ApplyWindow(this);
            Loaded += GeneralLedgerReport_Loaded;
        }

        public void OpenForAccount(int accountId)
        {
            _initialAccountId = accountId;
        }

        private async void GeneralLedgerReport_Loaded(object sender, RoutedEventArgs e)
        {
            FitToAvailableWorkArea();
            FromDatePicker.SelectedDate = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
            ToDatePicker.SelectedDate = DateTime.Today;
            await LoadAccountsAsync();
            await TryGenerateForInitialAccountAsync();
        }

        private void FitToAvailableWorkArea()
        {
            var workArea = SystemParameters.WorkArea;

            Width = Math.Min(Width, workArea.Width);
            Height = Math.Min(Height, workArea.Height);
            Left = workArea.Left + Math.Max(0, (workArea.Width - Width) / 2);
            Top = workArea.Top + Math.Max(0, (workArea.Height - Height) / 2);
        }

        private async Task LoadAccountsAsync()
        {
            _loadingService.Show();
            try
            {
            var result = await _accountingService.GetAccountsAsync(activeOnly: true);
            if (!result.Success)
            {
                MessageBox.Show(result.Message ?? UiText.T("فشل تحميل الحسابات.", "Failed to load accounts."));
                return;
            }

            Accounts.Clear();
            foreach (var account in result.Data.Where(x => x.IsActive).OrderBy(x => x.Code))
                Accounts.Add(account);
            }
            finally
            {
                _loadingService.Hide();
            }
        }

        private async void GenerateBtn_Click(object sender, RoutedEventArgs e)
        {
            await LoadLedgerAsync();
        }

        private async Task TryGenerateForInitialAccountAsync()
        {
            if (!_initialAccountId.HasValue)
                return;

            AccountComboBox.SelectedValue = _initialAccountId.Value;
            _initialAccountId = null;
            await LoadLedgerAsync();
        }

        private void AccountComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            ChildAccounts.Clear();

            if (AccountComboBox.SelectedValue is not int selectedAccountId)
            {
                ChildAccountFilterBorder.Visibility = Visibility.Collapsed;
                return;
            }

            foreach (var account in Accounts
                .Where(x => x.ParentAccountId == selectedAccountId)
                .OrderBy(x => x.Code))
            {
                ChildAccounts.Add(new ChildAccountFilterItem(account));
            }

            ChildAccountFilterBorder.Visibility = ChildAccounts.Count > 0
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        private async Task LoadLedgerAsync()
        {
            try
            {
                if (!await _featureService.IsEnabledAsync())
                {
                MessageBox.Show(UiText.T("نظام المحاسبة متوقف حالياً.", "The accounting system is currently disabled."));
                    Close();
                    return;
                }

                if (FromDatePicker.SelectedDate == null || ToDatePicker.SelectedDate == null)
                {
                MessageBox.Show(UiText.T("يرجى اختيار الفترة.", "Please choose the period."));
                    return;
                }

                _loadingService.Show();
                await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
                var accountId = AccountComboBox.SelectedValue is int selectedAccountId ? selectedAccountId : (int?)null;
                var selectedChildAccountIds = ChildAccounts
                    .Where(x => x.IsSelected)
                    .Select(x => x.Account.Id)
                    .ToList();

                if (ChildAccounts.Count > 0 && selectedChildAccountIds.Count == 0)
                {
                    MessageBox.Show(UiText.T("يرجى اختيار حساب فرعي واحد على الأقل.", "Please select at least one child account."));
                    return;
                }

                var allChildAccountsSelected = ChildAccounts.Count == 0 ||
                    selectedChildAccountIds.Count == ChildAccounts.Count;
                var result = await _accountingService.GetGeneralLedgerAsync(new GeneralLedgerFilterDto
                {
                    From = FromDatePicker.SelectedDate.Value.Date,
                    To = ToDatePicker.SelectedDate.Value.Date.AddDays(1).AddTicks(-1),
                    AccountId = accountId,
                    AccountIds = allChildAccountsSelected ? new List<int>() : selectedChildAccountIds
                });

                if (!result.Success)
                {
                MessageBox.Show(result.Message ?? UiText.T("فشل تحميل دفتر الأستاذ.", "Failed to load the general ledger."));
                    return;
                }

                var ledger = result.Data.FirstOrDefault();
                HeaderText.Text = ledger == null
                    ? UiText.T("لا توجد حركة ضمن الفترة المحددة.", "There are no entries in the selected period.")
                    : $"{ledger.AccountCode} - {ledger.AccountName}";
                OpeningText.Text = ledger?.OpeningBalance.ToString("N3", CultureInfo.GetCultureInfo("en-US")) ?? "0.000";
                ClosingText.Text = ledger?.ClosingBalance.ToString("N3", CultureInfo.GetCultureInfo("en-US")) ?? "0.000";
                LedgerGrid.ItemsSource = ledger?.Rows;
                LedgerGrid.UpdateLayout();
                await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
                await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"{UiText.T("حدث خطأ أثناء تحميل دفتر الأستاذ", "An error occurred while loading the general ledger")}: {ex.Message}");
            }
            finally
            {
                _loadingService.Hide();
            }
        }

        private void BackBtn_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void ExportBtn_Click(object sender, RoutedEventArgs e)
            => AccountingReportExporter.Run(sender, BuildReport, this);

        private ReportData BuildReport()
        {
            var report = new ReportData { Title = "دفتر الأستاذ", FileName = "GeneralLedger" }
                .AddInfo("الحساب", AccountComboBox.Text)
                .AddInfo("من تاريخ", FromDatePicker.SelectedDate?.ToString("dd/MM/yyyy"))
                .AddInfo("إلى تاريخ", ToDatePicker.SelectedDate?.ToString("dd/MM/yyyy"))
                .AddInfo("الرصيد الافتتاحي", OpeningText.Text)
                .AddInfo("الرصيد الختامي", ClosingText.Text);
            report.Sections.Add(AccountingReportExporter.FromDataGrid(LedgerGrid));
            return report;
        }

        private void LedgerGrid_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (ItemsControl.ContainerFromElement(LedgerGrid, e.OriginalSource as DependencyObject) is DataGridRow row)
            {
                LedgerGrid.SelectedItem = row.Item;
                row.Focus();
                return;
            }

            LedgerGrid.SelectedItem = null;
        }

        private async void LedgerGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (LedgerGrid.SelectedItem is not Domain.Reports.Accounting.Dtos.GeneralLedgerRowDto row)
                return;

            if (string.IsNullOrWhiteSpace(row.ReferenceType) || !row.ReferenceId.HasValue)
                return;

            try
            {
                await _sourceDocumentNavigationService.OpenSourceDocument(row.ReferenceType, row.ReferenceId);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message);
            }
        }

        private void OpenOriginalEntry_Click(object sender, RoutedEventArgs e)
        {
            if (LedgerGrid.SelectedItem is not Domain.Reports.Accounting.Dtos.GeneralLedgerRowDto row)
            {
                return;
            }

            LedgerGrid.SelectedItem = row;

            if (!row.JournalEntryId.HasValue)
            {
                MessageBox.Show(
                    UiText.T("لا يوجد قيد أصلي مرتبط بهذا الصف.", "This row has no linked original journal entry."),
                    UiText.T("تنبيه", "Notice"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            try
            {
                var journalEntriesBrowser = new JournalEntriesBrowser(
                    _accountingService,
                    _featureService,
                    _loadingService,
                    _sourceDocumentNavigationService);
                journalEntriesBrowser.OpenForEntry(row.JournalEntryId.Value);
                journalEntriesBrowser.Owner = this;
                journalEntriesBrowser.Show();
                journalEntriesBrowser.Activate();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    ex.Message,
                    UiText.T("تعذر فتح القيد الأصلي", "Could not open the original journal entry"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        public sealed class ChildAccountFilterItem : INotifyPropertyChanged
        {
            private bool _isSelected = true;

            public ChildAccountFilterItem(AccountReadDto account)
            {
                Account = account;
            }

            public AccountReadDto Account { get; }
            public bool IsSelected
            {
                get => _isSelected;
                set
                {
                    if (_isSelected == value)
                        return;

                    _isSelected = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
                }
            }

            public string DisplayName => $"{Account.Code} - {Account.Name}";

            public event PropertyChangedEventHandler? PropertyChanged;
        }
    }
}
