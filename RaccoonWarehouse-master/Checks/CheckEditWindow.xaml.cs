using RaccoonWarehouse.Domain.Checks.DTOs;
using RaccoonWarehouse.Helpers.Localization;
using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace RaccoonWarehouse.Invoices
{
    public partial class CheckEditWindow : Window
    {
        private readonly CheckWriteDto _check;
        private readonly bool _amountLocked;

        public CheckEditWindow(CheckWriteDto check, bool amountLocked = false)
        {

            InitializeComponent();
            _check = check;
            _amountLocked = amountLocked;
            Loaded += CheckEditWindow_Loaded;
        }

        public CheckWriteDto EditedCheck => _check;

        /// <summary>Saves the edited check; returns the error text, or null when it was saved.</summary>
        public Func<CheckWriteDto, System.Threading.Tasks.Task<string?>>? SaveHandler { get; set; }

        private void CheckEditWindow_Loaded(object sender, RoutedEventArgs e)
        {
            UiText.ApplyWindow(this);

            TitleText.Text = UiText.T("تعديل الشيك", "Edit Check");
            SubtitleText.Text = UiText.T(
                $"رقم الشيك: {_check.CheckNumber}",
                $"Check number: {_check.CheckNumber}");

            CheckNumberLabel.Text = UiText.T("رقم الشيك", "Check Number");
            BankNameLabel.Text = UiText.T("اسم البنك", "Bank Name");
            DueDateLabel.Text = UiText.T("تاريخ الاستحقاق", "Due Date");
            AmountLabel.Text = UiText.T("المبلغ", "Amount");
            NotesLabel.Text = UiText.T("ملاحظات", "Notes");

            SaveButton.Content = UiText.T("حفظ", "Save");
            CancelButton.Content = UiText.T("إلغاء", "Cancel");

            CheckNumberBox.Text = _check.CheckNumber;
            BankNameBox.Text = _check.BankName;
            CheckDueDatePicker.SelectedDate = _check.DueDate;
            CheckAmountBox.Text = _check.Amount.ToString("0.###", CultureInfo.CurrentCulture);
            CheckNotesBox.Text = _check.Notes ?? string.Empty;

            if (_amountLocked)
            {
                // The amount is posted in the source document's entry; it is changed there.
                CheckAmountBox.IsReadOnly = true;
                CheckAmountBox.Background = new SolidColorBrush(Color.FromRgb(0xEE, 0xF3, 0xF6));
                var lockHelp = CheckHelpTexts.AmountLocked;
                AmountLockHelp.SetHelp(lockHelp.Title, lockHelp.Text);
                AmountLockHelp.Visibility = Visibility.Visible;
            }
        }

        private async void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(CheckNumberBox.Text))
            {
                MessageBox.Show(
                    UiText.T("يرجى إدخال رقم الشيك.", "Please enter the check number."),
                    UiText.T("تنبيه", "Notice"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            var amount = _check.Amount;
            if (!_amountLocked &&
                (!decimal.TryParse(CheckAmountBox.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out amount) ||
                 amount <= 0))
            {
                MessageBox.Show(
                    UiText.T("يرجى إدخال مبلغ صالح للشيك.", "Please enter a valid check amount."),
                    UiText.T("تنبيه", "Notice"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            if (!CheckDueDatePicker.SelectedDate.HasValue)
            {
                MessageBox.Show(
                    UiText.T("يرجى اختيار تاريخ استحقاق الشيك.", "Please choose the check due date."),
                    UiText.T("تنبيه", "Notice"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            _check.CheckNumber = CheckNumberBox.Text.Trim();
            _check.BankName = string.IsNullOrWhiteSpace(BankNameBox.Text) ? "-" : BankNameBox.Text.Trim();
            _check.DueDate = CheckDueDatePicker.SelectedDate.Value;
            _check.Amount = amount;
            _check.Notes = string.IsNullOrWhiteSpace(CheckNotesBox.Text) ? null : CheckNotesBox.Text.Trim();
            _check.UpdatedDate = DateTime.Now;

            // Save while the window is still open: when the service refuses (a duplicate check
            // number, for example) the message is shown over this window and the entered values
            // stay, so the user can correct them. The window closes only after a successful save.
            if (SaveHandler != null)
            {
                SaveButton.IsEnabled = false;
                CancelButton.IsEnabled = false;
                _isSaving = true;
                string? error;
                try
                {
                    error = await SaveHandler(_check);
                }
                finally
                {
                    _isSaving = false;
                    SaveButton.IsEnabled = true;
                    CancelButton.IsEnabled = true;
                }

                if (error != null)
                {
                    MessageBox.Show(
                        this,
                        error,
                        UiText.T("خطأ", "Error"),
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                    return;
                }
            }

            DialogResult = true;
            Close();
        }

        private bool _isSaving;

        // The window must not close while a save is running: its result decides whether it closes.
        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            if (_isSaving)
                e.Cancel = true;
            base.OnClosing(e);
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
