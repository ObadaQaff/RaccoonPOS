using RaccoonWarehouse.Application.Service.Delegates;
using RaccoonWarehouse.Domain.Delegates;
using RaccoonWarehouse.Helpers.Localization;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

using RaccoonWarehouse.Helpers;
namespace RaccoonWarehouse.Delegates
{
    /// <summary>Shared "all / one" picker item for the delegate operation windows.</summary>
    public sealed record DelegatePickerItem(int? Id, string Name)
    {
        public override string ToString() => Name;
    }

    /// <summary>
    /// Orders list. Each order opens in its own DelegateOrderDetailsWindow (lines and actions),
    /// so several orders can be worked on at once; the list refreshes when one of them changes.
    /// </summary>
    public partial class DelegateOrdersWindow : Window
    {
        private readonly IDelegateOperationsService _operations;
        private readonly IDelegateSetupService _setup;

        public DelegateOrdersWindow(IDelegateOperationsService operations, IDelegateSetupService setup)
        {
            _operations = operations;
            _setup = setup;
            InitializeComponent();
            UiText.ApplyWindow(this);
            Loaded += Window_Loaded;
            DelegateOrderDetailsWindow.OrderChanged += OnOrderChanged;
            Closed += (_, _) => DelegateOrderDetailsWindow.OrderChanged -= OnOrderChanged;
        }

        private DelegateOrderRow? Selected => OrdersGrid.SelectedItem as DelegateOrderRow;

        private async void Window_Loaded(object sender, RoutedEventArgs e)
        {
            try
            {
                var statuses = new List<DelegatePickerItem> { new(null, "كل الحالات") };
                statuses.AddRange(Enum.GetValues<DelegateOrderStatus>().Select(s => new DelegatePickerItem((int)s, DelegateOperationsText.OrderStatus(s))));
                StatusCombo.ItemsSource = statuses;
                StatusCombo.SelectedIndex = 1;   // new orders first

                var all = new List<DelegatePickerItem> { new(null, "كل المندوبين") };
                all.AddRange((await BusyGuard.RunAsync(this, () => _setup.GetDelegateLookupAsync())).Select(d => new DelegatePickerItem(d.Id, d.Display)));
                DelegateCombo.ItemsSource = all;
                DelegateCombo.SelectedIndex = 0;

                await ReloadAsync();
            }
            catch (Exception ex)
            {
                MessageBox.Show(UiText.T("تعذر تحميل الطلبيات: ", "Failed to load orders: ") + ex.Message);
            }
        }

        private async Task ReloadAsync(int? selectId = null)
        {
            selectId ??= Selected?.Id;
            var status = (StatusCombo.SelectedItem as DelegatePickerItem)?.Id;
            var items = await BusyGuard.RunAsync(this, () => _operations.GetOrdersAsync(status.HasValue ? (DelegateOrderStatus)status.Value : null,
                (DelegateCombo.SelectedItem as DelegatePickerItem)?.Id, FromDate.SelectedDate, ToDate.SelectedDate));
            OrdersGrid.ItemsSource = items;
            OrdersGrid.SelectedItem = selectId is int id ? items.FirstOrDefault(x => x.Id == id) : null;
            SummaryText.Text = $"{items.Count} طلبية  —  الإجمالي: {items.Sum(x => x.EstimatedTotal):0.000}  —  افتح الطلبية بدبل كليك لعرض أصنافها وتنفيذ الإجراءات.";
        }

        private async void Refresh_Click(object sender, RoutedEventArgs e) => await SafeAsync(() => ReloadAsync());

        private async void OnOrderChanged(int orderId)
        {
            if (IsLoaded) await SafeAsync(() => ReloadAsync());
        }

        private void OpenSelected()
        {
            if (Selected is not { } order)
            {
                MessageBox.Show(UiText.T("اختر طلبية أولاً.", "Select an order first."));
                return;
            }
            try { DelegateOrderDetailsWindow.Open(order.Id); }
            catch (Exception ex) { MessageBox.Show(UiText.T("تعذر فتح الطلبية: ", "Failed to open the order: ") + ex.Message); }
        }

        private void Open_Click(object sender, RoutedEventArgs e) => OpenSelected();

        private void OrdersGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            // Only a double click on a row, not on the header or the scrollbar.
            if ((e.OriginalSource as DependencyObject) is { } source && ItemsControl.ContainerFromElement(OrdersGrid, source) is DataGridRow)
                OpenSelected();
        }

        private void OrdersGrid_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            OpenSelected();
        }

        private static async Task SafeAsync(Func<Task> action)
        {
            try
            {
                await action();
            }
            catch (Exception ex)
            {
                MessageBox.Show(UiText.T("حدث خطأ: ", "Error: ") + ex.Message);
            }
        }
    }
}
