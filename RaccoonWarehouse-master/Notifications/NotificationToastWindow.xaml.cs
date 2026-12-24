using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Domain.Notifications;

namespace RaccoonWarehouse.Notifications
{
    public partial class NotificationToastWindow : Window
    {
        private readonly DispatcherTimer _closeTimer;
        private NotificationPreferences _preferences = NotificationPreferences.Current;
        private Action? _onClick;

        public NotificationToastWindow()
        {
            InitializeComponent();
            _closeTimer = new DispatcherTimer();
            _closeTimer.Tick += CloseTimer_Tick;
        }

        /// <param name="preferences">Unsaved settings being tried; null uses the saved ones.</param>
        public void ShowNotification(AppNotificationDto notification, NotificationPreferences? preferences = null)
        {
            _preferences = preferences ?? NotificationPreferences.Current;
            TitleText.Text = string.IsNullOrWhiteSpace(notification.Title)
                ? UiText.T("تنبيه", "Alert")
                : notification.Title;
            MessageText.Text = notification.Message;
            TimeText.Text = notification.CreatedAt.ToString("h:mm tt", CultureInfo.InvariantCulture);
            ShowSoundState();

            ApplySeverity(notification.Severity);
            NotificationSound.Play(_preferences);
            PositionWindow();

            Loaded += NotificationToastWindow_Loaded;
            Closed += NotificationToastWindow_Closed;

            _onClick = notification.OnClick;
            if (_onClick != null)
            {
                ActionButton.Content = UiText.T("عرض التفاصيل", "Show details");
                ActionButton.Visibility = Visibility.Visible;
                RootBorder.Cursor = Cursors.Hand;
            }

            Show();

            // Never activated: it must not take the keyboard (barcode scanner) focus. One with an action waits for the user.
            if ((_onClick != null && !notification.AutoClose) || _preferences.Seconds <= 0)
                return;

            _closeTimer.Interval = TimeSpan.FromSeconds(_preferences.Seconds);
            _closeTimer.Start();
        }

        private void ShowSoundState()
        {
            var muted = !_preferences.SoundOn;
            SoundButton.Content = muted ? "\uE74F" : "\uE767";
            SoundButton.ToolTip = muted
                ? UiText.T("تشغيل صوت الإشعارات", "Turn notification sound on")
                : UiText.T("كتم صوت الإشعارات", "Mute notification sound");
        }

        private void SoundButton_Click(object sender, RoutedEventArgs e)
        {
            _preferences = _preferences with { SoundOn = !_preferences.SoundOn };
            NotificationPreferences.Save(NotificationPreferences.Current with { SoundOn = _preferences.SoundOn });
            if (!_preferences.SoundOn)
                NotificationSound.Stop();

            ShowSoundState();
        }

        private void ApplySeverity(NotificationSeverity severity)
        {
            var (accent, soft, icon) = severity switch
            {
                NotificationSeverity.Success => ("#0E8F7E", "#E2F7F3", "\uE73E"),
                NotificationSeverity.Warning => ("#B07A00", "#FFF4D6", "\uE7BA"),
                NotificationSeverity.Error => ("#C62F2F", "#FDE8E8", "\uE783"),
                _ => ("#087BA8", "#E3F5FC", "\uE946")
            };

            IconText.Text = icon;
            IconText.Foreground = (SolidColorBrush)new BrushConverter().ConvertFromString(accent)!;
            IconBorder.Background = (SolidColorBrush)new BrushConverter().ConvertFromString(soft)!;
        }

        private void PositionWindow()
        {
            var workArea = SystemParameters.WorkArea;
            // The window is 14 px larger than the card on each side (room for its shadow).
            var left = _preferences.ShowOnLeft ? workArea.Left + 10 : workArea.Right - Width - 10;
            var bottom = workArea.Bottom - 10 - Height;

            Left = Math.Max(workArea.Left + 10, left);

            // Above the notifications that are still open; back to the corner when the screen is full.
            var top = System.Windows.Application.Current.Windows.OfType<NotificationToastWindow>()
                .Where(x => x != this && x.IsVisible && x.Left == Left)
                .Select(x => x.Top - Height + 14)
                .Append(bottom)
                .Min();
            Top = Math.Max(workArea.Top + 12, top < workArea.Top ? bottom : top);
        }

        private void NotificationToastWindow_Loaded(object sender, RoutedEventArgs e)
        {
            Loaded -= NotificationToastWindow_Loaded;
            PositionWindow();
        }

        private void NotificationToastWindow_Closed(object? sender, EventArgs e)
        {
            Closed -= NotificationToastWindow_Closed;
            _closeTimer.Stop();
        }

        private void CloseTimer_Tick(object? sender, EventArgs e)
        {
            _closeTimer.Stop();
            Close();
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void RootBorder_MouseLeftButtonUp(object sender, MouseButtonEventArgs e) => CloseAndRun();

        private void ActionButton_Click(object sender, RoutedEventArgs e) => CloseAndRun();

        private void CloseAndRun()
        {
            Close();
            _onClick?.Invoke();
        }
    }
}
