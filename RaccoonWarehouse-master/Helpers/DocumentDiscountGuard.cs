using System;
using System.Windows;
using System.Windows.Controls;
using RaccoonWarehouse.Helpers.Localization;

namespace RaccoonWarehouse.Helpers
{
    /// <summary>
    /// Refuses a document discount typed as an amount above the document total (purchase invoice,
    /// stock in, purchase order). Percentages and an amount equal to the total stay accepted.
    /// The check runs on leaving the box and on save, never on each key.
    /// </summary>
    public sealed class DocumentDiscountGuard
    {
        private readonly TextBox _box;
        private readonly Func<decimal> _getTotal;
        private readonly bool _totalIsBeforeTax;
        // The text to go back to when the new one is refused.
        private string _previousText;
        // A saved document that already had a discount above its total: not new input, so not refused.
        private string? _loadedTextAboveTotal;

        public DocumentDiscountGuard(TextBox box, Func<decimal> getTotal, bool totalIsBeforeTax)
        {
            _box = box;
            _getTotal = getTotal;
            _totalIsBeforeTax = totalIsBeforeTax;
            _previousText = box.Text;
            box.GotFocus += (_, _) => _previousText = box.Text;
        }

        /// <summary>Call after the screen itself filled or cleared the document (lines included).</summary>
        public void AcceptCurrent()
        {
            _previousText = _box.Text;
            _loadedTextAboveTotal = IsAboveTotal(out _, out _) ? _box.Text : null;
        }

        /// <summary>
        /// On leaving the box: true when the new amount was refused (message shown, previous text back).
        /// With no lines yet there is no total to compare with, so the check is left to the save.
        /// </summary>
        public bool RefuseOnLeave()
        {
            if (_box.IsReadOnly
                || _box.Text == _previousText
                || !IsAboveTotal(out var typedAmount, out var total)
                || total <= 0m)
                return false;

            ShowMessage(typedAmount, total);
            _box.Text = _previousText;
            return true;
        }

        /// <summary>
        /// On save (F2 saves without leaving the box, and lines may have been removed since):
        /// true when the amount is refused, with the focus put in the box.
        /// </summary>
        public bool RefuseOnSave()
        {
            if (_box.IsReadOnly
                || _box.Text == _loadedTextAboveTotal
                || !IsAboveTotal(out var typedAmount, out var total))
                return false;

            ShowMessage(typedAmount, total);
            if (_box.IsKeyboardFocusWithin)
                _box.Text = _previousText;
            _box.Focus();
            _box.SelectAll();
            return true;
        }

        private bool IsAboveTotal(out decimal typedAmount, out decimal total)
        {
            total = EditableDocumentGrid.DiscountLimit(_getTotal());
            return EditableDocumentGrid.IsDiscountAmountAboveTotal(_box.Text, total, out typedAmount);
        }

        private void ShowMessage(decimal typedAmount, decimal total)
        {
            MessageBox.Show(
                EditableDocumentGrid.DocumentDiscountAboveTotalMessage(typedAmount, total, _totalIsBeforeTax),
                UiText.T("تنبيه", "Notice"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }
}
