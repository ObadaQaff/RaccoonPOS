using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace RaccoonWarehouse.Helpers
{
    /// <summary>
    /// Keyboard behaviour for editable document grids (stock in / stock out),
    /// taken from the purchase invoice grid: typing starts editing the current cell,
    /// Up/Down moves to the same column on the adjacent row (committing first),
    /// and expiry dates can be typed and committed with Enter.
    /// </summary>
    public static class EditableDocumentGrid
    {
        public static void HandlePreviewKeyDown(DataGrid grid, IList items, KeyEventArgs e)
        {
            if (e.Key == Key.Enter
                && e.OriginalSource is DependencyObject dateSource
                && FindVisualParent<DatePicker>(dateSource) is DatePicker expiryDatePicker
                && TryCommitTypedDate(expiryDatePicker))
            {
                e.Handled = true;
                return;
            }

            if (e.KeyboardDevice.Modifiers == ModifierKeys.None
                && e.Key is Key.Up or Key.Down
                && grid.CurrentItem is object currentLine
                && grid.CurrentCell.Column is DataGridColumn currentColumn)
            {
                var currentIndex = items.IndexOf(currentLine);
                var targetIndex = currentIndex + (e.Key == Key.Up ? -1 : 1);

                // Commit the value before changing rows so CellEditEnding and
                // the binding update run for the cell the user just edited.
                grid.CommitEdit(DataGridEditingUnit.Cell, true);
                grid.CommitEdit(DataGridEditingUnit.Row, true);

                if (currentIndex >= 0 && targetIndex >= 0 && targetIndex < items.Count)
                {
                    var targetLine = items[targetIndex];
                    grid.SelectedItem = targetLine;
                    grid.CurrentCell = new DataGridCellInfo(targetLine, currentColumn);
                    grid.ScrollIntoView(targetLine, currentColumn);

                    grid.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (!grid.IsLoaded)
                            return;

                        grid.UpdateLayout();
                        grid.CurrentCell = new DataGridCellInfo(targetLine, currentColumn);
                        if (!currentColumn.IsReadOnly)
                            grid.BeginEdit();
                        grid.CurrentCell = new DataGridCellInfo(targetLine, currentColumn);

                        var row = grid.ItemContainerGenerator.ContainerFromItem(targetLine) as DataGridRow;
                        var cell = row == null ? null : FindGridCell(row, currentColumn);
                        if (cell == null)
                            return;

                        cell.Focus();
                        if (FindVisualChild<TextBox>(cell) is TextBox editor)
                        {
                            editor.Focus();
                            editor.SelectAll();
                        }
                        else if (FindVisualChild<DatePicker>(cell) is DatePicker datePicker)
                        {
                            datePicker.Focus();
                        }
                    }), DispatcherPriority.Input);
                }

                // Do not let the active TextBox move its caret instead of
                // moving to the adjacent line.
                e.Handled = true;
                return;
            }

            if (e.KeyboardDevice.Modifiers != ModifierKeys.None
                || !IsCellTypingKey(e.Key)
                || grid.CurrentCell.Column?.IsReadOnly != false)
                return;

            // Once a cell editor has focus, let the textbox handle subsequent
            // keystrokes normally (re-selecting would replace the previous digit).
            if (e.OriginalSource is TextBoxBase activeEditor && activeEditor.IsKeyboardFocusWithin)
                return;

            // Start editing as soon as the user begins typing in the selected cell.
            // Leave the key unhandled so the first character reaches the editor.
            grid.BeginEdit();

            if (e.OriginalSource is DependencyObject source)
            {
                var cell = FindVisualParent<DataGridCell>(source);
                if (cell != null)
                {
                    grid.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        var editor = FindVisualChild<TextBox>(cell);
                        if (editor != null)
                        {
                            editor.Focus();
                            editor.SelectAll();
                        }
                    }), DispatcherPriority.Input);
                }
            }
        }

        // ===================== Expiry date editor (same as the purchase invoice) =====================

        public static void OnDatePickerLoaded(DatePicker datePicker)
        {
            AttachDatePickerTextBox(datePicker);
            QueueDatePickerTextSelection(datePicker, DispatcherPriority.ContextIdle);
        }

        public static void OnDatePickerGotFocus(DatePicker datePicker)
        {
            AttachDatePickerTextBox(datePicker);
            QueueDatePickerTextSelection(datePicker, DispatcherPriority.Input);
        }

        public static void OnDatePickerLostFocus(DatePicker datePicker)
        {
            datePicker.ApplyTemplate();
            if (datePicker.Template.FindName("PART_TextBox", datePicker) is TextBox textBox &&
                DateInputParser.TryParse(textBox.Text, out var date))
            {
                datePicker.SelectedDate = date;
            }
        }

        private static void AttachDatePickerTextBox(DatePicker datePicker)
        {
            datePicker.ApplyTemplate();
            if (datePicker.Template.FindName("PART_TextBox", datePicker) is TextBox textBox)
            {
                textBox.PreviewKeyDown -= DatePickerTextBox_PreviewKeyDown;
                textBox.PreviewKeyDown += DatePickerTextBox_PreviewKeyDown;
            }
        }

        private static void DatePickerTextBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter || sender is not TextBox textBox)
                return;

            var datePicker = FindVisualParent<DatePicker>(textBox);
            if (datePicker == null || !TryCommitTypedDate(datePicker))
                return;

            e.Handled = true;
        }

        private static bool TryCommitTypedDate(DatePicker datePicker)
        {
            datePicker.ApplyTemplate();
            if (datePicker.Template.FindName("PART_TextBox", datePicker) is not TextBox textBox ||
                !DateInputParser.TryParse(textBox.Text, out var date))
                return false;

            datePicker.SelectedDate = date;
            datePicker.DisplayDate = date;
            textBox.Text = date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
            return true;
        }

        private static void QueueDatePickerTextSelection(DatePicker datePicker, DispatcherPriority priority)
        {
            datePicker.Dispatcher.BeginInvoke(
                new Action(() =>
                {
                    datePicker.ApplyTemplate();
                    if (datePicker.Template.FindName("PART_TextBox", datePicker) is TextBoxBase textBox)
                    {
                        if (!textBox.IsKeyboardFocusWithin)
                            textBox.Focus();

                        textBox.SelectAll();
                    }
                }),
                priority);
        }

        // ===================== Shared helpers =====================

        /// <summary>Same parsing as the purchase invoice: accepts Arabic/Persian digits and , or . as decimal separator.</summary>
        public static bool TryParseDecimal(string? text, out decimal value)
        {
            value = 0m;
            if (string.IsNullOrWhiteSpace(text))
                return false;

            return decimal.TryParse(
                NormalizeDecimalInput(text),
                NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture,
                out value);
        }

        private static string NormalizeDecimalInput(string text)
        {
            var mapped = new System.Text.StringBuilder(text.Length);
            foreach (var character in text.Trim())
            {
                if (character is >= '٠' and <= '٩')
                    mapped.Append((char)('0' + character - '٠'));
                else if (character is >= '۰' and <= '۹')
                    mapped.Append((char)('0' + character - '۰'));
                else if (character is '٫' or '،' or ',')
                    mapped.Append(',');
                else if (character == '٬')
                    mapped.Append(',');
                else if (character == '.')
                    mapped.Append('.');
                else if (!char.IsWhiteSpace(character))
                    mapped.Append(character);
            }

            var normalizedText = mapped.ToString();
            var lastComma = normalizedText.LastIndexOf(',');
            var lastDot = normalizedText.LastIndexOf('.');
            var decimalSeparator = lastComma > lastDot ? ',' : '.';
            var result = new System.Text.StringBuilder(normalizedText.Length);

            foreach (var character in normalizedText)
            {
                if (character is >= '0' and <= '9' || character == '-' || character == '+')
                    result.Append(character);
                else if (character == decimalSeparator && !result.ToString().Contains('.'))
                    result.Append('.');
            }

            return result.ToString();
        }

        private static bool IsCellTypingKey(Key key)
        {
            return key is Key.Back or Key.Delete or Key.Space
                or Key.Decimal or Key.Add or Key.Subtract or Key.Multiply or Key.Divide
                or Key.OemPlus or Key.OemMinus or Key.OemPeriod or Key.OemComma
                || key is >= Key.D0 and <= Key.D9
                || key is >= Key.NumPad0 and <= Key.NumPad9
                || key is >= Key.A and <= Key.Z;
        }

        private static DataGridCell? FindGridCell(DataGridRow row, DataGridColumn column)
        {
            var presenter = FindVisualChild<DataGridCellsPresenter>(row);
            if (presenter == null)
                return null;

            var indexedCell = presenter.ItemContainerGenerator.ContainerFromIndex(column.DisplayIndex) as DataGridCell;
            if (indexedCell?.Column == column)
                return indexedCell;

            return FindVisualChildren<DataGridCell>(presenter)
                .FirstOrDefault(cell => cell.Column == column);
        }

        private static T? FindVisualParent<T>(DependencyObject? child) where T : DependencyObject
        {
            while (child != null)
            {
                if (child is T match)
                    return match;
                child = VisualTreeHelper.GetParent(child);
            }

            return null;
        }

        private static T? FindVisualChild<T>(DependencyObject? parent) where T : DependencyObject
        {
            if (parent == null)
                return null;

            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T match)
                    return match;

                var nestedMatch = FindVisualChild<T>(child);
                if (nestedMatch != null)
                    return nestedMatch;
            }

            return null;
        }

        private static IEnumerable<T> FindVisualChildren<T>(DependencyObject parent) where T : DependencyObject
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T match)
                    yield return match;

                foreach (var nestedMatch in FindVisualChildren<T>(child))
                    yield return nestedMatch;
            }
        }
    }
}
