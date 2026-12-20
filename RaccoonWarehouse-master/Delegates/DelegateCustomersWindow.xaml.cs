using RaccoonWarehouse.Application.Service.Delegates;
using RaccoonWarehouse.Domain.Delegates.DTOs;
using RaccoonWarehouse.Helpers.Localization;
using System;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

using RaccoonWarehouse.Helpers;
namespace RaccoonWarehouse.Delegates
{
    public partial class DelegateCustomersWindow : Window
    {
        private readonly IDelegateSetupService _setup;
        private int? _initialDelegateId;
        private ICollectionView? _availableView;
        private bool _loading;

        public DelegateCustomersWindow(IDelegateSetupService setup)
        {
            _setup = setup;
            InitializeComponent();
            UiText.ApplyWindow(this);
            Loaded += Window_Loaded;
        }

        /// <summary>Optional: open directly on one delegate (from the delegates table).</summary>
        public void Initialize(int? delegateId) => _initialDelegateId = delegateId;

        private int? SelectedDelegateId => DelegateComboBox.SelectedValue is int id ? id : null;

        private async void Window_Loaded(object sender, RoutedEventArgs e)
        {
            try
            {
                var delegates = await BusyGuard.RunAsync(this, () => _setup.GetDelegateLookupAsync());
                DelegateComboBox.ItemsSource = delegates;
                if (delegates.Count == 0)
                {
                    MessageBox.Show(UiText.T("لا يوجد مندوبون بعد.", "There are no delegates yet."));
                    return;
                }

                // Selecting fires SelectionChanged, which loads both lists.
                DelegateComboBox.SelectedValue = _initialDelegateId is int id && delegates.Any(d => d.Id == id) ? id : delegates[0].Id;
            }
            catch (Exception ex)
            {
                MessageBox.Show(UiText.T("تعذر تحميل المندوبين: ", "Failed to load delegates: ") + ex.Message);
            }
        }

        private async void DelegateComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e) => await ReloadAsync();

        private async Task ReloadAsync()
        {
            if (SelectedDelegateId is not int id || _loading) return;
            _loading = true;
            try
            {
                var assigned = await BusyGuard.RunAsync(this, () => _setup.GetCustomersAsync(id));
                AssignedGrid.ItemsSource = assigned;
                AssignedCountText.Text = UiText.T($"({assigned.Count} عميل)", $"({assigned.Count} customers)");

                var available = await BusyGuard.RunAsync(this, () => _setup.GetAssignableCustomersAsync(id));
                _availableView = CollectionViewSource.GetDefaultView(available);
                _availableView.Filter = FilterAvailable;
                AvailableGrid.ItemsSource = _availableView;
            }
            catch (Exception ex)
            {
                MessageBox.Show(UiText.T("تعذر تحميل العملاء: ", "Failed to load customers: ") + ex.Message);
            }
            finally
            {
                _loading = false;
            }

            // The user switched delegate while we were loading: load the new one.
            if (SelectedDelegateId is int current && current != id)
                await ReloadAsync();
        }

        // Filtering is in memory: no database query while typing.
        private bool FilterAvailable(object item)
        {
            var search = SearchBox.Text?.Trim();
            if (string.IsNullOrEmpty(search)) return true;
            return item is DelegateCustomerDto c
                && (c.CustomerName.Contains(search, StringComparison.OrdinalIgnoreCase)
                    || (c.PhoneNumber?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false));
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => _availableView?.Refresh();

        private async void Add_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedDelegateId is not int id) return;
            var ids = AvailableGrid.SelectedItems.OfType<DelegateCustomerDto>().Select(x => x.CustomerId).ToList();
            if (ids.Count == 0)
            {
                MessageBox.Show(UiText.T("اختر عميلاً واحداً على الأقل من قائمة العملاء غير المرتبطين.", "Select at least one customer."));
                return;
            }

            var result = await BusyGuard.RunAsync(this, () => _setup.AssignCustomersAsync(id, ids));
            if (!result.Success)
            {
                MessageBox.Show(result.Message ?? UiText.T("تعذر إضافة العملاء.", "Failed to add customers."));
                return;
            }

            await ReloadAsync();
        }

        // Shows the plan of the first selected customer so it can be edited.
        private void AssignedGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (AssignedGrid.SelectedItems.OfType<DelegateCustomerDto>().FirstOrDefault() is not { } first) return;
            foreach (var box in VisitDaysPanel.Children.OfType<CheckBox>())
                box.IsChecked = (first.VisitDays & int.Parse((string)box.Tag)) != 0;
            VisitOrderBox.Text = first.VisitOrder.ToString();
        }

        private async void SaveVisitPlan_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedDelegateId is not int id) return;
            var selected = AssignedGrid.SelectedItems.OfType<DelegateCustomerDto>().ToList();
            if (selected.Count == 0)
            {
                MessageBox.Show(UiText.T("اختر عميلاً واحداً على الأقل من عملاء المندوب.", "Select at least one assigned customer."));
                return;
            }
            if (!int.TryParse(VisitOrderBox.Text.Trim(), out var order) || order < 0)
            {
                MessageBox.Show(UiText.T("الترتيب يجب أن يكون رقماً صحيحاً غير سالب.", "Order must be a non-negative whole number."));
                return;
            }

            var days = VisitDaysPanel.Children.OfType<CheckBox>().Where(b => b.IsChecked == true).Sum(b => int.Parse((string)b.Tag));
            try
            {
                foreach (var c in selected)
                {
                    var result = await BusyGuard.RunAsync(this, () => _setup.SaveVisitPlanAsync(id, c.CustomerId, days, order));
                    if (!result.Success)
                    {
                        MessageBox.Show(result.Message ?? UiText.T("تعذر حفظ خطة الزيارة.", "Failed to save the visit plan."));
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(UiText.T("تعذر حفظ خطة الزيارة: ", "Failed to save the visit plan: ") + ex.Message);
            }

            await ReloadAsync();
        }

        private async void Remove_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedDelegateId is not int id) return;
            var selected = AssignedGrid.SelectedItems.OfType<DelegateCustomerDto>().ToList();
            if (selected.Count == 0)
            {
                MessageBox.Show(UiText.T("اختر عميلاً واحداً على الأقل من عملاء المندوب.", "Select at least one assigned customer."));
                return;
            }

            // Customers that follow the delegate only through a region have no manual link to remove.
            var manual = selected.Where(x => x.IsManual).ToList();
            var staying = manual.Count(x => x.InDelegateRegion);   // only their visit plan is removed
            if (manual.Count == 0)
            {
                MessageBox.Show("العملاء المحددون يتبعون المندوب عبر مناطقه وليس بربط يدوي.\nلإزالتهم غيّر منطقة العميل من شاشة الزونات والمناطق، أو عدّل مناطق المندوب من بطاقته.");
                return;
            }

            var skipped = selected.Count - manual.Count;
            var question = $"إزالة الربط اليدوي لـ {manual.Count} عميل من هذا المندوب؟"
                + (staying > 0 ? $"\n{staying} منهم من عملاء مناطق المندوب: تُحذف خطة زيارتهم فقط ويبقون عنده." : "")
                + (skipped > 0 ? $"\n{skipped} عميل يتبعون المندوب عبر مناطقه بلا خطة زيارة ولن يتغيروا." : "");
            if (MessageBox.Show(question, UiText.T("تأكيد", "Confirm"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;

            try
            {
                foreach (var c in manual)
                    await BusyGuard.RunAsync(this, () => _setup.UnassignCustomerAsync(id, c.CustomerId));
            }
            catch (Exception ex)
            {
                MessageBox.Show(UiText.T("تعذر إزالة العملاء: ", "Failed to remove customers: ") + ex.Message);
            }

            await ReloadAsync();
        }
    }
}
