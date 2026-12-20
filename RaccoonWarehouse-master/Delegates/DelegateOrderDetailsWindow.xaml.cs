using RaccoonWarehouse.Application.Service.Delegates;
using RaccoonWarehouse.Core.Common;
using RaccoonWarehouse.Domain.Delegates;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Navigation;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

using RaccoonWarehouse.Helpers;
namespace RaccoonWarehouse.Delegates
{
    /// <summary>
    /// One field order with its lines and actions. Not a dialog: several orders can be open side by side,
    /// each in its own DI scope (own DbContext). Opening an order that is already open brings its window forward.
    /// </summary>
    public partial class DelegateOrderDetailsWindow : Window
    {
        private static readonly Dictionary<int, DelegateOrderDetailsWindow> OpenWindows = new();

        /// <summary>Raised after an action changes an order, so the orders list can refresh.</summary>
        public static event Action<int>? OrderChanged;

        private readonly IDelegateOperationsService _operations;
        private readonly IDelegateSetupService _setup;
        private int _orderId;
        private DelegateOrderRow? _order;

        public DelegateOrderDetailsWindow(IDelegateOperationsService operations, IDelegateSetupService setup)
        {
            _operations = operations;
            _setup = setup;
            InitializeComponent();
            UiText.ApplyWindow(this);
            Loaded += Window_Loaded;
            Closed += (_, _) => { if (OpenWindows.TryGetValue(_orderId, out var w) && ReferenceEquals(w, this)) OpenWindows.Remove(_orderId); };
        }

        public static void Open(int orderId)
        {
            if (OpenWindows.TryGetValue(orderId, out var existing))
            {
                if (existing.WindowState == WindowState.Minimized) existing.WindowState = WindowState.Normal;
                existing.Activate();
                return;
            }
            var window = ScopedWindowFactory.Create<DelegateOrderDetailsWindow>();
            window._orderId = orderId;
            window.Title = $"طلبية رقم {orderId}";
            OpenWindows[orderId] = window;
            window.Show();
        }

        private async void Window_Loaded(object sender, RoutedEventArgs e) => await SafeAsync(async () =>
        {
            var distributors = new List<DelegatePickerItem> { new(null, "بدون موزع") };
            distributors.AddRange((await BusyGuard.RunAsync(this, () => _setup.GetDelegateLookupAsync())).Select(d => new DelegatePickerItem(d.Id, d.Display)));
            DistributorCombo.ItemsSource = distributors;
            await ReloadAsync();
        });

        private async Task ReloadAsync()
        {
            _order = await BusyGuard.RunAsync(this, () => _operations.GetOrderAsync(_orderId));
            if (_order == null)
            {
                MessageBox.Show(UiText.T("الطلبية لم تعد موجودة.", "The order no longer exists."));
                Close();
                return;
            }
            var o = _order;
            HeaderText.Text = $"طلبية رقم {o.Id}";
            StatusText.Text = o.StatusText;
            DelegateValue.Text = o.DelegateName;
            CustomerValue.Text = o.CustomerName;
            DateValue.Text = o.CreatedDate.ToString("yyyy-MM-dd hh:mm tt");
            RequestedValue.Text = o.RequestedDate?.ToString("yyyy-MM-dd") ?? "—";
            ModeValue.Text = o.ModeText;
            PaymentValue.Text = o.PaymentText;
            DiscountValue.Text = $"{o.DiscountPercent:0.##}%";
            TotalValue.Text = o.EstimatedTotal.ToString("0.000");
            DistributorValue.Text = o.DistributorName ?? "—";
            InvoiceValue.Text = o.InvoiceNumber ?? "—";
            NotesValue.Text = string.IsNullOrWhiteSpace(o.Notes) ? "—" : o.Notes;
            DecisionValue.Text = string.IsNullOrWhiteSpace(o.DecisionNote) ? "—" : o.DecisionNote;
            DeliveryValue.Text = string.IsNullOrWhiteSpace(o.DeliveryNote) ? "—" : o.DeliveryNote;

            var lines = await BusyGuard.RunAsync(this, () => _operations.GetOrderLinesAsync(o.Id));
            LinesGrid.ItemsSource = lines;
            var gross = lines.Sum(l => l.Total);
            LinesSummary.Text = $"عدد الأصناف: {lines.Count}  —  قبل الخصم: {gross:0.000}  —  بعد الخصم {o.DiscountPercent:0.##}%: {gross * (1m - o.DiscountPercent / 100m):0.000}";

            DistributorCombo.SelectedItem = (DistributorCombo.ItemsSource as List<DelegatePickerItem>)?
                .FirstOrDefault(x => x.Id == o.AssignedDistributorId) ?? DistributorCombo.Items[0];

            // Only the actions that make sense for the current status (the service checks again).
            var s = o.Status;
            ApproveButton.IsEnabled = s == DelegateOrderStatus.Submitted;
            InvoiceButton.IsEnabled = s == DelegateOrderStatus.Approved;
            AssignButton.IsEnabled = s is not (DelegateOrderStatus.Delivered or DelegateOrderStatus.Rejected or DelegateOrderStatus.Cancelled);
            DeliveredButton.IsEnabled = FailedButton.IsEnabled = s is DelegateOrderStatus.Approved or DelegateOrderStatus.Invoiced or DelegateOrderStatus.DeliveryFailed;
            ReverseButton.IsEnabled = s == DelegateOrderStatus.DeliveryFailed && o.InvoiceId != null;
            RejectButton.IsEnabled = s is DelegateOrderStatus.Submitted or DelegateOrderStatus.Approved;
        }

        private int? DistributorId => (DistributorCombo.SelectedItem as DelegatePickerItem)?.Id;

        private Task RunAsync(Func<DelegateOrderRow, Task<(bool Success, string? Message)>> action) => SafeAsync(async () =>
        {
            if (_order == null) return;
            IsEnabled = false;
            try
            {
                var (success, message) = await action(_order);
                if (!string.IsNullOrWhiteSpace(message)) MessageBox.Show(this, message);
                if (success)
                {
                    NoteBox.Text = string.Empty;
                    OrderChanged?.Invoke(_orderId);
                }
                await ReloadAsync();
            }
            finally
            {
                IsEnabled = true;
            }
        });

        private static (bool, string?) Of(Result<bool> r) => (r.Success, r.Message);
        private static (bool, string?) Of(Result<string> r) => (r.Success, r.Message);

        private async void Approve_Click(object sender, RoutedEventArgs e) =>
            await RunAsync(async o => Of(await BusyGuard.RunAsync(this, () => _operations.ApproveOrderAsync(o.Id, DistributorId, NoteBox.Text))));

        private async void Reject_Click(object sender, RoutedEventArgs e) =>
            await RunAsync(async o => Of(await BusyGuard.RunAsync(this, () => _operations.RejectOrderAsync(o.Id, NoteBox.Text))));

        private async void Assign_Click(object sender, RoutedEventArgs e) =>
            await RunAsync(async o => Of(await BusyGuard.RunAsync(this, () => _operations.AssignDistributorAsync(o.Id, DistributorId))));

        private async void Invoice_Click(object sender, RoutedEventArgs e) =>
            await RunAsync(async o =>
            {
                if (MessageBox.Show(this, $"إصدار فاتورة للطلبية {o.Id} ({o.CustomerName})؟ ستُخصم الكميات من المخزون.", "تأكيد",
                        MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                    return (false, null);
                return Of(await BusyGuard.RunAsync(this, () => _operations.InvoiceOrderAsync(o.Id)));
            });

        private async void Delivered_Click(object sender, RoutedEventArgs e) =>
            await RunAsync(async o => Of(await BusyGuard.RunAsync(this, () => _operations.SetDeliveryAsync(o.Id, true, NoteBox.Text))));

        private async void Failed_Click(object sender, RoutedEventArgs e) =>
            await RunAsync(async o => Of(await BusyGuard.RunAsync(this, () => _operations.SetDeliveryAsync(o.Id, false, NoteBox.Text))));

        private async void Reverse_Click(object sender, RoutedEventArgs e) =>
            await RunAsync(async o =>
            {
                if (MessageBox.Show(this, $"عكس الطلبية {o.Id} بفاتورة مرتجع كاملة؟", "تأكيد",
                        MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                    return (false, null);
                return Of(await BusyGuard.RunAsync(this, () => _operations.ReverseFailedDeliveryAsync(o.Id)));
            });

        private async Task SafeAsync(Func<Task> action)
        {
            try
            {
                await action();
            }
            catch (Exception ex)
            {
                if (IsLoaded) MessageBox.Show(this, UiText.T("حدث خطأ: ", "Error: ") + ex.Message);
            }
        }
    }
}
