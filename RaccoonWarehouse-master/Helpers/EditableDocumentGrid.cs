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
using RaccoonWarehouse.Helpers.Localization;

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
            // Down on the unit cell opens its list; keys pressed inside the open list belong to the list.
            if (TryHandleUnitCellKey(grid, e))
                return;

            // Enter moves to the next cell that accepts typing; Left / Right move to the adjacent one.
            // Either way the target cell is opened for editing.
            if (e.KeyboardDevice.Modifiers == ModifierKeys.None
                && e.Key is Key.Enter or Key.Left or Key.Right
                && TryMoveToEntryCell(grid, items, e))
            {
                e.Handled = true;
                return;
            }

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
                        // Opening the unit cell shows its list, so moving over it only selects the cell.
                        if (!currentColumn.IsReadOnly && !GetSkipInKeyboardEntry(currentColumn))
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

            // Focus and select now, before the typed character arrives. A deferred SelectAll ran
            // after the first digit, so the second digit overwrote it (10 became 0).
            // When the keyboard focus is not inside a cell (rows were rebuilt, or the grid itself has
            // the focus), fall back to the container of the current cell.
            if (((e.OriginalSource is DependencyObject source
                        ? FindVisualParent<DataGridCell>(source)
                        : null)
                    ?? FindCurrentCell(grid)) is DataGridCell typingCell
                && !FocusCellEditorIfNeeded(typingCell))
            {
                grid.Dispatcher.BeginInvoke(
                    new Action(() => FocusCellEditorIfNeeded(typingCell)),
                    DispatcherPriority.Input);
            }
        }

        // ===================== Enter and Left / Right arrows (same as the purchase invoice) =====================

        // Enter: commit the current cell, then move to the next cell that accepts typing (visible and
        // not read-only, in display order) and open it for editing; after the last such cell the
        // move continues on the first one of the next line, and on the last line the cell stays.
        // Left / Right: the same, to the nearest such cell on that side of the same line, and they
        // also stop on the unit cell, which Enter passes over; at the edge of the line the cell stays.
        // The arrow is left to the editor (caret movement) when the caret was placed inside the text.
        // Returns false when the key did not come from a grid cell, the grid is locked, or the
        // arrow belongs to the editor, so the caller keeps the previous behaviour.
        // useCurrentCell: when the keyboard focus is on the grid itself, start from its current cell.
        private static bool TryMoveToEntryCell(DataGrid grid, IList items, KeyEventArgs e, bool useCurrentCell = false)
        {
            if (grid.IsReadOnly
                || e.OriginalSource is not DependencyObject source
                || (FindVisualParent<DataGridCell>(source)
                    ?? (useCurrentCell && ReferenceEquals(source, grid) ? FindCurrentCell(grid) : null)) is not DataGridCell sourceCell
                || sourceCell.Column is not DataGridColumn column
                || sourceCell.DataContext is not object line
                || !items.Contains(line))
                return false;

            var isEnter = e.Key == Key.Enter;

            // Caret placed inside the text (mouse click, Home, partial selection): the arrow moves the caret.
            if (!isEnter
                && e.OriginalSource is TextBox activeEditor
                && activeEditor.Text.Length > 0
                && activeEditor.SelectionLength != activeEditor.Text.Length
                && (activeEditor.SelectionLength > 0 || activeEditor.CaretIndex != activeEditor.Text.Length))
                return false;

            var entryColumns = grid.Columns
                .Where(candidate => candidate.Visibility == Visibility.Visible
                    && !candidate.IsReadOnly
                    && (!isEnter || !GetSkipInKeyboardEntry(candidate)))
                .OrderBy(candidate => candidate.DisplayIndex)
                .ToList();
            if (entryColumns.Count == 0)
                return false;

            // In a right-to-left grid the Left arrow goes to the next column in display order.
            var towardsNext = isEnter
                || (e.Key == Key.Left) == (grid.FlowDirection == FlowDirection.RightToLeft);
            DataGridColumn? sideColumn = towardsNext
                ? entryColumns.FirstOrDefault(candidate => candidate.DisplayIndex > column.DisplayIndex)
                : entryColumns.LastOrDefault(candidate => candidate.DisplayIndex < column.DisplayIndex);

            // Edge of the line: an arrow stays in the cell; Enter continues on the next line (below).
            if (sideColumn == null && !isEnter)
                return true;

            // A typed date is committed first; an empty or invalid date is left to the DatePicker.
            if (FindVisualParent<DatePicker>(source) is DatePicker expiryDatePicker)
                TryCommitTypedDate(expiryDatePicker);

            // Commit before moving so CellEditEnding and the binding update run for this cell.
            if (!grid.CommitEdit(DataGridEditingUnit.Cell, true)
                || !grid.CommitEdit(DataGridEditingUnit.Row, true))
                return true;

            object targetLine = line;
            if (sideColumn == null)
            {
                var nextIndex = items.IndexOf(line) + 1;
                if (nextIndex <= 0 || nextIndex >= items.Count || items[nextIndex] is not object nextLine)
                    return true;

                targetLine = nextLine;
                sideColumn = entryColumns[0];
            }

            MoveToCell(grid, items, targetLine, sideColumn);
            return true;
        }

        /// <summary>
        /// Left / Right arrows of the product search windows, by the same rule as the document grids:
        /// move to the adjacent cell that accepts input and open it. Returns true when the key was used.
        /// </summary>
        public static bool TryHandleSideArrow(DataGrid grid, IList items, KeyEventArgs e)
        {
            if (e.Key is not (Key.Left or Key.Right)
                || e.KeyboardDevice.Modifiers != ModifierKeys.None
                || !TryMoveToEntryCell(grid, items, e, useCurrentCell: true))
                return false;

            e.Handled = true;
            return true;
        }

        /// <summary>
        /// Makes a cell the current one, opens it for editing when it accepts typing, and puts the
        /// keyboard focus in it. The edit of the previous cell must be committed before the call.
        /// </summary>
        public static void MoveToCell(DataGrid grid, IList items, object line, DataGridColumn column)
        {
            grid.SelectedItem = line;
            grid.CurrentCell = new DataGridCellInfo(line, column);
            grid.ScrollIntoView(line, column);

            grid.Dispatcher.BeginInvoke(
                new Action(() => OpenEntryCell(grid, items, line, column)),
                DispatcherPriority.Input);
        }

        /// <summary>
        /// Shows a product search window over a document. When it closes, the keyboard focus goes to the
        /// quantity of the last line that was added, open for editing, so the arrows and Enter work at
        /// once; when nothing was added it goes back to where it was.
        /// </summary>
        public static void ShowSearchDialog(Window searchWindow, DataGrid grid, IList items, DataGridColumn quantityColumn)
        {
            var linesBefore = new HashSet<object>(items.Cast<object>(), ReferenceEqualityComparer.Instance);
            var focusBefore = Keyboard.FocusedElement;

            searchWindow.ShowDialog();

            // After the owner window is active again and has restored its own focus.
            grid.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!grid.IsLoaded)
                    return;

                if (items.Cast<object>().LastOrDefault(line => !linesBefore.Contains(line)) is object addedLine)
                {
                    // The search can be opened (F1) while a cell is being edited.
                    if (grid.CommitEdit(DataGridEditingUnit.Cell, true)
                        && grid.CommitEdit(DataGridEditingUnit.Row, true))
                        MoveToCell(grid, items, addedLine, quantityColumn);
                }
                else if (focusBefore is FrameworkElement { IsLoaded: true, IsVisible: true, IsKeyboardFocusWithin: false })
                {
                    Keyboard.Focus(focusBefore);
                }
            }), DispatcherPriority.Input);
        }

        /// <summary>
        /// Fills the hint line under the lines grid of the purchase invoice, stock in and stock out
        /// screens: each shortcut is a colored key badge followed by what it does. Keep the list in
        /// step with the key handlers of these screens.
        /// </summary>
        public static void FillShortcutsHint(Panel panel, bool deleteRemovesLine)
        {
            var shortcuts = new List<(string Key, string Description)>
            {
                ("F1", UiText.T("إضافة منتج", "add product")),
                ("F2", UiText.T("حفظ", "save")),
                ("F3", UiText.T("بطاقة الصنف", "product card")),
                ("Enter", UiText.T("الخانة التالية", "next cell")),
                // In right-to-left text the first arrow is drawn on the right.
                (UiText.T("→ ←", "← →"), UiText.T("بين الخانات", "between cells")),
                ("↑ ↓", UiText.T("بين السطور", "between lines")),
                ("↓", UiText.T("على الوحدة يفتح قائمتها", "on the unit opens its list")),
                ("Esc", UiText.T("إلغاء تعديل الخانة", "cancel the cell edit"))
            };
            if (deleteRemovesLine)
                shortcuts.Add(("Delete", UiText.T("حذف السطر المحدد (والخانة غير مفتوحة للكتابة)", "remove the selected line (while no cell is being edited)")));

            panel.Children.Clear();
            var title = CreateHintText(UiText.T("الاختصارات:", "Shortcuts:"));
            title.FontWeight = FontWeights.Bold;
            title.Margin = new Thickness(0, 0, 10, 4);
            panel.Children.Add(title);

            foreach (var (key, description) in shortcuts)
            {
                var badge = new Border
                {
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(7, 1, 7, 2),
                    Margin = new Thickness(0, 0, 5, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock
                    {
                        Text = key,
                        FontSize = 12,
                        FontWeight = FontWeights.Bold,
                        Foreground = Brushes.White
                    }
                };
                badge.SetResourceReference(Border.BackgroundProperty, "Doc.AccentBrush");

                var item = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 14, 4) };
                item.Children.Add(badge);
                item.Children.Add(CreateHintText(description));
                panel.Children.Add(item);
            }
        }

        private static TextBlock CreateHintText(string text)
        {
            var textBlock = new TextBlock { Text = text, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            textBlock.SetResourceReference(TextBlock.ForegroundProperty, "AppTextBrush");
            return textBlock;
        }

        // Opens one grid cell for editing and puts the keyboard focus in its editor.
        // The unit cell is only selected: its list opens with the Down arrow.
        private static void OpenEntryCell(DataGrid grid, IList items, object line, DataGridColumn column)
        {
            if (!grid.IsLoaded || !items.Contains(line))
                return;

            grid.UpdateLayout();
            grid.CurrentCell = new DataGridCellInfo(line, column);
            if (!GetSkipInKeyboardEntry(column))
                grid.BeginEdit();
            grid.CurrentCell = new DataGridCellInfo(line, column);

            var row = grid.ItemContainerGenerator.ContainerFromItem(line) as DataGridRow;
            var cell = row == null ? null : FindGridCell(row, column);
            if (cell == null)
                return;

            if (GetSkipInKeyboardEntry(column))
            {
                cell.Focus();
                return;
            }

            if (FocusCellEditorIfNeeded(cell))
                return;

            if (FindVisualChild<DatePicker>(cell) is DatePicker datePicker)
                datePicker.Focus();
            else
                cell.Focus();
        }

        /// <summary>
        /// Keys on the unit cell (the column marked with SkipInKeyboardEntry) and inside its list.
        /// Down opens the list instead of moving to the line below; with a single unit there is nothing
        /// to choose, so the next Down moves on. While the list is open every key belongs to it (Up / Down
        /// to move, Enter to choose, Esc to close). Once it is closed, Enter and the other arrows move
        /// between the cells: the closed list would otherwise change the unit on each arrow.
        /// Returns true when the key needs nothing more from the grid.
        /// </summary>
        public static bool TryHandleUnitCellKey(DataGrid grid, KeyEventArgs e)
        {
            if (e.OriginalSource is not DependencyObject source)
                return false;

            // The items of an open list live in a popup, so no cell is found for them.
            var isInList = IsInsideComboBox(source);
            if (grid.IsReadOnly
                || FindVisualParent<DataGridCell>(source) is not DataGridCell cell
                || cell.Column is not DataGridColumn column
                || column.IsReadOnly
                || !GetSkipInKeyboardEntry(column))
                return isInList;

            var unitList = FindVisualChild<ComboBox>(cell);
            if (isInList && unitList?.IsDropDownOpen == true)
                return true;

            var hasModifiers = e.KeyboardDevice.Modifiers != ModifierKeys.None;
            if (e.Key == Key.Down && !hasModifiers)
            {
                if (!cell.IsEditing)
                {
                    // The list opens by itself when the cell enters edit mode and the units are loaded.
                    if (!grid.BeginEdit())
                        return false;

                    e.Handled = true;
                    return true;
                }

                // One unit only: Down goes to the line below.
                if (unitList?.Items.Count == 1)
                    return false;

                // No units yet means they are still loading; the list opens when they arrive.
                if (unitList?.Items.Count > 1)
                {
                    if (!unitList.IsKeyboardFocusWithin)
                        unitList.Focus();
                    unitList.IsDropDownOpen = true;
                }

                e.Handled = true;
                return true;
            }

            return isInList
                && (hasModifiers || e.Key is not (Key.Enter or Key.Left or Key.Right or Key.Up));
        }

        // Focuses the cell's text editor and selects its text, but only when the editor does not
        // already have the keyboard focus: selecting again after the user started typing would
        // make the next digit overwrite the first one. Returns false when the cell has no text
        // editor yet.
        private static bool FocusCellEditorIfNeeded(DataGridCell cell)
        {
            if (FindVisualChild<TextBox>(cell) is not TextBox editor)
                return false;

            if (!editor.IsKeyboardFocusWithin)
            {
                editor.Focus();
                editor.SelectAll();
            }

            return true;
        }

        // ===================== Row refresh without rebuilding the rows =====================

        /// <summary>
        /// Set on the unit list column: Enter passes over it, the Left / Right arrows stop on it
        /// without opening it, and the Down arrow opens the list (see TryHandleUnitCellKey).
        /// </summary>
        public static readonly DependencyProperty SkipInKeyboardEntryProperty =
            DependencyProperty.RegisterAttached(
                "SkipInKeyboardEntry",
                typeof(bool),
                typeof(EditableDocumentGrid),
                new PropertyMetadata(false));

        public static bool GetSkipInKeyboardEntry(DependencyObject column)
        {
            return (bool)column.GetValue(SkipInKeyboardEntryProperty);
        }

        public static void SetSkipInKeyboardEntry(DependencyObject column, bool value)
        {
            column.SetValue(SkipInKeyboardEntryProperty, value);
        }

        /// <summary>
        /// Re-reads the displayed values of one line (line total, unit name, prices) from the line
        /// object. The line DTO raises no change notifications, and Items.Refresh() rebuilds every
        /// row, which closes the cell that Enter has just opened and takes the keyboard focus out
        /// of the grid. This touches only the text blocks of that row; the open editor is left alone.
        /// </summary>
        public static void RefreshRowCells(DataGrid grid, object line)
        {
            if (grid.ItemContainerGenerator.ContainerFromItem(line) is not DataGridRow row)
                return;

            foreach (var textBlock in FindVisualChildren<TextBlock>(row))
                textBlock.GetBindingExpression(TextBlock.TextProperty)?.UpdateTarget();
        }

        /// <summary>
        /// Items.Refresh() is not allowed while a cell or a row is being edited, and with Enter
        /// navigation a cell is normally open. Close the edit first, then rebuild the rows.
        /// </summary>
        public static void RefreshItems(DataGrid grid)
        {
            if (!grid.CommitEdit(DataGridEditingUnit.Cell, true)
                || !grid.CommitEdit(DataGridEditingUnit.Row, true))
            {
                grid.CancelEdit(DataGridEditingUnit.Cell);
                grid.CancelEdit(DataGridEditingUnit.Row);
            }

            grid.Items.Refresh();
        }

        // The drop-down items live in a popup, so the walk continues through the logical parent
        // where there is no visual one.
        private static bool IsInsideComboBox(DependencyObject? element)
        {
            while (element != null)
            {
                if (element is ComboBox or ComboBoxItem)
                    return true;

                element = (element is Visual ? VisualTreeHelper.GetParent(element) : null)
                    ?? LogicalTreeHelper.GetParent(element);
            }

            return false;
        }

        private static DataGridCell? FindCurrentCell(DataGrid grid)
        {
            if (grid.CurrentCell.Column is not DataGridColumn column
                || grid.CurrentItem is not object line
                || grid.ItemContainerGenerator.ContainerFromItem(line) is not DataGridRow row)
                return null;

            return FindGridCell(row, column);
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

        /// <summary>
        /// The discount rule of the purchase invoice, shared with stock-in: "10%" is a direct percentage
        /// (0 to 100) of the base amount, anything else is an amount; empty means no discount. The
        /// resulting amount never exceeds the base amount.
        /// </summary>
        public static bool TryParseDiscount(
            string? rawInput,
            decimal baseAmount,
            out decimal amount,
            out bool isPercentage,
            out decimal percentage)
        {
            amount = 0m;
            isPercentage = false;
            percentage = 0m;

            var raw = rawInput?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(raw))
                return true;

            // '\u066A' is the Arabic percent sign; without it "10٪" was read as the amount 10.
            isPercentage = raw.EndsWith("%", StringComparison.Ordinal) || raw.EndsWith("\u066A", StringComparison.Ordinal);
            var numericInput = isPercentage ? raw[..^1].Trim() : raw;
            if (!TryParseDecimal(numericInput, out var value) || value < 0m)
                return false;

            if (isPercentage)
            {
                if (value > 100m)
                    return false;

                percentage = value;
                amount = Math.Round(
                    Math.Max(0m, baseAmount) * value / 100m,
                    3,
                    MidpointRounding.AwayFromZero);
            }
            else
            {
                amount = value;
            }

            amount = Math.Clamp(amount, 0m, Math.Max(0m, baseAmount));
            return true;
        }

        /// <summary>
        /// True when the discount was typed as an amount (not a percentage) larger than the total it is
        /// taken from. TryParseDiscount caps such an amount, so the screens use this to refuse it.
        /// </summary>
        public static bool IsDiscountAmountAboveTotal(string? rawInput, decimal total, out decimal typedAmount)
        {
            return TryParseDecimal(rawInput, out typedAmount)
                && !rawInput!.Contains('%')
                && !rawInput.Contains('\u066A')
                && typedAmount > total;
        }

        /// <summary>
        /// The message for a discount typed as a percentage above 100%, which TryParseDiscount refuses.
        /// Null for any other input, so the screen shows its own message.
        /// </summary>
        public static string? PercentageAboveHundredMessage(string? rawInput)
        {
            var raw = rawInput?.Trim() ?? string.Empty;
            if (!raw.EndsWith('%') && !raw.EndsWith('\u066A'))
                return null;
            if (!TryParseDecimal(raw[..^1].Trim(), out var percentage) || percentage <= 100m)
                return null;

            var typed = percentage.ToString("G29", CultureInfo.InvariantCulture);
            return UiText.T(
                $"نسبة الخصم {typed}% أكبر من 100%. اكتب نسبة من 0% إلى 100%.",
                $"The discount percentage {typed}% is greater than 100%. Enter a percentage from 0% to 100%.");
        }

        /// <summary>Line discount above the line total, refused.</summary>
        public static string LineDiscountAboveTotalMessage(decimal typedAmount, decimal lineTotal)
        {
            var typed = typedAmount.ToString("0.000", CultureInfo.InvariantCulture);
            var total = lineTotal.ToString("0.000", CultureInfo.InvariantCulture);
            return UiText.T(
                $"الخصم {typed} أكبر من إجمالي السطر {total}. اكتب مبلغ أقل، أو نسبة مثل 10%.",
                $"The discount {typed} is greater than the line total {total}. Enter a smaller amount, or a percentage such as 10%.");
        }

        /// <summary>Document discount above the document total, refused.</summary>
        public static string DocumentDiscountAboveTotalMessage(decimal typedAmount, decimal documentTotal, bool beforeTax)
        {
            var typed = typedAmount.ToString("0.000", CultureInfo.InvariantCulture);
            var total = documentTotal.ToString("0.000", CultureInfo.InvariantCulture);
            var name = beforeTax ? "إجمالي المستند قبل الضريبة" : "إجمالي المستند";
            var englishName = beforeTax ? "document total before tax" : "document total";
            return UiText.T(
                $"الخصم {typed} أكبر من {name} {total}. اكتب مبلغ أقل، أو نسبة مثل 10%.",
                $"The discount {typed} is greater than the {englishName} {total}. Enter a smaller amount, or a percentage such as 10%.");
        }

        /// <summary>
        /// The highest amount accepted as a discount: the total, or the total as it is shown (3 decimals)
        /// when that is a little higher, so typing the shown total is never refused.
        /// </summary>
        public static decimal DiscountLimit(decimal total)
        {
            return Math.Max(total, Math.Round(total, 3, MidpointRounding.AwayFromZero));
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
