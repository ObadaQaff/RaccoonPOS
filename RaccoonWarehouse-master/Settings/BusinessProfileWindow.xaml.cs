using RaccoonWarehouse.Application.Service.Settings;
using RaccoonWarehouse.Domain.Settings;
using RaccoonWarehouse.Helpers.Localization;
using System;
using System.Windows;
using System.Windows.Controls;

namespace RaccoonWarehouse.Settings
{
    public partial class BusinessProfileWindow : Window
    {
        private readonly IBusinessProfileService _service;
        private readonly App _app;
        private BusinessActivity _savedActivity;
        private string _savedTerm = string.Empty;
        private string _savedPurchaseForm = string.Empty;

        public BusinessProfileWindow(IBusinessProfileService service)
        {
            InitializeComponent();
            _service = service;
            _app = (App)System.Windows.Application.Current;
            Loaded += BusinessProfileWindow_Loaded;
        }

        private void BusinessProfileWindow_Loaded(object sender, RoutedEventArgs e)
        {
            Title = UiText.T("إعداد النشاط", "Business profile");
            TitleTextBlock.Text = UiText.T("إعداد النشاط", "Business profile");
            DescriptionTextBlock.Text = UiText.T(
                "اختر نوع نشاط المنشأة. يضبط النظام المسميات والخيارات المناسبة له. سيتم إعادة تشغيل البرنامج بعد الحفظ.",
                "Choose the business type. The system adjusts wording and options for it. The application restarts after saving.");
            ActivityLabelTextBlock.Text = UiText.T("نوع النشاط", "Business type");
            CashierTermLabelTextBlock.Text = UiText.T("مسمى البائع (اختياري)", "Seller title (optional)");
            PurchaseFormLabelTextBlock.Text = UiText.T("نموذج فاتورة المشتريات", "Purchase invoice form");
            SaveButton.Content = UiText.T("حفظ وإعادة التشغيل", "Save and restart");
            CancelButton.Content = UiText.T("إلغاء", "Cancel");

            _savedActivity = BusinessProfile.Activity;
            _savedTerm = string.Equals(
                BusinessProfile.CashierTerm,
                BusinessProfile.DefaultCashierTerm(_savedActivity),
                StringComparison.Ordinal)
                ? string.Empty
                : BusinessProfile.CashierTerm;

            ActivityComboBox.ItemsSource = new[]
            {
                new ActivityOption(BusinessActivity.Pharmacy, UiText.T("صيدلية", "Pharmacy")),
                new ActivityOption(BusinessActivity.Wholesale, UiText.T("محل جملة", "Wholesale")),
                new ActivityOption(BusinessActivity.Supermarket, UiText.T("سوبرماركت", "Supermarket")),
                new ActivityOption(BusinessActivity.DrugWarehouse, UiText.T("مستودع أدوية", "Drug warehouse"))
            };
            ActivityComboBox.DisplayMemberPath = nameof(ActivityOption.Title);
            ActivityComboBox.SelectedValuePath = nameof(ActivityOption.Value);
            ActivityComboBox.SelectedValue = _savedActivity;
            CashierTermTextBox.Text = _savedTerm;

            _savedPurchaseForm = BusinessProfile.PurchaseFormIsCustom
                ? BusinessProfile.PurchaseForm.ToString()
                : string.Empty;
            PurchaseFormComboBox.ItemsSource = new[]
            {
                new PurchaseFormOption(string.Empty, UiText.T("تلقائي حسب نوع النشاط", "Automatic, by business type")),
                new PurchaseFormOption(nameof(PurchaseFormStyle.Pharmacy), UiText.T("نموذج الصيدلية: خصم بونص وخصم مباشر", "Pharmacy form: bonus discount and direct discount")),
                new PurchaseFormOption(nameof(PurchaseFormStyle.Wholesale), UiText.T("نموذج الجملة: مجاني وخصم مباشر", "Wholesale form: free quantity and direct discount"))
            };
            PurchaseFormComboBox.DisplayMemberPath = nameof(PurchaseFormOption.Title);
            PurchaseFormComboBox.SelectedValuePath = nameof(PurchaseFormOption.Value);
            PurchaseFormComboBox.SelectedValue = _savedPurchaseForm;

            UpdateHint();
            UpdateSaveState();
        }

        private void ActivityComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded)
                return;

            UpdateHint();
            UpdateSaveState();
        }

        private void CashierTermTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (!IsLoaded)
                return;

            UpdateSaveState();
        }

        private void PurchaseFormComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded)
                return;

            UpdateSaveState();
        }

        private void UpdateHint()
        {
            var activity = ActivityComboBox.SelectedValue is BusinessActivity selected ? selected : _savedActivity;
            // The default word is appended outside UiText.T so the wording rule never rewrites it.
            CashierTermHintTextBlock.Text = UiText.T(
                    "كلمة عربية واحدة بدون ال التعريف، مثل: كاشير أو بائع. اتركه فارغاً لاستخدام افتراضي هذا النشاط: ",
                    "One Arabic word without the definite article. Leave it empty to use this activity's default: ")
                + BusinessProfile.DefaultCashierTerm(activity);
        }

        private void UpdateSaveState()
        {
            var termChanged = !string.Equals(
                BusinessProfile.NormalizeCashierTerm(CashierTermTextBox.Text),
                _savedTerm,
                StringComparison.Ordinal);
            var formChanged = !string.Equals(
                PurchaseFormComboBox.SelectedValue as string ?? string.Empty,
                _savedPurchaseForm,
                StringComparison.Ordinal);
            SaveButton.IsEnabled = ActivityComboBox.SelectedValue is BusinessActivity selected
                && (selected != _savedActivity || termChanged || formChanged);
        }

        private async void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            if (ActivityComboBox.SelectedValue is not BusinessActivity activity)
                return;

            var term = CashierTermTextBox.Text;
            if (!BusinessProfile.IsValidCashierTerm(term))
            {
                MessageBox.Show(
                    UiText.T(
                        "مسمى البائع يجب أن يكون كلمة عربية واحدة بدون مسافات، وبحد أقصى 20 حرفاً.",
                        "The seller title must be one Arabic word without spaces, 20 letters at most."),
                    UiText.T("تنبيه", "Notice"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            var confirm = MessageBox.Show(
                UiText.T(
                    "سيتم حفظ نوع النشاط وإعادة تشغيل البرنامج. تأكد من حفظ أي عمل مفتوح. هل تريد المتابعة؟",
                    "The business type will be saved and the application will restart. Save any open work first. Continue?"),
                UiText.T("تأكيد", "Confirm"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes)
                return;

            SaveButton.IsEnabled = false;
            try
            {
                await _service.SaveAsync(activity, term, PurchaseFormComboBox.SelectedValue as string);
            }
            catch (Exception ex)
            {
                SaveButton.IsEnabled = true;
                MessageBox.Show(
                    UiText.T("تعذر حفظ إعداد النشاط: ", "Could not save the business profile: ") + ex.GetBaseException().Message,
                    UiText.T("خطأ", "Error"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                return;
            }

            Close();
            _app.Restart();
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private sealed record ActivityOption(BusinessActivity Value, string Title);

        private sealed record PurchaseFormOption(string Value, string Title);
    }
}
