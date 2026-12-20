using RaccoonWarehouse.Application.Service.Checks;
using RaccoonWarehouse.Helpers.Localization;
using System;
using System.Windows;

namespace RaccoonWarehouse
{
    /// <summary>
    /// Confirms a check status change: explains the step, shows the journal entry
    /// that will be posted and lets the user pick the actual movement date.
    /// </summary>
    public partial class CheckStatusChangeWindow : Window
    {
        private readonly CheckStatusChangePreview _preview;

        public CheckStatusChangeWindow(CheckStatusChangePreview preview)
        {
            _preview = preview;
            InitializeComponent();
            UiText.ApplyWindow(this);
            ApplyContent();
        }

        public DateTime MovementDate { get; private set; } = DateTime.Today;

        private void ApplyContent()
        {
            var title = CheckHelpTexts.ActionTitle(_preview.TargetStatus);
            Title = title;
            TitleText.Text = title;

            var bank = string.IsNullOrWhiteSpace(_preview.BankName) || _preview.BankName.Trim() == "-"
                ? string.Empty
                : UiText.T($" | البنك: {_preview.BankName}", $" | Bank: {_preview.BankName}");
            CheckInfoText.Text = UiText.T(
                $"شيك رقم {_preview.CheckNumber}{bank} | المبلغ: {_preview.Amount:N2} | الاستحقاق: {_preview.DueDate:yyyy-MM-dd}",
                $"Check #{_preview.CheckNumber}{bank} | Amount: {_preview.Amount:N2} | Due: {_preview.DueDate:yyyy-MM-dd}");
            DirectionText.Text = UiText.T(
                $"{CheckHelpTexts.DirectionName(_preview.IsIssued)} | الحالة: {CheckHelpTexts.StatusName(_preview.CurrentStatus)} ← {CheckHelpTexts.StatusName(_preview.TargetStatus)}",
                $"{CheckHelpTexts.DirectionName(_preview.IsIssued)} | Status: {CheckHelpTexts.StatusName(_preview.CurrentStatus)} → {CheckHelpTexts.StatusName(_preview.TargetStatus)}");

            ExplanationTitleText.Text = UiText.T("ماذا يعني هذا؟", "What does this mean?");
            ExplanationText.Text = CheckHelpTexts.ActionExplanation(
                _preview.TargetStatus, _preview.IsIssued, _preview.CurrentStatus);

            JournalTitleText.Text = UiText.T("القيد الذي سيُرحّل", "Journal entry to be posted");
            if (_preview.HasJournal)
            {
                DebitLabelText.Text = UiText.T("مدين", "Debit");
                CreditLabelText.Text = UiText.T("دائن", "Credit");
                DebitAccountText.Text = FormatAccount(_preview.DebitAccountCode, _preview.DebitAccountNameAr, _preview.DebitAccountNameEn);
                CreditAccountText.Text = FormatAccount(_preview.CreditAccountCode, _preview.CreditAccountNameAr, _preview.CreditAccountNameEn);
                DebitAmountText.Text = _preview.Amount.ToString("N2");
                CreditAmountText.Text = _preview.Amount.ToString("N2");
            }
            else
            {
                JournalGrid.Visibility = Visibility.Collapsed;
                NoJournalText.Visibility = Visibility.Visible;
                NoJournalText.Text = CheckHelpTexts.NoJournalNote;
            }

            MovementDateLabelText.Text = UiText.T("تاريخ الحركة", "Movement date");
            var movementHelp = CheckHelpTexts.MovementDate;
            MovementDateHelp.SetHelp(movementHelp.Title, movementHelp.Text);
            MovementDatePicker.SelectedDate = DateTime.Today;
            MovementDatePicker.DisplayDateEnd = DateTime.Today;

            ConfirmButton.Content = UiText.T("تأكيد وترحيل", "Confirm and post");
            CancelButton.Content = UiText.T("تراجع", "Back");
        }

        private static string FormatAccount(string? code, string? nameAr, string? nameEn)
        {
            var name = UiText.T(nameAr ?? string.Empty, nameEn ?? string.Empty);
            if (string.IsNullOrWhiteSpace(name))
                name = nameAr ?? nameEn ?? string.Empty;

            return string.IsNullOrWhiteSpace(code) ? name : $"{name} ({code})";
        }

        private void ConfirmButton_Click(object sender, RoutedEventArgs e)
        {
            var selected = MovementDatePicker.SelectedDate;
            if (!selected.HasValue)
            {
                MessageBox.Show(
                    UiText.T("يرجى اختيار تاريخ الحركة.", "Please choose the movement date."),
                    UiText.T("تنبيه", "Notice"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            if (selected.Value.Date > DateTime.Today)
            {
                MessageBox.Show(
                    CheckHelpTexts.RuleMessage(CheckRuleError.FutureMovementDate),
                    UiText.T("تنبيه", "Notice"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            MovementDate = selected.Value.Date;
            DialogResult = true;
            Close();
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
