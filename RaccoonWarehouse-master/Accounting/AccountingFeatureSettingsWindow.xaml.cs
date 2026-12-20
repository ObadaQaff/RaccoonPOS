using RaccoonWarehouse.Application.Service.Accounting;
using RaccoonWarehouse.Application.Service.Settings;
using RaccoonWarehouse.Common.Loading;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Domain.Accounting.Periods;
using RaccoonWarehouse.Domain.Accounting.Accounts.DTOs;
using System.Collections.ObjectModel;
using System.Windows;

namespace RaccoonWarehouse.Accounting
{
    public partial class AccountingFeatureSettingsWindow : Window
    {
        private readonly IAccountingService _accountingService;
        private readonly IAccountingFeatureService _featureService;
        private readonly IAccountingPostingMappingService _mappingService;
        private readonly ILoadingService _loadingService;
        private readonly SemaphoreSlim _mappingLoadGate = new(1, 1);
        private bool _isInitializing;
        private bool _hideEnableOption;
        public ObservableCollection<MappingEditorRow> MappingRows { get; } = new();

        public AccountingFeatureSettingsWindow(IAccountingService accountingService, IAccountingFeatureService featureService,
            IAccountingPostingMappingService mappingService, ILoadingService loadingService)
        {
            _accountingService = accountingService;
            _featureService = featureService;
            _mappingService = mappingService;
            _loadingService = loadingService;

            InitializeComponent();
            UiText.ApplyWindow(this);
            Loaded += AccountingFeatureSettingsWindow_Loaded;
            FiscalYearComboBox.SelectionChanged += FiscalYearComboBox_SelectionChanged;
        }

        // Opened from the accounting menu: settings only, no on/off switch
        // (that stays in the general settings page so accounting can be re-enabled).
        public void HideEnableOption()
        {
            _hideEnableOption = true;
            EnableCard.Visibility = Visibility.Collapsed;
            System.Windows.Controls.Grid.SetColumn(LockDateCard, 0);
            System.Windows.Controls.Grid.SetColumnSpan(LockDateCard, 2);
            LockDateCard.Margin = new Thickness(0);
            HeaderSubtitleText.Text = UiText.T("تاريخ قفل الترحيل وربط الحسابات المستخدمة في الترحيل التلقائي.",
                "Posting lock date and the accounts used for automatic posting.");
        }

        private async void AccountingFeatureSettingsWindow_Loaded(object sender, RoutedEventArgs e)
        {
            _isInitializing = true;
            SaveButton.IsEnabled = false; // nothing to save until the settings are loaded
            try
            {
                EnabledCheckBox.IsChecked = await _featureService.IsEnabledAsync();
                PostingLockDatePicker.SelectedDate = await _accountingService.GetPostingLockDateAsync();
                var fiscalYears = await _mappingService.GetFiscalYearsAsync();
                FiscalYearComboBox.ItemsSource = new[] { new FiscalYearOption(null, UiText.T("الإعداد العام", "Global defaults")) }
                    .Concat(fiscalYears.Select(year => new FiscalYearOption(year.Id, $"{year.Name} ({year.StartDate:yyyy-MM-dd})")))
                    .ToList();
                // Open on the global defaults: they apply to every posting date unless a year overrides them.
                FiscalYearComboBox.SelectedIndex = 0;
                await LoadMappingsAsync();
            }
            finally
            {
                _isInitializing = false;
                SaveButton.IsEnabled = true;
            }
        }

        private async void FiscalYearComboBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            if (IsLoaded && !_isInitializing)
                await LoadMappingsAsync();
        }

        private async Task LoadMappingsAsync()
        {
            MappingsLoadingOverlay.Visibility = Visibility.Visible;
            MappingsGrid.IsEnabled = false;
            FiscalYearComboBox.IsEnabled = false;
            SaveButton.IsEnabled = false; // saving mid-load shared the DbContext and could save partial mappings
            await _mappingLoadGate.WaitAsync();
            try
            {
                var selected = FiscalYearComboBox.SelectedItem as FiscalYearOption;
                var accountsResult = await _accountingService.GetAccountsAsync();
                var accounts = accountsResult.Data?.Where(x => x.IsActive && x.IsPosting)
                    .Select(x => new AccountChoice(x.Id, $"{x.Code} - {x.Name}"))
                    .ToList() ?? new List<AccountChoice>();
                var mappings = await _mappingService.GetMappingsAsync(selected?.Id);
                MappingRows.Clear();
                foreach (var mapping in mappings)
                    MappingRows.Add(new MappingEditorRow(mapping, accounts));
            }
            finally
            {
                _mappingLoadGate.Release();
                MappingsLoadingOverlay.Visibility = Visibility.Collapsed;
                MappingsGrid.IsEnabled = true;
                FiscalYearComboBox.IsEnabled = true;
                if (!_isInitializing)
                    SaveButton.IsEnabled = true;
            }
        }

        private async void Save_Click(object sender, RoutedEventArgs e)
        {
            if (!SaveButton.IsEnabled)
                return;

            SaveButton.IsEnabled = false;
            await _mappingLoadGate.WaitAsync(); // never overlaps a mappings load
            _loadingService.Show();
            try
            {
                if (!_hideEnableOption)
                {
                    var result = await _featureService.SetEnabledAsync(EnabledCheckBox.IsChecked == true);
                    if (!result.Success)
                    {
                        ShowSaveError(result.Message ?? UiText.T("تعذر حفظ إعدادات نظام المحاسبة.", "Failed to save accounting settings."));
                        return;
                    }
                }

                var lockDateResult = await _accountingService.SetPostingLockDateAsync(PostingLockDatePicker.SelectedDate);
                if (!lockDateResult.Success)
                {
                    ShowSaveError(lockDateResult.Message ?? UiText.T("تعذر حفظ تاريخ قفل الترحيل.", "Failed to save the posting lock date."));
                    return;
                }

                var selected = FiscalYearComboBox.SelectedItem as FiscalYearOption;
                var mappingResult = await _mappingService.SaveMappingsAsync(
                    selected?.Id,
                    MappingRows.Where(x => x.SelectedAccountId.HasValue)
                        .ToDictionary(x => x.Key, x => x.SelectedAccountId!.Value));
                if (!mappingResult.Success)
                {
                    ShowSaveError(mappingResult.Message ?? UiText.T("تعذر حفظ ربط العمليات.", "Failed to save operation mappings."));
                    return;
                }

                _loadingService.Hide();
                MessageBox.Show(this,
                    UiText.T("تم حفظ إعدادات المحاسبة بنجاح.", "Accounting settings were saved successfully."),
                    UiText.T("إعدادات المحاسبة", "Accounting settings"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                Close();
            }
            catch (Exception ex)
            {
                ShowSaveError($"{UiText.T("تعذر حفظ الإعدادات", "Failed to save the settings")}: {ex.Message}");
            }
            finally
            {
                _loadingService.Hide(); // safe to call twice
                _mappingLoadGate.Release();
                SaveButton.IsEnabled = true;
            }
        }

        // Hide the loading window first, then show the problem.
        private void ShowSaveError(string message)
        {
            _loadingService.Hide();
            MessageBox.Show(this, message, UiText.T("إعدادات المحاسبة", "Accounting settings"),
                MessageBoxButton.OK, MessageBoxImage.Error);
        }

        public sealed record FiscalYearOption(int? Id, string Name);
        public sealed record AccountChoice(int Id, string DisplayName);

        public sealed class MappingEditorRow
        {
            public string Key { get; }
            public string DisplayName => UiText.T(ArabicName, EnglishName);
            public string ArabicName { get; }
            public string EnglishName { get; }
            public string Area { get; }
            public string Description { get; }
            public ObservableCollection<AccountChoice> Accounts { get; }
            public int? SelectedAccountId { get; set; }

            public MappingEditorRow(AccountingPostingMappingRow source, IEnumerable<AccountChoice> accounts)
            {
                Key = source.Key;
                ArabicName = source.ArabicName;
                EnglishName = source.EnglishName;
                Area = source.Area;
                Description = source.Description;
                Accounts = new ObservableCollection<AccountChoice>(accounts);
                SelectedAccountId = source.AccountId;
            }
        }

        private void ClearPostingLockDate_Click(object sender, RoutedEventArgs e)
        {
            PostingLockDatePicker.SelectedDate = null;
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
