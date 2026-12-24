using RaccoonWarehouse.Application.Service.Checks;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Helpers.Localization;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;

namespace RaccoonWarehouse.Invoices
{
    /// <summary>A customer or supplier offered in the opening check window.</summary>
    public sealed record OpeningCheckParty(int Id, string Name, bool IsSupplier);

    /// <summary>Entry of a check that existed before the system was started (no source document).</summary>
    public partial class OpeningCheckWindow : Window
    {
        private readonly IReadOnlyList<OpeningCheckParty> _parties;

        public OpeningCheckWindow(IReadOnlyList<OpeningCheckParty> parties)
        {
            _parties = parties;
            InitializeComponent();
            Loaded += OpeningCheckWindow_Loaded;
        }

        /// <summary>The entered check; set when the window closes with Save.</summary>
        public OpeningCheckRequest? Request { get; private set; }

        private bool IsIssued => IssuedRadio.IsChecked == true;

        private void OpeningCheckWindow_Loaded(object sender, RoutedEventArgs e)
        {
            UiText.ApplyWindow(this);

            Title = UiText.T("شيك أول المدة", "Opening Check");
            TitleText.Text = UiText.T("شيك أول المدة", "Opening Check");
            SubtitleText.Text = UiText.T(
                "شيك كان موجودًا قبل بدء العمل على النظام",
                "A check that existed before the system was started");

            DirectionLabel.Text = UiText.T("نوع الشيك", "Check side");
            ReceivedRadio.Content = UiText.T("وارد من عميل", "Received from a customer");
            IssuedRadio.Content = UiText.T("صادر لمورد", "Issued to a supplier");
            CheckNumberLabel.Text = UiText.T("رقم الشيك", "Check Number");
            BankNameLabel.Text = UiText.T("اسم البنك", "Bank Name");
            DueDateLabel.Text = UiText.T("تاريخ الاستحقاق", "Due Date");
            AmountLabel.Text = UiText.T("المبلغ", "Amount");
            OpeningDateLabel.Text = UiText.T("تاريخ أول المدة", "Opening date");
            NotesLabel.Text = UiText.T("ملاحظات", "Notes");
            SaveButton.Content = UiText.T("حفظ", "Save");
            CancelButton.Content = UiText.T("إلغاء", "Cancel");

            DueDatePicker.SelectedDate = DateTime.Today;
            OpeningDatePicker.SelectedDate = DateTime.Today;

            // Raises Direction_Checked, which fills the party list.
            ReceivedRadio.IsChecked = true;
        }

        private void Direction_Checked(object sender, RoutedEventArgs e) => RefreshForDirection();

        private void RefreshForDirection()
        {
            if (PartyBox == null || PartyLabel == null || NoteText == null)
                return;

            var issued = IsIssued;
            PartyLabel.Text = issued ? UiText.T("المورد", "Supplier") : UiText.T("العميل", "Customer");
            PartyBox.ItemsSource = _parties.Where(x => x.IsSupplier == issued).ToList();
            PartyBox.SelectedItem = null;
            PartyBox.Text = string.Empty;
            NoteText.Text = issued
                ? UiText.T(
                    "يُسجَّل الشيك ضمن الشيكات الصادرة المستحقة بقيد أول المدة مقابل حساب رأس المال، ثم تتابعه من شاشة الشيكات: تصفية أو راجع. لا تُدخل رصيد الشيكات الصادرة مرة ثانية في شاشة الأرصدة الافتتاحية.",
                    "The check is recorded under issued checks payable with an opening entry against owner equity; then follow it up from the checks screen: cleared or bounced. Do not enter the issued checks balance again in the opening balances screen.")
                : UiText.T(
                    "يدخل الشيك صندوق الشيكات بقيد أول المدة مقابل حساب رأس المال، ثم تتابعه من شاشة الشيكات: إيداع، تصفية أو راجع. لا تُدخل رصيد صندوق الشيكات مرة ثانية في شاشة الأرصدة الافتتاحية.",
                    "The check goes into checks in hand with an opening entry against owner equity; then follow it up from the checks screen: deposit, cleared or bounced. Do not enter the checks in hand balance again in the opening balances screen.");
        }

        private void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            if (PartyBox.SelectedItem is not OpeningCheckParty party)
            {
                Warn(IsIssued
                    ? UiText.T("يرجى اختيار المورد من القائمة.", "Please choose the supplier from the list.")
                    : UiText.T("يرجى اختيار العميل من القائمة.", "Please choose the customer from the list."));
                return;
            }

            if (string.IsNullOrWhiteSpace(CheckNumberBox.Text))
            {
                Warn(UiText.T("يرجى إدخال رقم الشيك.", "Please enter the check number."));
                return;
            }

            if (!DueDatePicker.SelectedDate.HasValue)
            {
                Warn(UiText.T("يرجى اختيار تاريخ استحقاق الشيك.", "Please choose the check due date."));
                return;
            }

            if (!decimal.TryParse(CheckAmountBox.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out var amount) || amount <= 0)
            {
                Warn(UiText.T("يرجى إدخال مبلغ صالح للشيك.", "Please enter a valid check amount."));
                return;
            }

            if (!OpeningDatePicker.SelectedDate.HasValue)
            {
                Warn(UiText.T("يرجى اختيار تاريخ أول المدة.", "Please choose the opening date."));
                return;
            }

            if (OpeningDatePicker.SelectedDate.Value.Date > DateTime.Today)
            {
                Warn(UiText.T("تاريخ أول المدة لا يمكن أن يكون في المستقبل.", "The opening date cannot be in the future."));
                return;
            }

            Request = new OpeningCheckRequest
            {
                Direction = IsIssued ? CheckOpeningDirection.Issued : CheckOpeningDirection.Received,
                PartyUserId = party.Id,
                CheckNumber = CheckNumberBox.Text.Trim(),
                BankName = string.IsNullOrWhiteSpace(BankNameBox.Text) ? null : BankNameBox.Text.Trim(),
                DueDate = DueDatePicker.SelectedDate.Value,
                Amount = amount,
                OpeningDate = OpeningDatePicker.SelectedDate.Value,
                Notes = string.IsNullOrWhiteSpace(NotesBox.Text) ? null : NotesBox.Text.Trim()
            };

            DialogResult = true;
            Close();
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private static void Warn(string message)
        {
            MessageBox.Show(
                message,
                UiText.T("تنبيه", "Notice"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }
}
