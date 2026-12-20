using RaccoonWarehouse.Application.Service.Delegates;
using RaccoonWarehouse.Application.Service.Settings;
using RaccoonWarehouse.Common.Loading;
using RaccoonWarehouse.Domain.Delegates.DTOs;
using RaccoonWarehouse.Helpers.Localization;
using System.Globalization;
using System.Windows;

using RaccoonWarehouse.Helpers;
namespace RaccoonWarehouse.Delegates
{
    public partial class DelegateFeatureSettingsWindow : Window
    {
        private readonly IDelegateFeatureService _featureService;
        private readonly IDelegateDemoDataService _demoData;
        private readonly ILoadingService _loading;

        public DelegateFeatureSettingsWindow(IDelegateFeatureService featureService, IDelegateDemoDataService demoData, ILoadingService loading)
        {
            _featureService = featureService;
            _demoData = demoData;
            _loading = loading;

            InitializeComponent();
            UiText.ApplyWindow(this);
            Loaded += DelegateFeatureSettingsWindow_Loaded;
        }

        private async void DelegateFeatureSettingsWindow_Loaded(object sender, RoutedEventArgs e)
        {
            var s = await BusyGuard.RunAsync(this, () => _featureService.GetSettingsAsync());
            EnabledCheckBox.IsChecked = s.Enabled;
            AllowPreSaleCheckBox.IsChecked = s.AllowPreSale;
            AllowVanSaleCheckBox.IsChecked = s.AllowVanSale;
            ManualApprovalRadio.IsChecked = s.OrderApprovalMode == DelegateOrderApprovalMode.Manual;
            AutoApprovalRadio.IsChecked = s.OrderApprovalMode == DelegateOrderApprovalMode.AutoWithinLimits;
            DefaultDiscountTextBox.Text = s.DefaultMaxDiscountPercent.ToString("0.##", CultureInfo.InvariantCulture);
            DefaultCustodyTextBox.Text = s.DefaultCashCustodyLimit.ToString("0.##", CultureInfo.InvariantCulture);
            await RefreshDemoButtonsAsync();
        }

        private async Task RefreshDemoButtonsAsync()
        {
            bool hasDemo;
            try { hasDemo = await BusyGuard.RunAsync(this, () => _demoData.HasDemoDataAsync()); }
            catch { hasDemo = false; }
            AddDemoButton.Visibility = hasDemo ? Visibility.Collapsed : Visibility.Visible;
            DeleteDemoButton.Visibility = hasDemo ? Visibility.Visible : Visibility.Collapsed;
        }

        private async void AddDemo_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show(
                    UiText.T("سيُضاف 4 مناديب و6 عملاء بأسماء عادية مع طلبيات وتحصيلات وزيارات ورصيد سيارة. لا تُنشأ فواتير ولا سندات، ويمكنك حذفهم من هنا لاحقاً. هل تريد المتابعة؟",
                        "Sample delegates, customers, orders, collections, visits and van stock will be added. No invoices or vouchers are created. Continue?"),
                    UiText.T("بيانات تجريبية", "Sample data"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;
            await RunDemoAsync(() => _demoData.CreateAsync());
        }

        private async void DeleteDemo_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show(
                    UiText.T("سيُحذف كل ما أضافه زر البيانات التجريبية مع أي طلبيات أو تحصيلات أو زيارات سُجّلت على هؤلاء المناديب والعملاء، حتى لو عدّلتها. ما صدرت عليه فاتورة أو سند قبض يبقى كبيانات عادية. الحذف لا يمكن التراجع عنه. هل تريد المتابعة؟",
                        "All sample data will be deleted. Anything already invoiced or posted stays as normal data. This cannot be undone. Continue?"),
                    UiText.T("حذف البيانات التجريبية", "Delete sample data"), MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;
            await RunDemoAsync(() => _demoData.DeleteAsync());
        }

        private async Task RunDemoAsync(Func<Task<RaccoonWarehouse.Core.Common.Result<string>>> action)
        {
            AddDemoButton.IsEnabled = DeleteDemoButton.IsEnabled = false;
            try
            {
                // Runs off the UI thread so the window stays responsive; the loading window shows until it ends.
                RaccoonWarehouse.Core.Common.Result<string> result;
                _loading.Show();
                try { result = await Task.Run(action); }
                finally { _loading.Hide(); }
                MessageBox.Show(result.Message ?? "", UiText.T("بيانات تجريبية", "Sample data"), MessageBoxButton.OK,
                    result.Success ? MessageBoxImage.Information : MessageBoxImage.Warning);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, UiText.T("بيانات تجريبية", "Sample data"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                AddDemoButton.IsEnabled = DeleteDemoButton.IsEnabled = true;
                await RefreshDemoButtonsAsync();
            }
        }

        private async void Save_Click(object sender, RoutedEventArgs e)
        {
            if (!TryParse(DefaultDiscountTextBox.Text, out var discount) || !TryParse(DefaultCustodyTextBox.Text, out var custody))
            {
                MessageBox.Show(UiText.T("أدخل أرقاماً صحيحة في الحدود الافتراضية.", "Enter valid numbers for the default limits."));
                return;
            }

            var result = await BusyGuard.RunAsync(this, () => _featureService.SaveSettingsAsync(new DelegateSystemSettings
            {
                Enabled = EnabledCheckBox.IsChecked == true,
                AllowPreSale = AllowPreSaleCheckBox.IsChecked == true,
                AllowVanSale = AllowVanSaleCheckBox.IsChecked == true,
                OrderApprovalMode = AutoApprovalRadio.IsChecked == true ? DelegateOrderApprovalMode.AutoWithinLimits : DelegateOrderApprovalMode.Manual,
                DefaultMaxDiscountPercent = discount,
                DefaultCashCustodyLimit = custody
            }));

            if (!result.Success)
            {
                MessageBox.Show(result.Message ?? UiText.T("تعذر حفظ الإعدادات.", "Failed to save the settings."));
                return;
            }

            MessageBox.Show(result.Message ?? UiText.T("تم الحفظ.", "Saved."));
            DialogResult = true;
            Close();
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private static bool TryParse(string? text, out decimal value)
        {
            value = 0m;
            if (string.IsNullOrWhiteSpace(text)) return true;
            return decimal.TryParse(text.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out value)
                || decimal.TryParse(text.Trim(), NumberStyles.Number, CultureInfo.CurrentCulture, out value);
        }
    }
}
