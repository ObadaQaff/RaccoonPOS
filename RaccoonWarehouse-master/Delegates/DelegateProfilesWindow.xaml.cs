using RaccoonWarehouse.Application.Service.Delegates;
using RaccoonWarehouse.Domain.Delegates.DTOs;
using RaccoonWarehouse.Helpers.Localization;
using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

using RaccoonWarehouse.Helpers;
namespace RaccoonWarehouse.Delegates
{
    public partial class DelegateProfilesWindow : Window
    {
        private readonly IDelegateSetupService _setup;
        private DelegateProfileDto? _current;

        public DelegateProfilesWindow(IDelegateSetupService setup)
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
                var items = await BusyGuard.RunAsync(this, () => _setup.GetProfilesAsync(ShowInactiveCheck.IsChecked == true));
                ProfilesGrid.ItemsSource = items;
                ProfilesGrid.SelectedItem = selectId is int id ? items.FirstOrDefault(x => x.Id == id) : null;
                if (ProfilesGrid.SelectedItem == null) ClearForm();
            }
            catch (Exception ex)
            {
                MessageBox.Show(UiText.T("تعذر تحميل القوالب: ", "Failed to load templates: ") + ex.Message);
            }
        }

        private void ProfilesGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ProfilesGrid.SelectedItem is not DelegateProfileDto p) return;
            _current = p;
            FormTitle.Text = UiText.T("تعديل قالب", "Edit template");
            NameBox.Text = p.Name;
            DescriptionBox.Text = p.Description;
            CanPreSellCheck.IsChecked = p.CanPreSell;
            CanVanSellCheck.IsChecked = p.CanVanSell;
            CanDeliverCheck.IsChecked = p.CanDeliver;
            CanCollectCheck.IsChecked = p.CanCollect;
            CanReturnCheck.IsChecked = p.CanReturn;
            CanAddCustomersCheck.IsChecked = p.CanAddCustomers;
            MaxDiscountBox.Text = p.MaxDiscountPercent?.ToString("0.##", CultureInfo.InvariantCulture);
            CustodyBox.Text = p.CashCustodyLimit?.ToString("0.##", CultureInfo.InvariantCulture);
            ActiveCheck.IsChecked = p.IsActive;
            DeleteButton.IsEnabled = true;
        }

        private void ClearForm()
        {
            _current = null;
            FormTitle.Text = UiText.T("قالب جديد", "New template");
            NameBox.Text = DescriptionBox.Text = MaxDiscountBox.Text = CustodyBox.Text = string.Empty;
            CanPreSellCheck.IsChecked = CanVanSellCheck.IsChecked = CanDeliverCheck.IsChecked = false;
            CanCollectCheck.IsChecked = CanReturnCheck.IsChecked = CanAddCustomersCheck.IsChecked = false;
            ActiveCheck.IsChecked = true;
            DeleteButton.IsEnabled = false;
        }

        private void New_Click(object sender, RoutedEventArgs e)
        {
            ProfilesGrid.SelectedItem = null;
            ClearForm();
            NameBox.Focus();
        }

        private async void Save_Click(object sender, RoutedEventArgs e)
        {
            if (!TryParseOptional(MaxDiscountBox.Text, out var discount) || !TryParseOptional(CustodyBox.Text, out var custody))
            {
                MessageBox.Show(UiText.T("أدخل رقماً صحيحاً في الخصم والعهدة أو اتركهما فارغين.", "Enter valid numbers or leave them empty."));
                return;
            }

            var result = await BusyGuard.RunAsync(this, () => _setup.SaveProfileAsync(new DelegateProfileDto
            {
                Id = _current?.Id ?? 0,
                Name = NameBox.Text,
                Description = DescriptionBox.Text,
                CanPreSell = CanPreSellCheck.IsChecked == true,
                CanVanSell = CanVanSellCheck.IsChecked == true,
                CanDeliver = CanDeliverCheck.IsChecked == true,
                CanCollect = CanCollectCheck.IsChecked == true,
                CanReturn = CanReturnCheck.IsChecked == true,
                CanAddCustomers = CanAddCustomersCheck.IsChecked == true,
                MaxDiscountPercent = discount,
                CashCustodyLimit = custody,
                IsActive = ActiveCheck.IsChecked == true
            }));

            if (!result.Success || result.Data == null)
            {
                MessageBox.Show(result.Message ?? UiText.T("تعذر حفظ القالب.", "Failed to save the template."));
                return;
            }

            await ReloadAsync(result.Data.Id);
        }

        private async void Delete_Click(object sender, RoutedEventArgs e)
        {
            if (_current == null) return;
            if (MessageBox.Show(UiText.T($"حذف القالب \"{_current.Name}\"؟ المندوبون يحتفظون بصلاحياتهم.", $"Delete template \"{_current.Name}\"?"),
                    UiText.T("تأكيد", "Confirm"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;

            var result = await BusyGuard.RunAsync(this, () => _setup.DeleteProfileAsync(_current.Id));
            MessageBox.Show(result.Message ?? string.Empty);
            if (result.Success) await ReloadAsync();
        }

        private async void ShowInactive_Changed(object sender, RoutedEventArgs e) => await ReloadAsync(_current?.Id);

        private static bool TryParseOptional(string? text, out decimal? value)
        {
            value = null;
            if (string.IsNullOrWhiteSpace(text)) return true;
            if (decimal.TryParse(text.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ||
                decimal.TryParse(text.Trim(), NumberStyles.Number, CultureInfo.CurrentCulture, out v))
            {
                value = v;
                return true;
            }
            return false;
        }
    }
}
