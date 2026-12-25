using RaccoonWarehouse.Application.Service.Settings;
using RaccoonWarehouse.Domain.Settings;
using RaccoonWarehouse.Helpers.Localization;
using System;
using System.Windows;

namespace RaccoonWarehouse.Settings
{
    public partial class WarehouseSettingsWindow : Window
    {
        private readonly IWarehouseProfileService _service;
        private readonly App _app;

        public WarehouseSettingsWindow(IWarehouseProfileService service)
        {
            InitializeComponent();
            _service = service;
            _app = (App)System.Windows.Application.Current;
            Loaded += WarehouseSettingsWindow_Loaded;
        }

        private async void WarehouseSettingsWindow_Loaded(object sender, RoutedEventArgs e)
        {
            Title = UiText.T("إعدادات المستودعات", "Warehouse settings");
            TitleTextBlock.Text = UiText.T("إعدادات المستودعات", "Warehouse settings");
            DescriptionTextBlock.Text = UiText.T(
                "منشأة بمستودع واحد: اترك الخيار مطفأ فتختفي خانة المستودع من الشاشات. سيتم إعادة تشغيل البرنامج بعد الحفظ.",
                "A business with one warehouse: leave the option off and the warehouse field is hidden. The application restarts after saving.");
            MultiWarehouseCheckBox.Content = UiText.T("تعدد المستودعات", "Multiple warehouses");
            MultiWarehouseHintTextBlock.Text = UiText.T(
                "عند التفعيل تظهر قائمة المستودعات، وخانة المستودع في سندات الإدخال والإخراج والقبض والصرف.",
                "When on, the warehouses menu and the warehouse field of stock and voucher documents are shown.");
            DeviceWarehouseLabelTextBlock.Text = UiText.T("مستودع هذا الجهاز", "This computer's warehouse");
            DeviceWarehouseHintTextBlock.Text = UiText.T(
                "المستندات الجديدة من هذا الجهاز تُسجَّل على هذا المستودع. الاختيار محفوظ على هذا الجهاز فقط.",
                "New documents from this computer are recorded on this warehouse. The choice is kept on this computer only.");
            SaveButton.Content = UiText.T("حفظ وإعادة التشغيل", "Save and restart");
            CancelButton.Content = UiText.T("إلغاء", "Cancel");

            DeviceWarehouseComboBox.DisplayMemberPath = nameof(WarehouseChoice.Name);
            DeviceWarehouseComboBox.SelectedValuePath = nameof(WarehouseChoice.Id);
            try
            {
                DeviceWarehouseComboBox.ItemsSource = await _service.GetSelectableWarehousesAsync();
                DeviceWarehouseComboBox.SelectedValue = WarehouseProfile.CurrentWarehouseId;
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    UiText.T("تعذر تحميل المستودعات: ", "Could not load the warehouses: ") + ex.GetBaseException().Message,
                    UiText.T("خطأ", "Error"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }

            MultiWarehouseCheckBox.IsChecked = WarehouseProfile.MultiWarehouse;
            UpdateState();
        }

        private void MultiWarehouseCheckBox_Changed(object sender, RoutedEventArgs e)
        {
            UpdateState();
        }

        private void UpdateState()
        {
            DeviceWarehouseComboBox.IsEnabled = MultiWarehouseCheckBox.IsChecked == true;
        }

        private async void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            var multiWarehouse = MultiWarehouseCheckBox.IsChecked == true;
            var deviceWarehouseId = multiWarehouse ? DeviceWarehouseComboBox.SelectedValue as int? : null;
            if (multiWarehouse && deviceWarehouseId == null)
            {
                MessageBox.Show(
                    UiText.T("اختر مستودع هذا الجهاز.", "Choose this computer's warehouse."),
                    UiText.T("تنبيه", "Notice"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            var confirm = MessageBox.Show(
                UiText.T(
                    "سيتم حفظ إعدادات المستودعات وإعادة تشغيل البرنامج. تأكد من حفظ أي عمل مفتوح. هل تريد المتابعة؟",
                    "The warehouse settings will be saved and the application will restart. Save any open work first. Continue?"),
                UiText.T("تأكيد", "Confirm"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes)
                return;

            SaveButton.IsEnabled = false;
            try
            {
                await _service.SaveAsync(multiWarehouse, deviceWarehouseId);
            }
            catch (Exception ex)
            {
                SaveButton.IsEnabled = true;
                MessageBox.Show(
                    UiText.T("تعذر حفظ إعدادات المستودعات: ", "Could not save the warehouse settings: ") + ex.GetBaseException().Message,
                    UiText.T("خطأ", "Error"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                return;
            }

            if (!DeviceWarehousePreference.Set(deviceWarehouseId))
            {
                MessageBox.Show(
                    UiText.T(
                        "تم حفظ الخيار، لكن تعذر حفظ مستودع هذا الجهاز على الجهاز. سيُستخدم أول مستودع فعّال.",
                        "The option was saved, but this computer's warehouse could not be written. The first active warehouse will be used."),
                    UiText.T("تنبيه", "Notice"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }

            Close();
            _app.Restart();
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
