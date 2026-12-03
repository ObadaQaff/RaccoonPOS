using RaccoonWarehouse.Application.Service.Settings;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Application.Service.Stocks;
using RaccoonWarehouse.Common.Loading;
using System.Windows;
using System.Windows.Controls;

namespace RaccoonWarehouse.Settings;

public partial class InventoryCostingSettingsWindow : Window
{
    private readonly IInventoryCostingSettingsService _settingsService;
    private readonly IStockService _stockService;
    private readonly ILoadingService _loadingService;
    private readonly App _app;
    private InventoryCostingMethod _currentMethod;
    private bool _currentLegacyClearanceMode;
    private bool _isSaving;

    public InventoryCostingSettingsWindow(
        IInventoryCostingSettingsService settingsService,
        IStockService stockService,
        ILoadingService loadingService)
    {
        
        InitializeComponent();
        _settingsService = settingsService;
        _stockService = stockService;
        _loadingService = loadingService;
        _app = (App)System.Windows.Application.Current;
        Loaded += InventoryCostingSettingsWindow_Loaded;
        Closing += InventoryCostingSettingsWindow_Closing;
    }

    private async void InventoryCostingSettingsWindow_Loaded(object sender, RoutedEventArgs e)
    {
        ApplyWindowTexts();

        _currentMethod = await _settingsService.GetCurrentMethodAsync();
        _currentLegacyClearanceMode = await _settingsService.GetLegacyClearanceModeAsync();
        MethodComboBox.ItemsSource = new[]
        {
            new CostingOption(InventoryCostingMethod.WeightedAverage, "Weighted average", "المتوسط المرجح"),
            new CostingOption(InventoryCostingMethod.FIFO, "FIFO", "الوارد أولاً يصرف أولاً"),
            new CostingOption(InventoryCostingMethod.FEFO, "FEFO", "الأقرب انتهاءً يصرف أولاً")
        };
        MethodComboBox.DisplayMemberPath = _app.IsEnglish
            ? nameof(CostingOption.EnglishTitle)
            : nameof(CostingOption.ArabicTitle);
        MethodComboBox.SelectedValuePath = nameof(CostingOption.Value);
        MethodComboBox.SelectedValue = _currentMethod;
        LegacyClearanceCheckBox.IsChecked = _currentLegacyClearanceMode;
        SaveButton.IsEnabled = false;
    }

    private void ApplyWindowTexts()
    {
        if (_app.IsEnglish)
        {
            Title = "Inventory Costing";
            TitleTextBlock.Text = "Inventory Costing";
            DescriptionTextBlock.Text = "Choose the costing method used for future inventory issues and cost of goods sold.";
            MethodLabelTextBlock.Text = "Costing method";
            WarningTextBlock.Text = "Changing this setting does not recalculate historical invoices or transactions.";
            LegacyClearanceCheckBox.Content = "Legacy stock clearance mode (temporarily allow expired lots)";
            LegacyClearanceDescriptionTextBlock.Text = "Enable only while clearing historical stock entered from the old system. Turn it off afterward to restore expiry blocking.";
            SaveButton.Content = "Save";
            CancelButton.Content = "Cancel";
            return;
        }

        Title = "طريقة تقييم المخزون";
        TitleTextBlock.Text = "طريقة تقييم المخزون";
        DescriptionTextBlock.Text = "اختر طريقة احتساب تكلفة الصرف المستقبلي وتكلفة البضاعة المباعة.";
        MethodLabelTextBlock.Text = "طريقة التقييم";
        WarningTextBlock.Text = "تغيير هذا الإعداد لا يعيد احتساب الفواتير أو الحركات التاريخية.";
        LegacyClearanceCheckBox.Content = "وضع تصفية المخزون التاريخي (السماح مؤقتًا باللوتات المنتهية)";
        LegacyClearanceDescriptionTextBlock.Text = "فعّله فقط أثناء تصفية المخزون القديم المدخل من النظام السابق، ثم أوقفه لإرجاع منع بيع المنتهي.";
        SaveButton.Content = "حفظ";
        CancelButton.Content = "إلغاء";
    }

    private void MethodComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded)
            return;

        UpdateSaveState();
    }

    private void LegacyClearanceCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (IsLoaded)
            UpdateSaveState();
    }

    private void UpdateSaveState()
    {
        SaveButton.IsEnabled = MethodComboBox.SelectedValue is InventoryCostingMethod selectedMethod
            && (selectedMethod != _currentMethod || LegacyClearanceCheckBox.IsChecked != _currentLegacyClearanceMode);
    }

    private async void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isSaving || MethodComboBox.SelectedValue is not InventoryCostingMethod selectedMethod)
            return;

        _isSaving = true;
        SetBusyState(true);
        _loadingService.Show();
        _loadingService.UpdateProgress(
            10,
            _app.IsEnglish ? "Saving inventory settings..." : "جاري حفظ إعدادات المخزون...",
            _app.IsEnglish ? "Please wait while stock quantities are recalculated." : "يرجى الانتظار حتى تتم إعادة حساب كميات المخزون.");

        try
        {
            await Task.Yield();
            var result = await _settingsService.SetCurrentMethodAsync(selectedMethod);
            if (!result.Success)
                throw new InvalidOperationException(result.Message);

            _loadingService.UpdateProgress(
                25,
                _app.IsEnglish ? "Updating expired-stock setting..." : "جاري تحديث إعداد الأصناف المنتهية...",
                _app.IsEnglish ? "The setting is saved; stock summaries are being rebuilt." : "تم حفظ الإعداد، وجاري إعادة بناء ملخصات المخزون.");
            var clearanceResult = await _settingsService.SetLegacyClearanceModeAsync(LegacyClearanceCheckBox.IsChecked == true);
            if (!clearanceResult.Success)
                throw new InvalidOperationException(clearanceResult.Message);

            _loadingService.UpdateProgress(
                40,
                _app.IsEnglish ? "Recalculating stock quantities..." : "جاري إعادة حساب كميات المخزون...",
                _app.IsEnglish ? "This may take a while for a large database." : "قد تستغرق العملية وقتًا إذا كانت قاعدة البيانات كبيرة.");
            await _stockService.RefreshAllStockSummariesAsync();
            RaccoonWarehouse.Invoices.ProductSearchWindow.InvalidateCatalogCache();
            _loadingService.UpdateProgress(
                100,
                _app.IsEnglish ? "Stock quantities updated." : "تم تحديث كميات المخزون.",
                _app.IsEnglish ? "The application is ready." : "أصبح التطبيق جاهزًا للاستخدام.");

            MessageBox.Show(
                _app.IsEnglish ? "Inventory costing method and stock summaries were saved." : "تم حفظ إعدادات التقييم وملخصات المخزون بنجاح.",
                _app.IsEnglish ? "Saved" : "تم الحفظ",
                MessageBoxButton.OK,
                MessageBoxImage.Information);

            Close();
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                (_app.IsEnglish ? "The inventory update could not be completed:" : "تعذر إكمال تحديث المخزون:") + $"\n\n{ex.Message}",
                _app.IsEnglish ? "Unable to save" : "تعذر الحفظ",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        finally
        {
            _loadingService.Hide();
            _isSaving = false;
            SetBusyState(false);
        }
    }

    private void SetBusyState(bool isBusy)
    {
        MethodComboBox.IsEnabled = !isBusy;
        LegacyClearanceCheckBox.IsEnabled = !isBusy;
        SaveButton.IsEnabled = !isBusy;
        CancelButton.IsEnabled = !isBusy;
    }

    private void InventoryCostingSettingsWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_isSaving)
            e.Cancel = true;
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private sealed record CostingOption(
        InventoryCostingMethod Value,
        string EnglishTitle,
        string ArabicTitle);
}
