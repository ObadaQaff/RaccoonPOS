using RaccoonWarehouse.Application.Service.Cashers;
using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Core.Audit;
using RaccoonWarehouse.Helpers.Localization;
using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RaccoonWarehouse.POS
{
    /// <summary>
    /// Administrative close and late cash/visa count of forgotten cashier sessions.
    /// Shared by the shift search screen and the HR dashboard so both behave the same.
    /// </summary>
    public static class SessionAdminDialogs
    {
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

        /// <summary>Asks for the real close time and the reason, then closes the session. True when it was closed.</summary>
        public static async Task<bool> RunAdminCloseAsync(
            Window owner,
            ICashierSessionService sessions,
            IAuditLogService audit,
            IUserSession user,
            int sessionId,
            string employeeName,
            DateTime openedAt)
        {
            if (!CashierSessionService.CanAdminClose(user.CurrentRole) || user.CurrentUserId is not int closedBy)
            {
                ShowNotAllowed(owner);
                return false;
            }

            try
            {
                var suggested = await sessions.GetSuggestedCloseTimeAsync(sessionId);
                var input = AskAdminClose(owner, sessionId, employeeName, openedAt, suggested);
                if (input == null)
                    return false;

                await sessions.AdminCloseSessionAsync(sessionId, closedBy, user.CurrentRole, input.Value.Reason, input.Value.ClosedAt);
                await audit.WriteAsync(new AuditEvent(
                    "CashierSession.AdminClose",
                    EntityType: "CashierSession",
                    EntityId: sessionId));
                return true;
            }
            catch (Exception ex)
            {
                MessageBox.Show(owner, ex.Message, UiText.T("تعذر الإغلاق", "Could not close"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
        }

        /// <summary>Asks for the counted cash/visa of an administratively closed session and saves it. True when saved.</summary>
        public static async Task<bool> RunLateCountAsync(
            Window owner,
            ICashierSessionSettlementService settlement,
            IAuditLogService audit,
            IUserSession user,
            int sessionId,
            string employeeName)
        {
            if (!CashierSessionService.CanAdminClose(user.CurrentRole) || user.CurrentUserId is not int enteredBy)
            {
                ShowNotAllowed(owner);
                return false;
            }

            try
            {
                var expected = await settlement.GetExpectedAsync(sessionId);
                var input = AskLateCount(owner, sessionId, employeeName, expected.ExpectedCash, expected.ExpectedVisa);
                if (input == null)
                    return false;

                await settlement.RecordLateCountAsync(sessionId, input.Value.Cash, input.Value.Visa, input.Value.Note, enteredBy, user.CurrentRole);
                await audit.WriteAsync(new AuditEvent(
                    "CashierSession.LateCount",
                    EntityType: "CashierSession",
                    EntityId: sessionId));
                return true;
            }
            catch (Exception ex)
            {
                MessageBox.Show(owner, ex.Message, UiText.T("تعذر حفظ الجرد", "Could not save the count"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
        }

        private static void ShowNotAllowed(Window owner)
            => MessageBox.Show(
                owner,
                UiText.T("هذه العملية للمدير أو الموارد البشرية أو الأدمن فقط.", "Only a Manager, HR or Admin can do this."),
                UiText.T("تنبيه", "Notice"),
                MessageBoxButton.OK,
                MessageBoxImage.Information);

        // Close date + 12-hour time + required reason.
        private static (DateTime ClosedAt, string Reason)? AskAdminClose(Window owner, int sessionId, string employeeName, DateTime openedAt, DateTime suggested)
        {
            var datePicker = new DatePicker
            {
                SelectedDate = suggested.Date,
                DisplayDateStart = openedAt.Date,
                DisplayDateEnd = DateTime.Today,
                Width = 140,
                Height = 30,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            var hourBox = new ComboBox { Width = 60, Height = 30, Margin = new Thickness(8, 0, 0, 0), ItemsSource = Enumerable.Range(1, 12).ToList() };
            var minuteBox = new ComboBox { Width = 60, Height = 30, Margin = new Thickness(4, 0, 0, 0), ItemsSource = Enumerable.Range(0, 60).Select(m => m.ToString("00", Invariant)).ToList() };
            var periodBox = new ComboBox { Width = 64, Height = 30, Margin = new Thickness(4, 0, 0, 0), ItemsSource = new[] { "AM", "PM" } };
            hourBox.SelectedItem = suggested.Hour % 12 == 0 ? 12 : suggested.Hour % 12;
            minuteBox.SelectedIndex = suggested.Minute;
            periodBox.SelectedIndex = suggested.Hour >= 12 ? 1 : 0;

            // Time parts always read left to right (hour : minute AM/PM), even in an Arabic window.
            var timeRow = new StackPanel { Orientation = Orientation.Horizontal, FlowDirection = FlowDirection.LeftToRight, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 2, 0, 8) };
            timeRow.Children.Add(datePicker);
            timeRow.Children.Add(hourBox);
            timeRow.Children.Add(minuteBox);
            timeRow.Children.Add(periodBox);

            var reasonBox = new TextBox { MinHeight = 70, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, Margin = new Thickness(0, 2, 0, 8) };
            var errorText = new TextBlock { Foreground = Brushes.Firebrick, Visibility = Visibility.Collapsed, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
            var okButton = new Button { Content = UiText.T("إغلاق الجلسة", "Close session"), Padding = new Thickness(14, 4, 14, 4), IsDefault = true };
            var cancelButton = new Button { Content = UiText.T("إلغاء", "Cancel"), Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(8, 0, 0, 0), IsCancel = true };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
            buttons.Children.Add(okButton);
            buttons.Children.Add(cancelButton);

            var panel = new StackPanel { Margin = new Thickness(16) };
            panel.Children.Add(new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 8),
                Text = UiText.T(
                    $"إغلاق إداري للجلسة رقم {sessionId} ({employeeName}) بدون جرد نقدي.",
                    $"Administrative close of session #{sessionId} ({employeeName}) without a cash count.")
            });
            panel.Children.Add(new TextBlock
            {
                Margin = new Thickness(0, 0, 0, 8),
                Foreground = Brushes.DimGray,
                Text = UiText.T("فُتحت الجلسة: ", "Session opened: ") + openedAt.ToString("dd/MM/yyyy hh:mm tt", Invariant)
            });
            panel.Children.Add(new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                Text = UiText.T(
                    "وقت الإغلاق الفعلي (المقترح = آخر فاتورة في الجلسة)",
                    "Actual close time (suggested = last invoice of the session)")
            });
            panel.Children.Add(timeRow);
            panel.Children.Add(new TextBlock { Text = UiText.T("سبب الإغلاق", "Reason") });
            panel.Children.Add(reasonBox);
            panel.Children.Add(errorText);
            panel.Children.Add(buttons);

            var dialog = new Window
            {
                Owner = owner,
                Title = UiText.T("إغلاق إداري", "Administrative close"),
                Content = panel,
                Width = 480,
                SizeToContent = SizeToContent.Height,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                FlowDirection = owner.FlowDirection
            };

            DateTime? ReadTime()
            {
                if (datePicker.SelectedDate is not DateTime date || hourBox.SelectedItem is not int hour12
                    || minuteBox.SelectedIndex < 0 || periodBox.SelectedIndex < 0)
                    return null;
                var hour = hour12 % 12 + (periodBox.SelectedIndex == 1 ? 12 : 0);
                return date.Date.AddHours(hour).AddMinutes(minuteBox.SelectedIndex);
            }

            void ShowError(string message)
            {
                errorText.Text = message;
                errorText.Visibility = Visibility.Visible;
            }

            var closedAt = suggested;
            okButton.Click += (_, __) =>
            {
                var picked = ReadTime();
                if (picked == null)
                {
                    ShowError(UiText.T("اختر تاريخ ووقت الإغلاق.", "Pick the close date and time."));
                    return;
                }
                // The pickers have no seconds: compare against the opening time cut to the minute.
                var openedMinute = openedAt.AddTicks(-(openedAt.Ticks % TimeSpan.TicksPerMinute));
                if (picked.Value < openedMinute)
                {
                    ShowError(UiText.T("وقت الإغلاق قبل وقت فتح الجلسة.", "The close time is before the session opened."));
                    return;
                }
                if (picked.Value > DateTime.Now)
                {
                    ShowError(UiText.T("وقت الإغلاق لا يمكن أن يكون في المستقبل.", "The close time cannot be in the future."));
                    return;
                }
                if (string.IsNullOrWhiteSpace(reasonBox.Text))
                {
                    ShowError(UiText.T("سبب الإغلاق مطلوب.", "A closing reason is required."));
                    return;
                }
                // Same minute as the opening: keep the exact opening time so it is never earlier than it.
                closedAt = picked.Value < openedAt ? openedAt : picked.Value;
                dialog.DialogResult = true;
            };
            dialog.Loaded += (_, __) => reasonBox.Focus();

            return dialog.ShowDialog() == true ? (closedAt, reasonBox.Text.Trim()) : null;
        }

        private static (decimal Cash, decimal Visa, string? Note)? AskLateCount(Window owner, int sessionId, string employeeName, decimal expectedCash, decimal expectedVisa)
        {
            TextBox AmountBox() => new TextBox { Height = 30, Margin = new Thickness(0, 2, 0, 6), FlowDirection = FlowDirection.LeftToRight, HorizontalContentAlignment = HorizontalAlignment.Right, VerticalContentAlignment = VerticalAlignment.Center };
            var cashBox = AmountBox();
            var visaBox = AmountBox();
            var noteBox = new TextBox { MinHeight = 50, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, Margin = new Thickness(0, 2, 0, 6) };
            var diffText = new TextBlock { FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 8) };
            var errorText = new TextBlock { Foreground = Brushes.Firebrick, Visibility = Visibility.Collapsed, TextWrapping = TextWrapping.Wrap };
            var okButton = new Button { Content = UiText.T("حفظ الجرد", "Save count"), Padding = new Thickness(14, 4, 14, 4), IsDefault = true };
            var cancelButton = new Button { Content = UiText.T("إلغاء", "Cancel"), Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(8, 0, 0, 0), IsCancel = true };

            static bool TryAmount(string text, out decimal value)
                => decimal.TryParse(text.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out value) && value >= 0;

            void UpdateDiff()
            {
                var cashOk = TryAmount(cashBox.Text, out var cash);
                var visaOk = TryAmount(visaBox.Text, out var visa);
                diffText.Text = UiText.T("فرق الكاش: ", "Cash difference: ") + (cashOk ? (cash - expectedCash).ToString("N2", Invariant) : "—")
                    + "    " + UiText.T("فرق الفيزا: ", "Visa difference: ") + (visaOk ? (visa - expectedVisa).ToString("N2", Invariant) : "—");
            }
            cashBox.TextChanged += (_, __) => UpdateDiff();
            visaBox.TextChanged += (_, __) => UpdateDiff();
            UpdateDiff();

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
            buttons.Children.Add(okButton);
            buttons.Children.Add(cancelButton);

            var panel = new StackPanel { Margin = new Thickness(16) };
            panel.Children.Add(new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 8),
                Text = UiText.T(
                    $"جرد الجلسة رقم {sessionId} ({employeeName}). بعد الحفظ يُقفل الجرد نهائياً.",
                    $"Count for session #{sessionId} ({employeeName}). The count is final once saved.")
            });
            panel.Children.Add(new TextBlock { Text = UiText.T("الكاش المتوقع: ", "Expected cash: ") + expectedCash.ToString("N2", Invariant) });
            panel.Children.Add(new TextBlock { Text = UiText.T("الفيزا المتوقعة: ", "Expected visa: ") + expectedVisa.ToString("N2", Invariant), Margin = new Thickness(0, 0, 0, 8) });
            panel.Children.Add(new TextBlock { Text = UiText.T("الكاش المعدود", "Counted cash") });
            panel.Children.Add(cashBox);
            panel.Children.Add(new TextBlock { Text = UiText.T("الفيزا المعدودة", "Counted visa") });
            panel.Children.Add(visaBox);
            panel.Children.Add(diffText);
            panel.Children.Add(new TextBlock { Text = UiText.T("ملاحظة (اختياري)", "Note (optional)") });
            panel.Children.Add(noteBox);
            panel.Children.Add(errorText);
            panel.Children.Add(buttons);

            var dialog = new Window
            {
                Owner = owner,
                Title = UiText.T("إدخال الجرد", "Enter count"),
                Content = panel,
                Width = 460,
                SizeToContent = SizeToContent.Height,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                FlowDirection = owner.FlowDirection
            };
            okButton.Click += (_, __) =>
            {
                if (!TryAmount(cashBox.Text, out decimal _) || !TryAmount(visaBox.Text, out decimal _))
                {
                    errorText.Text = UiText.T("أدخل مبلغاً صحيحاً (صفر أو أكثر) للكاش والفيزا.", "Enter a valid amount (zero or more) for cash and visa.");
                    errorText.Visibility = Visibility.Visible;
                    return;
                }
                var confirm = MessageBox.Show(
                    dialog,
                    UiText.T("سيُقفل الجرد نهائياً ولا يمكن تعديله بعد الحفظ. متابعة؟", "The count will be final and cannot be changed after saving. Continue?"),
                    UiText.T("تأكيد الجرد", "Confirm count"),
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question,
                    MessageBoxResult.No);
                if (confirm == MessageBoxResult.Yes)
                    dialog.DialogResult = true;
            };
            dialog.Loaded += (_, __) => cashBox.Focus();

            if (dialog.ShowDialog() != true)
                return null;

            TryAmount(cashBox.Text, out var countedCash);
            TryAmount(visaBox.Text, out var countedVisa);
            return (countedCash, countedVisa, string.IsNullOrWhiteSpace(noteBox.Text) ? null : noteBox.Text.Trim());
        }
    }
}
