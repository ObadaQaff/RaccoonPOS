using RaccoonWarehouse.Application.Service.Delegates;
using RaccoonWarehouse.Application.Service.Warehouses;
using RaccoonWarehouse.Domain.Delegates;
using RaccoonWarehouse.Helpers.Localization;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

using RaccoonWarehouse.Helpers;
namespace RaccoonWarehouse.Delegates
{
    public sealed class DelegateVanDraftLine
    {
        public int ProductUnitId { get; set; }
        public string Display { get; set; } = string.Empty;
        public decimal Quantity { get; set; }
    }

    public partial class DelegateVanStockWindow : Window
    {
        private readonly IDelegateOperationsService _operations;
        private readonly IDelegateSetupService _setup;
        private readonly IWarehouseService _warehouses;
        private readonly ObservableCollection<DelegateVanDraftLine> _lines = new();

        public DelegateVanStockWindow(IDelegateOperationsService operations, IDelegateSetupService setup, IWarehouseService warehouses)
        {
            _operations = operations;
            _setup = setup;
            _warehouses = warehouses;
            InitializeComponent();
            UiText.ApplyWindow(this);
            LinesGrid.ItemsSource = _lines;
            Loaded += Window_Loaded;
        }

        private int? VanId => VanCombo.SelectedValue is int id ? id : null;

        private async void Window_Loaded(object sender, RoutedEventArgs e) => await SafeAsync(async () =>
        {
            var delegates = new List<DelegatePickerItem> { new(null, "بدون تحديد") };
            delegates.AddRange((await BusyGuard.RunAsync(this, () => _setup.GetDelegateLookupAsync())).Select(d => new DelegatePickerItem(d.Id, d.Display)));
            DelegateCombo.ItemsSource = delegates;
            DelegateCombo.SelectedIndex = 0;

            var warehouses = (await BusyGuard.RunAsync(this, () => _warehouses.GetAllAsync())).Data ?? new();
            VanCombo.ItemsSource = warehouses;
            if (warehouses.Count > 0) VanCombo.SelectedIndex = 0;   // fires SelectionChanged → loads the balance
        });

        private async Task ReloadAsync()
        {
            BalanceGrid.ItemsSource = VanId is int id ? await BusyGuard.RunAsync(this, () => _operations.GetVanStockAsync(id)) : null;
        }

        private async void VanCombo_SelectionChanged(object sender, SelectionChangedEventArgs e) => await SafeAsync(ReloadAsync);

        private async void Search_Click(object sender, RoutedEventArgs e) => await SearchAsync();

        private async void SearchBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) await SearchAsync();
        }

        private Task SearchAsync() => SafeAsync(async () =>
        {
            var items = await BusyGuard.RunAsync(this, () => _operations.SearchProductUnitsAsync(SearchBox.Text));
            ProductCombo.ItemsSource = items;
            if (items.Count > 0) ProductCombo.SelectedIndex = 0;
            else MessageBox.Show("لا توجد أصناف مطابقة.");
        });

        private void AddLine_Click(object sender, RoutedEventArgs e)
        {
            if (ProductCombo.SelectedItem is not DelegateProductUnitOption option)
            {
                MessageBox.Show("ابحث عن الصنف واختره أولاً.");
                return;
            }
            var text = QuantityBox.Text.Trim();
            if ((!decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var quantity) &&
                 !decimal.TryParse(text, NumberStyles.Number, CultureInfo.CurrentCulture, out quantity)) || quantity <= 0)
            {
                MessageBox.Show("أدخل كمية أكبر من صفر.");
                return;
            }

            var existing = _lines.FirstOrDefault(l => l.ProductUnitId == option.ProductUnitId);
            if (existing != null)
            {
                existing.Quantity += quantity;
                LinesGrid.Items.Refresh();
            }
            else
            {
                _lines.Add(new DelegateVanDraftLine { ProductUnitId = option.ProductUnitId, Display = option.Display, Quantity = quantity });
            }
            QuantityBox.Text = string.Empty;
        }

        private void RemoveLine_Click(object sender, RoutedEventArgs e)
        {
            if (LinesGrid.SelectedItem is DelegateVanDraftLine line) _lines.Remove(line);
        }

        private async void Load_Click(object sender, RoutedEventArgs e) => await PostAsync(DelegateVanMovementType.Load);

        private async void Unload_Click(object sender, RoutedEventArgs e) => await PostAsync(DelegateVanMovementType.Unload);

        private Task PostAsync(DelegateVanMovementType type) => SafeAsync(async () =>
        {
            if (VanId is not int van) { MessageBox.Show("اختر السيارة أولاً."); return; }
            if (_lines.Count == 0) { MessageBox.Show("أضف صنفاً واحداً على الأقل."); return; }

            var result = await BusyGuard.RunAsync(this, () => _operations.AddVanMovementAsync(van, (DelegateCombo.SelectedItem as DelegatePickerItem)?.Id, type,
                _lines.Select(l => new DelegateVanLoadLine { ProductUnitId = l.ProductUnitId, Quantity = l.Quantity }).ToList(), NoteBox.Text));
            MessageBox.Show(result.Message ?? (result.Success ? "تم الحفظ." : "تعذر الحفظ."));
            if (!result.Success) return;
            _lines.Clear();
            NoteBox.Text = string.Empty;
            await ReloadAsync();
        });

        private static async Task SafeAsync(Func<Task> action)
        {
            try { await action(); }
            catch (Exception ex) { MessageBox.Show(UiText.T("حدث خطأ: ", "Error: ") + ex.Message); }
        }
    }
}
