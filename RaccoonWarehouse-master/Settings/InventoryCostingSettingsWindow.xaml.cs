using RaccoonWarehouse.Application.Service.Settings;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Application.Service.Stocks;
using RaccoonWarehouse.Common.Loading;
using RaccoonWarehouse.Helpers;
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
    private SalePriceSource _currentSalePriceSource;
    private PosLotSelectionMode _currentLotSelection;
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
        _currentSalePriceSource = await _settingsService.GetSalePriceSourceAsync();
        SalePriceSourceComboBox.ItemsSource = new[]
        {
            new PriceSourceOption(SalePriceSource.StockLot, "The stock lot", "دفعة المخزون (اللوت)"),
            new PriceSourceOption(SalePriceSource.ProductCard, "The product card", "بطاقة الصنف")
        };
        SalePriceSourceComboBox.DisplayMemberPath = _app.IsEnglish
            ? nameof(PriceSourceOption.EnglishTitle)
            : nameof(PriceSourceOption.ArabicTitle);
        SalePriceSourceComboBox.SelectedValuePath = nameof(PriceSourceOption.Value);
        SalePriceSourceComboBox.SelectedValue = _currentSalePriceSource;
        _currentLotSelection = await _settingsService.GetPosLotSelectionModeAsync();
        LotSelectionComboBox.ItemsSource = new[]
        {
            new LotSelectionOption(PosLotSelectionMode.AskCashier, "The user chooses the lot in the lot window", "المستخدم يختار الدفعة من نافذة الدفعات"),
            new LotSelectionOption(PosLotSelectionMode.Automatic, "Automatic, without the window", "تلقائي بدون نافذة")
        };
        LotSelectionComboBox.DisplayMemberPath = _app.IsEnglish
            ? nameof(LotSelectionOption.EnglishTitle)
            : nameof(LotSelectionOption.ArabicTitle);
        LotSelectionComboBox.SelectedValuePath = nameof(LotSelectionOption.Value);
        LotSelectionComboBox.SelectedValue = _currentLotSelection;
        SaveButton.IsEnabled = false;
    }

    private void ApplyWindowTexts()
    {
        if (_app.IsEnglish)
        {
            Title = "Inventory settings";
            TitleTextBlock.Text = "Inventory settings";
            DescriptionTextBlock.Text = "How stock lots are chosen and issued, how cost is calculated, and where the POS sale price comes from.";
            LotSelectionLabelTextBlock.Text = "Choosing the lot in the POS";
            LotSelectionDescriptionTextBlock.Text = "The user chooses: when a product with several lots is added, the lot window appears and the chosen lot is the one issued. Automatic: no window; the program takes the lots in the automatic order below.";
            HelpIcon.SetText(LotSelectionHelpButton,
                "The user chooses the lot: when a product with several lots is added in the POS, the lot window appears. The chosen lot is the one issued, whatever the automatic order is. Esc leaves the choice to the program.\n" +
                "Automatic: the window does not appear, and the quantity is taken from the lots in the automatic issue order.\n" +
                "A product with one lot never shows the window.\n" +
                "The change applies to items added after saving. Other computers follow within a few minutes or when the POS is reopened.");
            MethodLabelTextBlock.Text = "Automatic issue order of lots (costing method)";
            WarningTextBlock.Text = "Changing this setting does not recalculate historical invoices or transactions.";
            LegacyClearanceCheckBox.Content = "Legacy stock clearance mode (temporarily allow expired lots)";
            LegacyClearanceDescriptionTextBlock.Text = "Enable only while clearing historical stock entered from the old system. Turn it off afterward to restore expiry blocking.";
            SalePriceSourceLabelTextBlock.Text = "Sale price in the POS comes from";
            SalePriceSourceDescriptionTextBlock.Text = "The stock lot: each lot sells at its own price, and the product card price is used when the lot has none. The product card: every lot sells at the card price. With several lots the lot window still appears in both cases, to choose the expiry date and the lot to deduct from. Strips always use the partial sale price.";
            HelpIcon.SetText(MethodHelpButton,
                "This order decides which lot is issued when no lot was chosen: when lot choosing is automatic, when Esc is pressed in the lot window, and when the chosen lot is not enough, so the rest comes from the next lot. A lot chosen by the user in the POS always comes first.\n" +
                "Weighted average: the cost of an issue is the average cost of the quantity in stock.\n" +
                "FIFO: stock is issued from the lot that came in first, at that lot's cost.\n" +
                "FEFO: stock is issued from the lot that expires first, at that lot's cost.\n" +
                "The method changes the cost and the profit, not the sale price. Changing it does not recalculate earlier invoices.");
            HelpIcon.SetText(LegacyClearanceHelpButton,
                "Normally an expired lot cannot be sold. While this mode is on, expired lots can be sold and appear in the lot window.\n" +
                "Use it only to clear old stock that came from the previous system, then turn it off.");
            HelpIcon.SetText(SalePriceSourceHelpButton,
                "The stock lot: each lot sells at the sale price recorded on it when it was received. Example: an old lot at 2.000 and a new lot at 2.250 each sell at their own price.\n" +
                "The product card: every lot sells at the unit price on the product card, so a price change on the card covers the whole quantity.\n" +
                "With several lots, the lot window appears in both cases to choose the lot and its expiry date.\n" +
                "If the chosen price is zero, the other one is used. Strips always use the partial sale price.\n" +
                "The change applies only to items added after saving; the price on the invoice line can still be edited, but not below cost.");
            SaveButton.Content = "Save";
            CancelButton.Content = "Cancel";
            return;
        }

        Title = "إعدادات المخزون";
        TitleTextBlock.Text = "إعدادات المخزون";
        DescriptionTextBlock.Text = "طريقة اختيار الدفعات وصرفها، واحتساب التكلفة، ومصدر سعر البيع في نقطة البيع.";
        LotSelectionLabelTextBlock.Text = "اختيار الدفعة في نقطة البيع";
        LotSelectionDescriptionTextBlock.Text = "المستخدم يختار: عند إضافة صنف له أكثر من دفعة تظهر نافذة الدفعات، والدفعة المختارة هي التي تُصرف. تلقائي: لا تظهر النافذة ويأخذ البرنامج الدفعات حسب الترتيب التلقائي أدناه.";
        HelpIcon.SetText(LotSelectionHelpButton,
            "المستخدم يختار الدفعة: عند إضافة صنف له أكثر من دفعة في نقطة البيع تظهر نافذة الدفعات. الدفعة المختارة هي التي تُصرف مهما كان الترتيب التلقائي. الضغط على Esc يترك الاختيار للبرنامج.\n" +
            "تلقائي: لا تظهر النافذة، وتُؤخذ الكمية من الدفعات حسب الترتيب التلقائي للصرف.\n" +
            "الصنف الذي له دفعة واحدة لا تظهر له النافذة في الحالتين.\n" +
            "التغيير يُطبَّق على الأصناف التي تُضاف بعد الحفظ. الأجهزة الأخرى تتبع خلال دقائق أو عند إعادة فتح نقطة البيع.");
        MethodLabelTextBlock.Text = "الترتيب التلقائي لصرف الدفعات (طريقة التقييم)";
        WarningTextBlock.Text = "تغيير هذا الإعداد لا يعيد احتساب الفواتير أو الحركات التاريخية.";
        LegacyClearanceCheckBox.Content = "وضع تصفية المخزون التاريخي (السماح مؤقتًا باللوتات المنتهية)";
        LegacyClearanceDescriptionTextBlock.Text = "فعّله فقط أثناء تصفية المخزون القديم المدخل من النظام السابق، ثم أوقفه لإرجاع منع بيع المنتهي.";
        SalePriceSourceLabelTextBlock.Text = "مصدر سعر البيع في نقطة البيع";
        SalePriceSourceDescriptionTextBlock.Text = "دفعة المخزون: كل دفعة تُباع بسعرها، وإذا لم يكن عليها سعر يُؤخذ سعر بطاقة الصنف. بطاقة الصنف: كل الدفعات تُباع بسعر البطاقة. عند وجود أكثر من دفعة تظهر نافذة الدفعات في الحالتين لاختيار تاريخ الانتهاء والدفعة التي يُخصم منها. الشرائط تُباع دائماً بسعر البيع الجزئي.";
        HelpIcon.SetText(MethodHelpButton,
            "هذا الترتيب يحدد الدفعة التي تُصرف عندما لا تُختار دفعة: عند اختيار «تلقائي»، أو الضغط على Esc في نافذة الدفعات، أو عندما لا تكفي الدفعة المختارة فيُؤخذ الباقي من التالية. الدفعة التي يختارها المستخدم في نقطة البيع تُصرف أولاً دائماً.\n" +
            "المتوسط المرجح: تكلفة الصرف هي متوسط تكلفة الكمية الموجودة في المخزون.\n" +
            "الوارد أولاً يصرف أولاً: يُصرف من الدفعة الأقدم دخولاً وبتكلفتها.\n" +
            "الأقرب انتهاءً يصرف أولاً: يُصرف من الدفعة الأقرب انتهاءً وبتكلفتها.\n" +
            "الطريقة تغيّر التكلفة والربح وليس سعر البيع. تغييرها لا يعيد احتساب الفواتير السابقة.");
        HelpIcon.SetText(LegacyClearanceHelpButton,
            "في الوضع العادي لا تُباع الدفعة المنتهية. عند تفعيل هذا الوضع يُسمح ببيع الدفعات المنتهية وتظهر في نافذة الدفعات.\n" +
            "استخدمه فقط لتصفية المخزون القديم القادم من النظام السابق، ثم أوقفه.");
        HelpIcon.SetText(SalePriceSourceHelpButton,
            "دفعة المخزون (اللوت): كل دفعة تُباع بسعر البيع المسجَّل عليها عند إدخالها. مثال: دفعة قديمة بسعر 2.000 ودفعة جديدة بسعر 2.250، فتُباع كل واحدة بسعرها.\n" +
            "بطاقة الصنف: كل الدفعات تُباع بسعر الوحدة في بطاقة الصنف، فتغيير السعر في البطاقة يشمل كل الكمية.\n" +
            "عند وجود أكثر من دفعة تظهر نافذة الدفعات في الحالتين لاختيار الدفعة وتاريخ انتهائها.\n" +
            "إذا كان السعر المختار صفراً يُؤخذ السعر الآخر. الشرائط تُباع دائماً بسعر البيع الجزئي.\n" +
            "التغيير يُطبَّق على الأصناف التي تُضاف بعد الحفظ فقط، ويبقى تعديل السعر على سطر الفاتورة ممكناً بشرط ألا يقل عن التكلفة.");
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
            && SalePriceSourceComboBox.SelectedValue is SalePriceSource selectedPriceSource
            && LotSelectionComboBox.SelectedValue is PosLotSelectionMode selectedLotSelection
            && (selectedMethod != _currentMethod
                || LegacyClearanceCheckBox.IsChecked != _currentLegacyClearanceMode
                || selectedPriceSource != _currentSalePriceSource
                || selectedLotSelection != _currentLotSelection);
    }

    private async void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isSaving || MethodComboBox.SelectedValue is not InventoryCostingMethod selectedMethod)
            return;
        if (SalePriceSourceComboBox.SelectedValue is not SalePriceSource selectedPriceSource)
            return;
        if (LotSelectionComboBox.SelectedValue is not PosLotSelectionMode selectedLotSelection)
            return;

        if (selectedMethod == _currentMethod && LegacyClearanceCheckBox.IsChecked == _currentLegacyClearanceMode)
        {
            // Only the POS settings changed: stock quantities need no recalculation.
            await SavePosSettingsOnlyAsync(selectedPriceSource, selectedLotSelection);
            return;
        }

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
            var priceSourceResult = await _settingsService.SetSalePriceSourceAsync(selectedPriceSource);
            if (!priceSourceResult.Success)
                throw new InvalidOperationException(priceSourceResult.Message);
            var lotSelectionResult = await _settingsService.SetPosLotSelectionModeAsync(selectedLotSelection);
            if (!lotSelectionResult.Success)
                throw new InvalidOperationException(lotSelectionResult.Message);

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
                _app.IsEnglish ? "Inventory settings and stock summaries were saved." : "تم حفظ إعدادات المخزون وملخصات المخزون بنجاح.",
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

    private async Task SavePosSettingsOnlyAsync(SalePriceSource source, PosLotSelectionMode lotSelection)
    {
        _isSaving = true;
        SetBusyState(true);
        try
        {
            var result = await _settingsService.SetSalePriceSourceAsync(source);
            if (!result.Success)
                throw new InvalidOperationException(result.Message);
            var lotSelectionResult = await _settingsService.SetPosLotSelectionModeAsync(lotSelection);
            if (!lotSelectionResult.Success)
                throw new InvalidOperationException(lotSelectionResult.Message);

            MessageBox.Show(
                _app.IsEnglish
                    ? "The POS settings were saved. They apply to items added from now on; lines already on an open invoice stay as they are. Other computers follow within a few minutes or when the POS is reopened."
                    : "تم حفظ إعدادات نقطة البيع. تُطبَّق على الأصناف التي تُضاف من الآن، والسطور الموجودة في فاتورة مفتوحة تبقى كما هي. الأجهزة الأخرى تتبع خلال دقائق أو عند إعادة فتح نقطة البيع.",
                _app.IsEnglish ? "Saved" : "تم الحفظ",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            _isSaving = false;
            Close();
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                (_app.IsEnglish ? "The setting could not be saved:" : "تعذر حفظ الإعداد:") + $"\n\n{ex.Message}",
                _app.IsEnglish ? "Unable to save" : "تعذر الحفظ",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        finally
        {
            _isSaving = false;
            SetBusyState(false);
        }
    }

    private void SetBusyState(bool isBusy)
    {
        MethodComboBox.IsEnabled = !isBusy;
        SalePriceSourceComboBox.IsEnabled = !isBusy;
        LotSelectionComboBox.IsEnabled = !isBusy;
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

    private sealed record PriceSourceOption(
        SalePriceSource Value,
        string EnglishTitle,
        string ArabicTitle);

    private sealed record LotSelectionOption(
        PosLotSelectionMode Value,
        string EnglishTitle,
        string ArabicTitle);

    private sealed record CostingOption(
        InventoryCostingMethod Value,
        string EnglishTitle,
        string ArabicTitle);
}
