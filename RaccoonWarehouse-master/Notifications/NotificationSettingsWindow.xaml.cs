using System.Windows;
using System.Windows.Controls;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.Notifications;
using RaccoonWarehouse.Helpers.Localization;

namespace RaccoonWarehouse.Notifications
{
    public partial class NotificationSettingsWindow : Window
    {
        private bool _filling;

        public NotificationSettingsWindow()
        {
            InitializeComponent();
            SoundComboBox.ItemsSource = new Option[]
            {
                new("notification", UiText.T("رنين هادئ (الافتراضي)", "Soft chime (default)")),
                new("bell", UiText.T("جرس", "Bell")),
                new("drop", UiText.T("قطرة", "Drop")),
                new("melody", UiText.T("لحن قصير", "Short melody")),
                new(NotificationPreferences.WindowsSound, UiText.T("صوت ويندوز", "Windows sound"))
            };
            VolumeComboBox.ItemsSource = new Option[]
            {
                new(30, UiText.T("منخفض", "Low")),
                new(60, UiText.T("متوسط", "Medium")),
                new(100, UiText.T("مرتفع", "High"))
            };
            SecondsComboBox.ItemsSource = new Option[]
            {
                new(4, UiText.T("4 ثوانٍ (الافتراضي)", "4 seconds (default)")),
                new(8, UiText.T("8 ثوانٍ", "8 seconds")),
                new(15, UiText.T("15 ثانية", "15 seconds")),
                new(0, UiText.T("حتى أغلقه", "Until I close it"))
            };
            PositionComboBox.ItemsSource = new Option[]
            {
                new(false, UiText.T("أسفل يمين الشاشة", "Bottom right")),
                new(true, UiText.T("أسفل يسار الشاشة", "Bottom left"))
            };
            Fill(NotificationPreferences.Current);
        }

        private void Fill(NotificationPreferences preferences)
        {
            _filling = true;
            TaskAlertsCheckBox.IsChecked = preferences.TaskAlerts;
            DocumentAlertsCheckBox.IsChecked = preferences.DocumentAlerts;
            RepeatOnSignInCheckBox.IsChecked = preferences.RepeatOnSignIn;
            SoundOnCheckBox.IsChecked = preferences.SoundOn;
            SoundComboBox.SelectedValue = preferences.Sound;
            VolumeComboBox.SelectedValue = preferences.Volume;
            SecondsComboBox.SelectedValue = preferences.Seconds;
            PositionComboBox.SelectedValue = preferences.ShowOnLeft;
            _filling = false;
        }

        // A value that is not in the lists (edited file) falls back to its default.
        private NotificationPreferences Read()
        {
            var defaults = new NotificationPreferences();
            return new NotificationPreferences
            {
                TaskAlerts = TaskAlertsCheckBox.IsChecked == true,
                DocumentAlerts = DocumentAlertsCheckBox.IsChecked == true,
                RepeatOnSignIn = RepeatOnSignInCheckBox.IsChecked == true,
                SoundOn = SoundOnCheckBox.IsChecked == true,
                Sound = SoundComboBox.SelectedValue as string ?? defaults.Sound,
                Volume = VolumeComboBox.SelectedValue as int? ?? defaults.Volume,
                Seconds = SecondsComboBox.SelectedValue as int? ?? defaults.Seconds,
                ShowOnLeft = PositionComboBox.SelectedValue as bool? ?? defaults.ShowOnLeft
            };
        }

        private void Sound_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_filling)
                NotificationSound.Play(Read());
        }

        private void Test_Click(object sender, RoutedEventArgs e)
            => new NotificationToastWindow().ShowNotification(new AppNotificationDto
            {
                Title = UiText.T("تنبيه تجريبي", "Test notification"),
                Message = UiText.T("هكذا ستظهر الإشعارات على هذا الجهاز.", "This is how notifications will look on this computer."),
                Severity = NotificationSeverity.Info
            }, Read());

        private void Defaults_Click(object sender, RoutedEventArgs e) => Fill(new NotificationPreferences());

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            if (NotificationPreferences.Save(Read()))
            {
                Close();
                return;
            }

            MessageBox.Show(
                UiText.T("تعذر حفظ الإعدادات على هذا الجهاز. ستعمل حتى إغلاق البرنامج فقط.", "The settings could not be saved on this computer. They apply only until the application closes."),
                UiText.T("تنبيه", "Alert"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();

        private sealed record Option(object Value, string Title);
    }
}
