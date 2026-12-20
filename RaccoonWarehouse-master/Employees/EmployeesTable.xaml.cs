using RaccoonWarehouse.Application.Service.Employees;
using RaccoonWarehouse.Domain.Employees.DTOs;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Navigation;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace RaccoonWarehouse.Employees;

public partial class EmployeesTable : Window
{
    private sealed record StatusFilterOption(string Label, EmployeeStatus? Value)
    {
        public override string ToString() => Label;
    }

    private sealed record RoleFilterOption(string Label, UserRole? Value)
    {
        public override string ToString() => Label;
    }

    private sealed record ContractTypeFilterOption(string Label, EmploymentContractType? Value)
    {
        public override string ToString() => Label;
    }

    private sealed record LookupFilterOption(string Label, int? Value)
    {
        public override string ToString() => Label;
    }

    private readonly IEmployeeService _service;
    private readonly IShiftService _shifts;
    private readonly ObservableCollection<EmployeeListItemDto> _items = new();
    private readonly DispatcherTimer _searchDebounceTimer;
    private readonly SemaphoreSlim _loadGate = new(1, 1);
    private CancellationTokenSource? _loadCancellation;
    private bool _filtersLoaded;

    public EmployeesTable(IEmployeeService service, IShiftService shifts)
    {
        _service = service;
        _shifts = shifts;
        InitializeComponent();
        EmployeesGrid.ItemsSource = _items;

        StatusFilter.ItemsSource = new[]
        {
            new StatusFilterOption("كل الحالات", null),
            new StatusFilterOption("نشط", EmployeeStatus.Active),
            new StatusFilterOption("غير نشط", EmployeeStatus.Inactive)
        };
        StatusFilter.SelectedIndex = 1;

        ContractTypeFilter.ItemsSource = new[]
        {
            new ContractTypeFilterOption("كل أنواع العقود", null),
            new ContractTypeFilterOption(GetContractTypeLabel(EmploymentContractType.Indefinite), EmploymentContractType.Indefinite),
            new ContractTypeFilterOption(GetContractTypeLabel(EmploymentContractType.FixedTerm), EmploymentContractType.FixedTerm),
            new ContractTypeFilterOption(GetContractTypeLabel(EmploymentContractType.PartTime), EmploymentContractType.PartTime),
            new ContractTypeFilterOption(GetContractTypeLabel(EmploymentContractType.Temporary), EmploymentContractType.Temporary)
        };
        ContractTypeFilter.SelectedIndex = 0;

        _searchDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _searchDebounceTimer.Tick += async (_, _) =>
        {
            _searchDebounceTimer.Stop();
            await LoadAsync();
        };
        Closed += (_, _) =>
        {
            _searchDebounceTimer.Stop();
            _loadCancellation?.Cancel();
            _loadGate.Dispose();
        };
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        if (!_filtersLoaded)
            await LoadFiltersAsync();

        await LoadAsync();
    }

    private async Task LoadFiltersAsync()
    {
        try
        {
            // The employee and shift services share the scoped DbContext. Keep these
            // filter lookups sequential; EF Core DbContext does not support parallel operations.
            var branches = await _service.GetBranchesAsync();
            var employeeRoles = await _service.GetEmployeeRolesAsync();
            var shifts = await _shifts.GetTemplatesAsync();

            var roles = new List<RoleFilterOption> { new("كل الأدوار", null) };
            roles.AddRange(employeeRoles.Select(x => new RoleFilterOption(GetRoleLabel(x), x)));
            RoleFilter.ItemsSource = roles;
            RoleFilter.SelectedIndex = 0;

            var branchOptions = new List<LookupFilterOption> { new("كل الفروع", null) };
            branchOptions.AddRange(branches.Select(x => new LookupFilterOption(x.Name, x.Id)));
            BranchFilter.ItemsSource = branchOptions;
            BranchFilter.SelectedIndex = 0;

            var shiftOptions = new List<LookupFilterOption> { new("كل الورديات", null) };
            shiftOptions.AddRange(shifts.Select(x => new LookupFilterOption(x.Name, x.Id)));
            ShiftFilter.ItemsSource = shiftOptions;
            ShiftFilter.SelectedIndex = 0;
            _filtersLoaded = true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "تعذر تحميل فلاتر الموظفين");
        }
    }

    private async Task LoadAsync()
    {
        var cancellationTokenSource = new CancellationTokenSource();
        var previousCancellation = Interlocked.Exchange(ref _loadCancellation, cancellationTokenSource);
        previousCancellation?.Cancel();
        var cancellationToken = cancellationTokenSource.Token;

        await _loadGate.WaitAsync();

        try
        {
            var status = (StatusFilter.SelectedItem as StatusFilterOption)?.Value;
            var role = (RoleFilter.SelectedItem as RoleFilterOption)?.Value;
            var contractType = (ContractTypeFilter.SelectedItem as ContractTypeFilterOption)?.Value;
            var branchId = (BranchFilter.SelectedItem as LookupFilterOption)?.Value;
            var shiftId = (ShiftFilter.SelectedItem as LookupFilterOption)?.Value;
            var data = await _service.SearchAsync(SearchBox.Text, status, role, contractType, branchId, shiftId, cancellationToken);
            if (cancellationToken.IsCancellationRequested) return;

            _items.Clear();
            foreach (var item in data) _items.Add(item);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception ex) { MessageBox.Show(ex.Message, "تعذر تحميل الموظفين"); }
        finally
        {
            _loadGate.Release();
            if (ReferenceEquals(_loadCancellation, cancellationTokenSource))
                _loadCancellation = null;
            cancellationTokenSource.Dispose();
        }
    }

    private async void Search_Click(object sender, RoutedEventArgs e)
    {
        _searchDebounceTimer.Stop();
        await LoadAsync();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded) return;
        _searchDebounceTimer.Stop();
        _searchDebounceTimer.Start();
    }

    private async void FilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded && _filtersLoaded) await LoadAsync();
    }

    private async void ClearFilters_Click(object sender, RoutedEventArgs e)
    {
        _searchDebounceTimer.Stop();
        SearchBox.Clear();
        StatusFilter.SelectedIndex = 1;
        RoleFilter.SelectedIndex = 0;
        ContractTypeFilter.SelectedIndex = 0;
        BranchFilter.SelectedIndex = 0;
        ShiftFilter.SelectedIndex = 0;
        await LoadAsync();
    }

    private static string GetRoleLabel(UserRole role) => role switch
    {
        UserRole.Admin => "Admin / مدير",
        UserRole.Casher => global::RaccoonWarehouse.Localization.UserRoleDisplayConverter.PharmacistLabel,
        UserRole.Customer => "Customer / عميل",
        UserRole.Supplier => "Supplier / مورد",
        UserRole.Manager => "Manager / مدير",
        UserRole.HR => "HR / موارد بشرية",
        UserRole.Doctor => "Doctor / طبيب",
        UserRole.Pharmacy => "Pharmacy / صيدلية",
        UserRole.PharmaceuticalWarehouse => "Pharmaceutical warehouse / مستودع أدوية",
        UserRole.Delegate => "Sales rep / مندوب",
        _ => role.ToString()
    };

    private static string GetContractTypeLabel(EmploymentContractType contractType) => contractType switch
    {
        EmploymentContractType.Indefinite => "غير محدد",
        EmploymentContractType.FixedTerm => "محدد المدة",
        EmploymentContractType.PartTime => "دوام جزئي",
        EmploymentContractType.Temporary => "مؤقت",
        _ => contractType.ToString()
    };

    private async void Add_Click(object sender, RoutedEventArgs e) { await WindowManager.ShowDialogAsync<EmployeeProfileWindow>(WindowSizeType.LargeRectangle, w => w.InitializeAsync(null)); await LoadAsync(); }
    private async void Grid_DoubleClick(object sender, MouseButtonEventArgs e) { if (EmployeesGrid.SelectedItem is EmployeeListItemDto item) { await WindowManager.ShowDialogAsync<EmployeeProfileWindow>(WindowSizeType.LargeRectangle, w => w.InitializeAsync(item.Id)); await LoadAsync(); } }
    private void Shifts_Click(object sender, RoutedEventArgs e) => WindowManager.Show<ShiftManagementWindow>(WindowSizeType.LargeRectangle);
}
