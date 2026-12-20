using RaccoonWarehouse.Application.Service.Delegates;
using RaccoonWarehouse.Domain.Delegates;
using RaccoonWarehouse.Helpers.Localization;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

using RaccoonWarehouse.Helpers;
namespace RaccoonWarehouse.Delegates
{
    public partial class DelegateCashWindow : Window
    {
        private readonly IDelegateOperationsService _operations;
        private readonly IDelegateSetupService _setup;
        private bool _ready;

        public DelegateCashWindow(IDelegateOperationsService operations, IDelegateSetupService setup)
        {
            _operations = operations;
            _setup = setup;
            InitializeComponent();
            UiText.ApplyWindow(this);
            Loaded += Window_Loaded;
        }

        private int? DelegateId => (DelegateCombo.SelectedItem as DelegatePickerItem)?.Id;

        private async void Window_Loaded(object sender, RoutedEventArgs e)
        {
            await SafeAsync(async () =>
            {
                StatusCombo.ItemsSource = new List<DelegatePickerItem>
                {
                    new(null, "كل الحالات"),
                    new((int)DelegateCollectionStatus.Submitted, "بعهدة المندوب"),
                    new((int)DelegateCollectionStatus.Posted, "مرحّل"),
                    new((int)DelegateCollectionStatus.Rejected, "مرفوض")
                };
                StatusCombo.SelectedIndex = 1;
                var all = new List<DelegatePickerItem> { new(null, "كل المندوبين") };
                all.AddRange((await BusyGuard.RunAsync(this, () => _setup.GetDelegateLookupAsync())).Select(d => new DelegatePickerItem(d.Id, d.Display)));
                DelegateCombo.ItemsSource = all;
                DelegateCombo.SelectedIndex = 0;
                _ready = true;
                await ReloadAsync();
            });
        }

        private async Task ReloadAsync()
        {
            var status = (StatusCombo.SelectedItem as DelegatePickerItem)?.Id;
            CollectionsGrid.ItemsSource = await BusyGuard.RunAsync(this, () => _operations.GetCollectionsAsync(
                status.HasValue ? (DelegateCollectionStatus)status.Value : null, DelegateId, FromDate.SelectedDate, ToDate.SelectedDate));

            if (DelegateId is not int id)
            {
                CustodyText.Text = UiText.T("اختر مندوباً من القائمة لعرض عهدته.", "Select a delegate to see custody.");
                return;
            }
            var custody = await BusyGuard.RunAsync(this, () => _operations.GetCustodyAsync(id));
            var text = $"نقد بالعهدة: {custody.Cash:0.000}\nشيكات بالعهدة: {custody.Checks:0.000}\nعدد التحصيلات: {custody.Count}";
            if (custody.Limit is > 0) text += $"\nسقف العهدة: {custody.Limit:0.###}" + (custody.OverLimit ? "  ⚠ تجاوز السقف" : "");
            if (custody.RepSubmittedAt is DateTime at)
                text += $"\nالمندوب طلب الإقفال: {at:yyyy-MM-dd hh:mm tt}" + (string.IsNullOrWhiteSpace(custody.RepNote) ? "" : $" — {custody.RepNote}");
            CustodyText.Text = text;
            CountedBox.Text = custody.Cash.ToString("0.###", CultureInfo.InvariantCulture);
        }

        private async void Refresh_Click(object sender, RoutedEventArgs e) => await SafeAsync(ReloadAsync);

        private async void DelegateCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_ready) await SafeAsync(ReloadAsync);
        }

        private async void Post_Click(object sender, RoutedEventArgs e) => await SafeAsync(async () =>
        {
            if (CollectionsGrid.SelectedItem is not DelegateCollectionRow row) { MessageBox.Show("اختر تحصيلاً أولاً."); return; }
            var result = await BusyGuard.RunAsync(this, () => _operations.PostCollectionAsync(row.Id));
            MessageBox.Show(result.Message ?? string.Empty);
            if (result.Success) await ReloadAsync();
        });

        private async void Reject_Click(object sender, RoutedEventArgs e) => await SafeAsync(async () =>
        {
            if (CollectionsGrid.SelectedItem is not DelegateCollectionRow row) { MessageBox.Show("اختر تحصيلاً أولاً."); return; }
            var result = await BusyGuard.RunAsync(this, () => _operations.RejectCollectionAsync(row.Id, NoteBox.Text));
            MessageBox.Show(result.Message ?? string.Empty);
            if (result.Success) { NoteBox.Text = string.Empty; await ReloadAsync(); }
        });

        private async void CloseSettlement_Click(object sender, RoutedEventArgs e) => await SafeAsync(async () =>
        {
            if (DelegateId is not int id) { MessageBox.Show("اختر مندوباً من القائمة أولاً."); return; }
            if (!decimal.TryParse(CountedBox.Text.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var counted) &&
                !decimal.TryParse(CountedBox.Text.Trim(), NumberStyles.Number, CultureInfo.CurrentCulture, out counted))
            {
                MessageBox.Show("أدخل النقد المستلم كرقم صحيح.");
                return;
            }
            if (MessageBox.Show($"إقفال عهدة المندوب وترحيل كل تحصيلاته المعلقة؟ النقد المستلم: {counted:0.000}", "تأكيد",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;
            var result = await BusyGuard.RunAsync(this, () => _operations.CloseSettlementAsync(id, counted, SettlementNoteBox.Text));
            MessageBox.Show(result.Message ?? string.Empty);
            SettlementNoteBox.Text = string.Empty;
            await ReloadAsync();
        });

        private static async Task SafeAsync(Func<Task> action)
        {
            try { await action(); }
            catch (Exception ex) { MessageBox.Show(UiText.T("حدث خطأ: ", "Error: ") + ex.Message); }
        }
    }
}
