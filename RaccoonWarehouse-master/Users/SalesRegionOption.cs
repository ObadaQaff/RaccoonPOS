using RaccoonWarehouse.Application.Service.Delegates;
using RaccoonWarehouse.Domain.Enums;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace RaccoonWarehouse
{
    /// <summary>One entry of the "sales region" picker on the customer card (zones, then their regions indented).</summary>
    public sealed record SalesRegionOption(int? Id, string Name)
    {
        public override string ToString() => Name;

        private static readonly UserRole[] CustomerRoles =
            { UserRole.Customer, UserRole.Pharmacy, UserRole.PharmaceuticalWarehouse, UserRole.Doctor };

        /// <summary>
        /// Fills the picker and shows its panel. The panel stays hidden when there are no regions yet
        /// or the list cannot be read (delegates feature not set up), so the card works as before.
        /// </summary>
        public static async Task FillAsync(IDelegateSetupService setup, ComboBox combo, FrameworkElement panel, int? selectedId)
        {
            try
            {
                var regions = await setup.GetRegionsAsync(includeInactive: true);
                if (regions.Count == 0) return;

                var items = new List<SalesRegionOption> { new(null, "بدون منطقة") };
                items.AddRange(regions.Select(r => new SalesRegionOption(r.Id, r.DisplayName + (r.IsActive ? "" : " (معطّلة)"))));
                combo.ItemsSource = items;
                combo.SelectedItem = items.FirstOrDefault(x => x.Id == selectedId) ?? items[0];
                panel.Visibility = Visibility.Visible;
            }
            catch (Exception)
            {
                panel.Visibility = Visibility.Collapsed;
            }
        }

        /// <summary>The chosen region; only customer accounts (customer, pharmacy, drug warehouse, doctor) have one.</summary>
        public static int? SelectedFor(ComboBox combo, UserRole role) =>
            CustomerRoles.Contains(role) ? (combo.SelectedItem as SalesRegionOption)?.Id : null;
    }
}
