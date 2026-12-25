using RaccoonWarehouse.Domain.Settings;
using System.Windows;
using System.Windows.Controls;

namespace RaccoonWarehouse.Helpers
{
    /// <summary>
    /// One rule for every warehouse field: hidden when the business has one warehouse,
    /// and it starts on this computer's warehouse.
    /// </summary>
    public static class WarehousePicker
    {
        /// <summary>Call once, right after the field's items are loaded.</summary>
        public static void Apply(ComboBox picker)
        {
            if (!WarehouseProfile.MultiWarehouse)
                Hide(picker);
            SelectCurrent(picker);
        }

        /// <summary>Use instead of clearing the field when a form is reset.</summary>
        public static void Reset(ComboBox picker)
        {
            picker.SelectedIndex = -1;
            SelectCurrent(picker);
        }

        private static void SelectCurrent(ComboBox picker)
        {
            if (picker.SelectedValue == null && WarehouseProfile.CurrentWarehouseId is int warehouseId)
                picker.SelectedValue = warehouseId;
        }

        private static void Hide(ComboBox picker)
        {
            // In every screen the field sits in a small panel with its label only.
            if (picker.Parent is not FrameworkElement holder)
            {
                picker.Visibility = Visibility.Collapsed;
                return;
            }

            holder.Visibility = Visibility.Collapsed;

            // A field that owns a grid column gives the width back to its neighbours.
            if (holder.Parent is Grid grid)
            {
                var column = Grid.GetColumn(holder);
                if (column >= 0 && column < grid.ColumnDefinitions.Count)
                    grid.ColumnDefinitions[column].Width = new GridLength(0);
            }
        }
    }
}
