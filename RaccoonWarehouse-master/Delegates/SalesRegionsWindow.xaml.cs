using RaccoonWarehouse.Application.Service.Delegates;
using RaccoonWarehouse.Domain.Delegates.DTOs;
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
    /// <summary>
    /// Zones and sales regions (two levels). The lower part shows, for the selected region,
    /// the delegates working on it and its customers, and moves customers in and out.
    /// </summary>
    public partial class SalesRegionsWindow : Window
    {
        private sealed record ParentItem(int? Id, string Name)
        {
            public override string ToString() => Name;
        }

        private readonly IDelegateSetupService _setup;
        private SalesRegionDto? _current;
        private List<SalesRegionDto> _regions = new();
        private List<DelegateCustomerDto> _otherCustomers = new();

        public SalesRegionsWindow(IDelegateSetupService setup)
        {
            _setup = setup;
            InitializeComponent();
            UiText.ApplyWindow(this);
            Loaded += async (_, _) => await ReloadAsync();
        }

        private async Task ReloadAsync(int? selectId = null)
        {
            try
            {
                _regions = await BusyGuard.RunAsync(this, () => _setup.GetRegionsAsync(ShowInactiveCheck.IsChecked == true));
                RegionsGrid.ItemsSource = _regions;
                RegionsGrid.SelectedItem = selectId is int id ? _regions.FirstOrDefault(x => x.Id == id) : null;
                if (RegionsGrid.SelectedItem == null) ClearForm();
            }
            catch (Exception ex)
            {
                MessageBox.Show(UiText.T("تعذر تحميل المناطق: ", "Failed to load regions: ") + ex.Message);
            }
        }

        /// <summary>Zones a region may belong to: top-level regions other than itself.</summary>
        private void FillParents(SalesRegionDto? region)
        {
            var items = new List<ParentItem> { new(null, "بدون (زون أو منطقة مستقلة)") };
            items.AddRange(_regions.Where(x => x.ParentId == null && x.Id != region?.Id).Select(x => new ParentItem(x.Id, x.Name)));
            ParentCombo.ItemsSource = items;
            ParentCombo.SelectedItem = items.FirstOrDefault(x => x.Id == region?.ParentId) ?? items[0];
            // A zone that already has regions cannot itself go under another zone.
            ParentCombo.IsEnabled = region == null || region.ChildCount == 0;
        }

        private async void RegionsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (RegionsGrid.SelectedItem is not SalesRegionDto r) return;
            _current = r;
            FormTitle.Text = r.ChildCount > 0 ? "تعديل زون" : UiText.T("تعديل منطقة", "Edit region");
            NameBox.Text = r.Name;
            CodeBox.Text = r.Code;
            NotesBox.Text = r.Notes;
            ActiveCheck.IsChecked = r.IsActive;
            DeleteButton.IsEnabled = true;
            FillParents(r);
            await LoadDetailsAsync();
        }

        private void ClearForm()
        {
            _current = null;
            FormTitle.Text = UiText.T("منطقة جديدة", "New region");
            NameBox.Text = CodeBox.Text = NotesBox.Text = string.Empty;
            ActiveCheck.IsChecked = true;
            DeleteButton.IsEnabled = false;
            FillParents(null);

            DetailTabs.IsEnabled = false;
            DetailTitle.Text = "اختر منطقة لعرض مناديبها وعملائها.";
            RegionDelegatesGrid.ItemsSource = null;
            RegionCustomersGrid.ItemsSource = null;
            OtherCustomersGrid.ItemsSource = null;
            _otherCustomers = new();
        }

        private async Task LoadDetailsAsync()
        {
            if (_current is not { } region) return;
            try
            {
                var delegates = await BusyGuard.RunAsync(this, () => _setup.GetRegionDelegatesAsync(region.Id));
                var customers = await BusyGuard.RunAsync(this, () => _setup.GetRegionCustomersAsync(region.Id));
                var others = await BusyGuard.RunAsync(this, () => _setup.GetRegionAssignableCustomersAsync(region.Id));
                if (_current?.Id != region.Id) return;   // another region was selected meanwhile

                // For a zone, customers already in one of its regions are not "others".
                var inZone = customers.Select(x => x.CustomerId).ToHashSet();
                _otherCustomers = others.Where(x => !inZone.Contains(x.CustomerId)).ToList();

                RegionDelegatesGrid.ItemsSource = delegates;
                RegionCustomersGrid.ItemsSource = customers;
                ApplyCustomerSearch();
                DetailTabs.IsEnabled = true;
                DetailTitle.Text = $"{(region.ChildCount > 0 ? "الزون" : "المنطقة")}: {region.Name}  —  {delegates.Count} مندوب، {customers.Count} عميل";
                RegionCustomersTitle.Text = region.ChildCount > 0 ? "عملاء الزون ومناطقه" : "عملاء المنطقة";
            }
            catch (Exception ex)
            {
                MessageBox.Show(UiText.T("تعذر تحميل تفاصيل المنطقة: ", "Failed to load region details: ") + ex.Message);
            }
        }

        private void ApplyCustomerSearch()
        {
            var text = CustomerSearchBox.Text?.Trim();
            OtherCustomersGrid.ItemsSource = string.IsNullOrEmpty(text)
                ? _otherCustomers
                : _otherCustomers.Where(x => x.CustomerName.Contains(text, StringComparison.OrdinalIgnoreCase)
                                          || (x.PhoneNumber?.Contains(text) ?? false)
                                          || (x.RegionName?.Contains(text, StringComparison.OrdinalIgnoreCase) ?? false)).ToList();
        }

        private void CustomerSearch_TextChanged(object sender, TextChangedEventArgs e) => ApplyCustomerSearch();

        private async void AddCustomers_Click(object sender, RoutedEventArgs e)
        {
            if (_current is not { } region) return;
            var picked = OtherCustomersGrid.SelectedItems.OfType<DelegateCustomerDto>().ToList();
            if (picked.Count == 0)
            {
                MessageBox.Show("حدّد عميلاً أو أكثر من قائمة (عميل آخر) أولاً.");
                return;
            }
            var moving = picked.Count(x => x.RegionId != null);
            if (moving > 0 && MessageBox.Show($"{moving} من العملاء المحددين لهم منطقة أخرى وسينتقلون إلى \"{region.Name}\". متابعة؟",
                    "تأكيد", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;
            await MoveCustomersAsync(picked, region.Id);
        }

        private async void RemoveCustomers_Click(object sender, RoutedEventArgs e)
        {
            var picked = RegionCustomersGrid.SelectedItems.OfType<DelegateCustomerDto>().ToList();
            if (picked.Count == 0)
            {
                MessageBox.Show("حدّد عميلاً أو أكثر من عملاء المنطقة أولاً.");
                return;
            }
            await MoveCustomersAsync(picked, null);
        }

        private async Task MoveCustomersAsync(List<DelegateCustomerDto> customers, int? regionId)
        {
            try
            {
                var result = await BusyGuard.RunAsync(this, () => _setup.SetCustomersRegionAsync(customers.Select(x => x.CustomerId).ToList(), regionId));
                if (!result.Success)
                {
                    MessageBox.Show(result.Message ?? "تعذر تنفيذ العملية.");
                    return;
                }
                await ReloadAsync(_current?.Id);   // refreshes the counts; reselecting reloads the details
            }
            catch (Exception ex)
            {
                MessageBox.Show(UiText.T("حدث خطأ: ", "Error: ") + ex.Message);
            }
        }

        private void New_Click(object sender, RoutedEventArgs e)
        {
            RegionsGrid.SelectedItem = null;
            ClearForm();
            NameBox.Focus();
        }

        private async void Save_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var result = await BusyGuard.RunAsync(this, () => _setup.SaveRegionAsync(new SalesRegionDto
                {
                    Id = _current?.Id ?? 0,
                    Name = NameBox.Text,
                    Code = CodeBox.Text,
                    Notes = NotesBox.Text,
                    ParentId = (ParentCombo.SelectedItem as ParentItem)?.Id,
                    IsActive = ActiveCheck.IsChecked == true
                }));

                if (!result.Success || result.Data == null)
                {
                    MessageBox.Show(result.Message ?? UiText.T("تعذر حفظ المنطقة.", "Failed to save the region."));
                    return;
                }

                await ReloadAsync(result.Data.Id);
            }
            catch (Exception ex)
            {
                MessageBox.Show(UiText.T("حدث خطأ: ", "Error: ") + ex.Message);
            }
        }

        private async void Delete_Click(object sender, RoutedEventArgs e)
        {
            if (_current == null) return;
            if (MessageBox.Show(UiText.T($"حذف المنطقة \"{_current.Name}\"؟", $"Delete region \"{_current.Name}\"?"),
                    UiText.T("تأكيد", "Confirm"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;

            try
            {
                var result = await BusyGuard.RunAsync(this, () => _setup.DeleteRegionAsync(_current.Id));
                MessageBox.Show(result.Message ?? string.Empty);
                if (result.Success) await ReloadAsync();
            }
            catch (Exception ex)
            {
                MessageBox.Show(UiText.T("حدث خطأ: ", "Error: ") + ex.Message);
            }
        }

        private async void ShowInactive_Changed(object sender, RoutedEventArgs e) => await ReloadAsync(_current?.Id);
    }
}
