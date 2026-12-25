using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace RaccoonWarehouse.Helpers
{
    /// <summary>
    /// Keyboard use of the unit list in the point-of-sale grid and the product search windows:
    /// Down on the unit cell opens the list, and the keys pressed inside the open list
    /// (Up / Down, Enter, Esc) stay with it. The document grids have the same behaviour in
    /// EditableDocumentGrid.
    /// </summary>
    public static class UnitListKeyboard
    {
        /// <summary>The open unit list the key was pressed in, or null.</summary>
        public static ComboBox? FindOpenList(object? source, DataGridColumn unitColumn)
        {
            return FindList(source as DependencyObject) is ComboBox list
                && list.IsDropDownOpen
                && FindVisualParent<DataGridCell>(list)?.Column == unitColumn
                    ? list
                    : null;
        }

        /// <summary>Opens the list with the keyboard focus in it. False when there is nothing to choose from.</summary>
        public static bool Open(ComboBox list)
        {
            if (list.Items.Count <= 1)
                return false;

            if (!list.IsKeyboardFocusWithin)
                list.Focus();
            list.IsDropDownOpen = true;
            return true;
        }

        /// <summary>
        /// For the search windows, where the list is always shown in the cell. Returns true when the key
        /// belongs to the list or has opened it, so the grid must not use it.
        /// </summary>
        public static bool TryHandleKey(DataGrid grid, DataGridColumn unitColumn, KeyEventArgs e)
        {
            if (FindOpenList(e.OriginalSource, unitColumn) != null)
                return true;

            if (e.Key != Key.Down
                || e.KeyboardDevice.Modifiers != ModifierKeys.None
                || FindUnitCell(grid, unitColumn, e.OriginalSource as DependencyObject) is not DataGridCell cell
                || FindVisualChild<ComboBox>(cell) is not ComboBox list
                || !Open(list))
                return false;

            // A closed list that has the focus changes the unit on Left / Right, so once it closes
            // the focus goes back to its cell and the arrows move between the cells.
            void OnClosed(object? sender, EventArgs args)
            {
                list.DropDownClosed -= OnClosed;
                if (list.IsKeyboardFocusWithin)
                    cell.Focus();
            }

            list.DropDownClosed += OnClosed;
            e.Handled = true;
            return true;
        }

        // The focus is normally in the cell; after Enter moved the current cell it can still be on the grid.
        private static DataGridCell? FindUnitCell(DataGrid grid, DataGridColumn unitColumn, DependencyObject? source)
        {
            if (FindVisualParent<DataGridCell>(source) is DataGridCell focusedCell)
                return focusedCell.Column == unitColumn ? focusedCell : null;

            return grid.CurrentCell.Column == unitColumn
                ? FindVisualParent<DataGridCell>(unitColumn.GetCellContent(grid.CurrentCell.Item))
                : null;
        }

        // The items of an open list live in a popup, so the list is taken from the item itself.
        private static ComboBox? FindList(DependencyObject? element)
        {
            while (element != null)
            {
                if (element is ComboBox list)
                    return list;
                if (element is ComboBoxItem item)
                    return ItemsControl.ItemsControlFromItemContainer(item) as ComboBox;

                element = (element is Visual ? VisualTreeHelper.GetParent(element) : null)
                    ?? LogicalTreeHelper.GetParent(element);
            }

            return null;
        }

        private static T? FindVisualParent<T>(DependencyObject? element) where T : DependencyObject
        {
            while (element != null)
            {
                if (element is T match)
                    return match;
                element = element is Visual ? VisualTreeHelper.GetParent(element) : null;
            }

            return null;
        }

        private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T match)
                    return match;
                if (FindVisualChild<T>(child) is T nestedMatch)
                    return nestedMatch;
            }

            return null;
        }
    }
}
