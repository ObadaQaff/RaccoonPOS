using RaccoonWarehouse.Application.Service.Employees;
using RaccoonWarehouse.Domain.Employees.DTOs;
using RaccoonWarehouse.Helpers.Localization;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace RaccoonWarehouse.Employees;

public partial class EmployeeUserSearchWindow : Window
{
    private readonly IEmployeeService _employees;
    private readonly ObservableCollection<EmployeeUserLookupDto> _items = new();
    private readonly DispatcherTimer _searchDebounceTimer;
    private CancellationTokenSource? _searchCancellation;

    public EmployeeUserLookupDto? SelectedUser { get; private set; }

    public EmployeeUserSearchWindow(IEmployeeService employees)
    {
        _employees = employees;
        InitializeComponent();
        UsersGrid.ItemsSource = _items;
        _searchDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _searchDebounceTimer.Tick += async (_, _) =>
        {
            _searchDebounceTimer.Stop();
            await LoadUsersAsync();
        };
        Closed += (_, _) =>
        {
            _searchDebounceTimer.Stop();
            _searchCancellation?.Cancel();
        };
        UiText.ApplyWindow(this);
    }

    public async Task InitializeAsync()
    {
        await LoadUsersAsync();
        Dispatcher.BeginInvoke(new Action(() =>
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
        }), DispatcherPriority.Input);
    }

    private async Task LoadUsersAsync()
    {
        _searchCancellation?.Cancel();
        _searchCancellation?.Dispose();
        var cancellation = new CancellationTokenSource();
        _searchCancellation = cancellation;
        try
        {
            var users = await _employees.SearchUsersAsync(SearchBox.Text, cancellation.Token);
            if (cancellation.IsCancellationRequested)
                return;

            _items.Clear();
            foreach (var user in users)
                _items.Add(user);
            EmptyText.Visibility = _items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (_items.Count > 0)
                UsersGrid.SelectedIndex = 0;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, UiText.T("تعذر تحميل المستخدمين", "Unable to load users"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        _searchDebounceTimer.Stop();
        _searchDebounceTimer.Start();
    }

    private void UsersGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e) => SelectSelectedUser();
    private void Select_Click(object sender, RoutedEventArgs e) => SelectSelectedUser();
    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void SelectSelectedUser()
    {
        if (UsersGrid.SelectedItem is not EmployeeUserLookupDto user)
        {
            MessageBox.Show(UiText.T("يرجى اختيار مستخدم.", "Please select a user."), UiText.T("بيانات ناقصة", "Missing data"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        SelectedUser = user;
        DialogResult = true;
    }
}
