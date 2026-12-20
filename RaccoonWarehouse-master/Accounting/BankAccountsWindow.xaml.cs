using Microsoft.Extensions.DependencyInjection;
using RaccoonWarehouse.Application.Service.Accounting;
using RaccoonWarehouse.Common.Loading;
using RaccoonWarehouse.Domain.Accounting.Banks.DTOs;
using RaccoonWarehouse.Helpers.Localization;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace RaccoonWarehouse.Accounting;

public partial class BankAccountsWindow : Window
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILoadingService _loadingService;
    private List<BankAccountDto> _banks = new();
    private int _editingId;

    public BankAccountsWindow(IServiceScopeFactory scopeFactory, ILoadingService loadingService)
    {
        _scopeFactory = scopeFactory;
        _loadingService = loadingService;

        InitializeComponent();
        UiText.ApplyWindow(this);
        Loaded += async (_, _) => await LoadAsync(null, loadLookups: true);
    }

    private async Task LoadAsync(int? selectId, bool loadLookups)
    {
        try
        {
            _loadingService.Show();
            using var scope = _scopeFactory.CreateScope();
            var service = scope.ServiceProvider.GetRequiredService<IBankReconciliationService>();
            if (loadLookups)
            {
                GlAccountComboBox.ItemsSource = await service.GetBankGlAccountsAsync();
                CurrencyComboBox.ItemsSource = await service.GetCurrenciesAsync();
            }
            _banks = await service.GetBankAccountsAsync(ShowInactiveCheckBox.IsChecked == true);
            BankAccountsGrid.ItemsSource = _banks;
            _loadingService.Hide();
        }
        catch (Exception ex)
        {
            _loadingService.Hide();
            MessageBox.Show(this, $"تعذر تحميل الحسابات البنكية.\n{ex.Message}", "الحسابات البنكية", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        var selected = selectId.HasValue ? _banks.FirstOrDefault(x => x.Id == selectId.Value) : null;
        if (selected != null)
            BankAccountsGrid.SelectedItem = selected;
        else
            StartNew();
    }

    private void StartNew()
    {
        _editingId = 0;
        BankAccountsGrid.SelectedItem = null;
        NameTextBox.Text = BankNameTextBox.Text = AccountNumberTextBox.Text = string.Empty;
        GlAccountComboBox.SelectedItem = null;
        GlAccountComboBox.Text = string.Empty;
        CurrencyComboBox.SelectedIndex = CurrencyComboBox.Items.Count > 0 ? 0 : -1;
        StartDatePicker.SelectedDate = null;
        ActiveCheckBox.IsChecked = true;
        ModeText.Text = "حساب بنكي جديد";
    }

    private void BankAccountsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (BankAccountsGrid.SelectedItem is not BankAccountDto bank)
            return;
        _editingId = bank.Id;
        NameTextBox.Text = bank.Name;
        BankNameTextBox.Text = bank.BankName;
        AccountNumberTextBox.Text = bank.AccountNumber;
        GlAccountComboBox.SelectedValue = bank.GlAccountId;
        CurrencyComboBox.SelectedValue = bank.CurrencyId;
        StartDatePicker.SelectedDate = bank.ReconciliationStartDate;
        ActiveCheckBox.IsChecked = bank.IsActive;
        ModeText.Text = $"تعديل: {bank.Name}";
        StatusText.Text = string.Empty;
    }

    private async void SaveBtn_Click(object sender, RoutedEventArgs e)
    {
        var dto = new BankAccountDto
        {
            Id = _editingId,
            Name = NameTextBox.Text?.Trim() ?? string.Empty,
            BankName = BankNameTextBox.Text?.Trim() ?? string.Empty,
            AccountNumber = AccountNumberTextBox.Text?.Trim() ?? string.Empty,
            GlAccountId = (GlAccountComboBox.SelectedItem as LookupItemDto)?.Id ?? 0,
            CurrencyId = (CurrencyComboBox.SelectedItem as LookupItemDto)?.Id ?? 0,
            ReconciliationStartDate = StartDatePicker.SelectedDate?.Date,
            IsActive = ActiveCheckBox.IsChecked == true
        };

        int savedId;
        try
        {
            _loadingService.Show();
            using var scope = _scopeFactory.CreateScope();
            savedId = await scope.ServiceProvider.GetRequiredService<IBankReconciliationService>().SaveBankAccountAsync(dto);
            _loadingService.Hide();
        }
        catch (Exception ex)
        {
            _loadingService.Hide();
            MessageBox.Show(this, $"تعذر الحفظ.\n{ex.Message}", "الحسابات البنكية", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        await LoadAsync(savedId, loadLookups: false);
        StatusText.Text = $"تم الحفظ ({DateTime.Now:hh:mm tt}).";
    }

    private void NewBtn_Click(object sender, RoutedEventArgs e)
    {
        StatusText.Text = string.Empty;
        StartNew();
    }

    private async void ShowInactiveCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (IsLoaded)
            await LoadAsync(_editingId > 0 ? _editingId : null, loadLookups: false);
    }

    private void BackBtn_Click(object sender, RoutedEventArgs e) => Close();
}
