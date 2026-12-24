using RaccoonWarehouse.Application.Service.Accounting;
using RaccoonWarehouse.Application.Service.Checks;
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
        private readonly ICheckReminderService _checkReminders;
        private readonly SemaphoreSlim _mappingLoadGate = new(1, 1);
        private bool _isInitializing;
        private bool _hideEnableOption;
        public ObservableCollection<MappingEditorRow> MappingRows { get; } = new();

        public AccountingFeatureSettingsWindow(IAccountingService accountingService, IAccountingFeatureService featureService,
            IAccountingPostingMappingService mappingService, ILoadingService loadingService, ICheckReminderService checkReminders)
        {
            _accountingService = accountingService;
            _featureService = featureService;
            _mappingService = mappingService;
            _loadingService = loadingService;
            _checkReminders = checkReminders;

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
            HeaderSubtitleText.Text = UiText.T("تاريخ قفل الترحيل، تذكير الشيكات، وربط الحسابات المستخدمة في الترحيل التلقائي.",
                "Posting lock date, check reminders and the accounts used for automatic posting.");
        }

        private async void AccountingFeatureSettingsWindow_Loaded(object sender, RoutedEventArgs e)
        {
            _isInitializing = true;
            SaveButton.IsEnabled = false; // nothing to save until the settings are loaded
            try
            {
                EnabledCheckBox.IsChecked = await _featureService.IsEnabledAsync();
                PostingLockDatePicker.SelectedDate = await _accountingService.GetPostingLockDateAsync();
                ShowCheckReminderSettings(await _checkReminders.GetSettingsAsync());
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

        private void ShowCheckReminderSettings(CheckReminderSettings settings)
        {
            CheckRemindersCheckBox.Content = UiText.T("تذكير الشيكات", "Check reminders");
            IssuedDaysLabel.Text = UiText.T("الشيكات الصادرة", "Issued checks");
            ReceivedDaysLabel.Text = UiText.T("الشيكات الواردة", "Received checks");
            LateDepositDaysLabel.Text = UiText.T("مودع ولم يُصفَّ", "Deposited, not cleared");
            ReminderTimeLabel.Text = UiText.T("وقت ظهور التنبيه", "Notification time");

            var beforeDue = Enumerable.Range(0, 15).Concat(new[] { 21, 30 }).ToArray();
            string BeforeText(int days) => days == 0
                ? UiText.T("من يوم الاستحقاق", "From the due date")
                : UiText.T("قبل ", "Before ") + CheckHelpTexts.Days(days);
            string AfterText(int days) => UiText.T("بعد ", "After ") + CheckHelpTexts.Days(days);

            CheckRemindersCheckBox.IsChecked = settings.Enabled;
            FillDays(IssuedDaysComboBox, beforeDue, settings.IssuedDays, BeforeText);
            FillDays(ReceivedDaysComboBox, beforeDue, settings.ReceivedDays, BeforeText);
            FillDays(LateDepositDaysComboBox, Enumerable.Range(1, 15).Concat(new[] { 21, 30 }), settings.LateDepositDays, AfterText);

            var times = new List<TimeOption> { new(null, UiText.T("فور الدخول للبرنامج", "Right after sign-in")) };
            times.AddRange(Enumerable.Range(0, 48).Select(i => TimeSpan.FromMinutes(i * 30))
                .Select(time => new TimeOption(time, DateTime.Today.Add(time).ToString("h:mm tt", System.Globalization.CultureInfo.InvariantCulture))));
            ReminderTimeComboBox.ItemsSource = times;
            ReminderTimeComboBox.SelectedItem = times.FirstOrDefault(x => x.Value == settings.ShowAt) ?? times[0];
        }

        private static void FillDays(System.Windows.Controls.ComboBox box, IEnumerable<int> choices, int selected, Func<int, string> text)
        {
            var options = choices.Append(selected).Distinct().OrderBy(x => x).Select(x => new DaysOption(x, text(x))).ToList();
            box.ItemsSource = options;
            box.SelectedItem = options.First(x => x.Value == selected);
        }

        private CheckReminderSettings ReadCheckReminderSettings() => new(
            CheckRemindersCheckBox.IsChecked == true,
            ((DaysOption)IssuedDaysComboBox.SelectedItem).Value,
            ((DaysOption)ReceivedDaysComboBox.SelectedItem).Value,
            ((DaysOption)LateDepositDaysComboBox.SelectedItem).Value,
            ((TimeOption)ReminderTimeComboBox.SelectedItem).Value);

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
                // "Automatic" is offered only where the system can decide by itself (insurance receipts).
                var automatic = new AccountChoice(AccountingPostingMappingService.AutomaticAccountId, selected?.Id == null
                    ? UiText.T("تلقائي حسب طريقة الدفع", "Automatic, by payment method")
                    : UiText.T("تلقائي حسب الإعداد العام", "Automatic, from the global defaults"));
                var mappings = await _mappingService.GetMappingsAsync(selected?.Id);
                MappingRows.Clear();
                foreach (var mapping in mappings)
                    MappingRows.Add(new MappingEditorRow(mapping, mapping.AllowsAutomatic ? accounts.Prepend(automatic) : accounts));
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

                await _checkReminders.SaveSettingsAsync(ReadCheckReminderSettings());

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
        public sealed record DaysOption(int Value, string Name);
        public sealed record TimeOption(TimeSpan? Value, string Name);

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
                SelectedAccountId = source.AccountId ?? (source.AllowsAutomatic ? (int?)AccountingPostingMappingService.AutomaticAccountId : null);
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
