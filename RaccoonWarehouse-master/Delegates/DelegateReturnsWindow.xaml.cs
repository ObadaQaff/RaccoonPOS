using RaccoonWarehouse.Application.Service.Delegates;
using RaccoonWarehouse.Domain.Delegates;
using RaccoonWarehouse.Helpers.Localization;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

using RaccoonWarehouse.Helpers;
namespace RaccoonWarehouse.Delegates
{
    public partial class DelegateReturnsWindow : Window
    {
        private readonly IDelegateOperationsService _operations;
        private readonly IDelegateSetupService _setup;

        public DelegateReturnsWindow(IDelegateOperationsService operations, IDelegateSetupService setup)
        {
            _operations = operations;
            _setup = setup;
            InitializeComponent();
            UiText.ApplyWindow(this);
            Loaded += Window_Loaded;
        }

        private async void Window_Loaded(object sender, RoutedEventArgs e) => await SafeAsync(async () =>
        {
            StatusCombo.ItemsSource = new List<DelegatePickerItem>
            {
                new(null, "كل الحالات"),
                new((int)DelegateReturnStatus.Submitted, "بانتظار القرار"),
                new((int)DelegateReturnStatus.Approved, "معتمد"),
                new((int)DelegateReturnStatus.Rejected, "مرفوض")
            };
            StatusCombo.SelectedIndex = 1;
            var all = new List<DelegatePickerItem> { new(null, "كل المندوبين") };
            all.AddRange((await BusyGuard.RunAsync(this, () => _setup.GetDelegateLookupAsync())).Select(d => new DelegatePickerItem(d.Id, d.Display)));
            DelegateCombo.ItemsSource = all;
            DelegateCombo.SelectedIndex = 0;
            await ReloadAsync();
        });

        private async Task ReloadAsync()
        {
            var status = (StatusCombo.SelectedItem as DelegatePickerItem)?.Id;
            ReturnsGrid.ItemsSource = await BusyGuard.RunAsync(this, () => _operations.GetReturnsAsync(
                status.HasValue ? (DelegateReturnStatus)status.Value : null, (DelegateCombo.SelectedItem as DelegatePickerItem)?.Id));
            LinesGrid.ItemsSource = null;
        }

        private async void Refresh_Click(object sender, RoutedEventArgs e) => await SafeAsync(ReloadAsync);

        private async void ReturnsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ReturnsGrid.SelectedItem is DelegateReturnRow row)
                await SafeAsync(async () => LinesGrid.ItemsSource = await BusyGuard.RunAsync(this, () => _operations.GetReturnLinesAsync(row.Id)));
        }

        private async void Approve_Click(object sender, RoutedEventArgs e) => await SafeAsync(async () =>
        {
            if (ReturnsGrid.SelectedItem is not DelegateReturnRow row) { MessageBox.Show("اختر مرتجعاً أولاً."); return; }
            if (MessageBox.Show($"اعتماد المرتجع {row.Id} وإنشاء فاتورة مرتجع للعميل {row.CustomerName}؟", "تأكيد",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;
            var result = await BusyGuard.RunAsync(this, () => _operations.ApproveReturnAsync(row.Id, NoteBox.Text));
            MessageBox.Show(result.Message ?? string.Empty);
            if (result.Success) { NoteBox.Text = string.Empty; await ReloadAsync(); }
        });

        private async void Reject_Click(object sender, RoutedEventArgs e) => await SafeAsync(async () =>
        {
            if (ReturnsGrid.SelectedItem is not DelegateReturnRow row) { MessageBox.Show("اختر مرتجعاً أولاً."); return; }
            var result = await BusyGuard.RunAsync(this, () => _operations.RejectReturnAsync(row.Id, NoteBox.Text));
            MessageBox.Show(result.Message ?? string.Empty);
            if (result.Success) { NoteBox.Text = string.Empty; await ReloadAsync(); }
        });

        private static async Task SafeAsync(Func<Task> action)
        {
            try { await action(); }
            catch (Exception ex) { MessageBox.Show(UiText.T("حدث خطأ: ", "Error: ") + ex.Message); }
        }
    }
}
