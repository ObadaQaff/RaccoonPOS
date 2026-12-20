using Microsoft.Extensions.DependencyInjection;
using RaccoonWarehouse.Application.Service.Cashers;
using RaccoonWarehouse.Application.Service.HR;
using RaccoonWarehouse.Domain.HR;
using RaccoonWarehouse.Helpers.Localization;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RaccoonWarehouse.Helpers.Reports;

namespace RaccoonWarehouse.Employees;

/// <summary>Leave balances per year: one employee across all types, or one type across all employees.</summary>
public partial class LeaveBalancesWindow : Window
{
    private sealed record BalanceRow(LeaveBalanceDto Item)
    {
        private string Number(decimal value) => Item.DeductsBalance ? value.ToString("0.#") : "-";
        public string TypeName => Item.LeaveTypeName;
        public string Entitled => Item.DeductsBalance
            ? Item.EntitledDays.ToString("0.#") + (Item.IsManualEntitlement ? " (" + UiText.T("يدوي", "manual") + ")" : string.Empty)
            : "-";
        public string Carried => Number(Item.CarriedOverDays);
        public string Used => Item.UsedDays.ToString("0.#");
        public string Pending => Item.PendingDays.ToString("0.#");
        public string Remaining => Number(Item.RemainingDays);
        public bool IsNegative => Item.DeductsBalance && Item.RemainingDays < 0;
    }

    private sealed record EmployeeBalanceRow(EmployeeLeaveBalanceDto Source)
    {
        private readonly BalanceRow _row = new(Source.Balance);
        public int EmployeeId => Source.EmployeeId;
        public string EmployeeName => Source.EmployeeName;
        public int ServiceYears => Source.ServiceYears;
        public string Entitled => _row.Entitled;
        public string Carried => _row.Carried;
        public string Used => _row.Used;
        public string Pending => _row.Pending;
        public string Remaining => _row.Remaining;
        public bool IsNegative => _row.IsNegative;
    }

    private sealed record RequestRow(LeaveRequest Item)
    {
        public string TypeName => Item.LeaveType?.Name ?? "-";
        public DateTime StartDate => Item.StartDate;
        public DateTime EndDate => Item.EndDate;
        public string DaysText => Item.IsHalfDay ? "½" : Item.Days.ToString("0.#");
        public string StatusText => LeaveDetailsWindow.StatusName(Item.Status);
    }

    private readonly IServiceScopeFactory _scopeFactory;
    private List<EmployeeOption> _allEmployees = new();
    private bool _ready;
    private int _loadVersion;

    public LeaveBalancesWindow(IServiceScopeFactory scopeFactory)
    {
        _scopeFactory = scopeFactory;
        InitializeComponent();
        ApplyLocalization();

        var thisYear = DateTime.Today.Year;
        for (var year = thisYear - 2; year <= thisYear + 1; year++)
            YearCombo.Items.Add(year);
        YearCombo.SelectedItem = thisYear;

        ShowEditCard(null);
        Loaded += async (_, _) => await InitializeAsync();
    }

    private int SelectedYear => YearCombo.SelectedItem is int year ? year : DateTime.Today.Year;
    private EmployeeOption? SelectedEmployee => EmployeeBox.SelectedItem as EmployeeOption;

    private void ApplyLocalization()
    {
        Title = UiText.T("أرصدة الإجازات", "Leave balances");
        TitleText.Text = UiText.T("أرصدة الإجازات", "Leave balances");
        SubtitleText.Text = UiText.T("المستحق والمستخدم والمتبقي لكل موظف", "Entitled, used and remaining per employee");
        YearLabel.Text = UiText.T("السنة", "Year");
        EmployeeTab.Header = UiText.T("موظف", "Employee");
        AllTab.Header = UiText.T("كل الموظفين", "All employees");
        ExportButton.Content = UiText.T("طباعة / تصدير", "Print / Export");
        EmployeeLabel.Text = UiText.T("الموظف", "Employee");
        TypeLabel.Text = UiText.T("نوع الإجازة", "Leave type");
        PickEmployeeText.Text = UiText.T("اختر موظفاً لعرض أرصدته.", "Pick an employee to see the balances.");
        RequestsTitle.Text = UiText.T("طلبات الموظف في هذه السنة", "Employee requests in this year");
        EditHint.Text = UiText.T("اختر نوعاً من الجدول لتعديل المستحق يدوياً (مثلاً رصيد افتتاحي لموظف قديم).", "Pick a type in the table to set the entitlement by hand (e.g. an opening balance).");
        EntitledLabel.Text = UiText.T("المستحق لهذه السنة (أيام)", "Entitled this year (days)");
        SaveEntitlementButton.Content = UiText.T("حفظ المستحق اليدوي", "Save manual entitlement");
        AutoEntitlementButton.Content = UiText.T("رجوع للحساب التلقائي", "Back to automatic");
        var type = UiText.T("النوع", "Type");
        var entitled = UiText.T("المستحق", "Entitled");
        var carried = UiText.T("مرحّل", "Carried over");
        var used = UiText.T("المستخدم", "Used");
        var pending = UiText.T("معلّق", "Pending");
        var remaining = UiText.T("المتبقي", "Remaining");
        BalTypeColumn.Header = type; BalEntitledColumn.Header = entitled; BalCarriedColumn.Header = carried;
        BalUsedColumn.Header = used; BalPendingColumn.Header = pending; BalRemainingColumn.Header = remaining;
        AllEmployeeColumn.Header = UiText.T("الموظف", "Employee");
        AllServiceColumn.Header = UiText.T("سنوات الخدمة", "Service years");
        AllEntitledColumn.Header = entitled; AllCarriedColumn.Header = carried;
        AllUsedColumn.Header = used; AllPendingColumn.Header = pending; AllRemainingColumn.Header = remaining;
        ReqTypeColumn.Header = type;
        ReqFromColumn.Header = UiText.T("من", "From");
        ReqToColumn.Header = UiText.T("إلى", "To");
        ReqDaysColumn.Header = UiText.T("الأيام", "Days");
        ReqStatusColumn.Header = UiText.T("الحالة", "Status");
    }

    private async Task InitializeAsync()
    {
        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            _allEmployees = await scope.ServiceProvider.GetRequiredService<IAttendanceDayService>().GetEmployeesAsync();
            EmployeeBox.ItemsSource = _allEmployees;
            var types = await scope.ServiceProvider.GetRequiredService<IHrService>().GetLeaveTypesAsync();
            TypeCombo.ItemsSource = types.Where(x => x.DeductsBalance).ToList();
            if (TypeCombo.Items.Count > 0) TypeCombo.SelectedIndex = 0;
        }
        catch (Exception ex)
        {
            MessageText.Text = UiText.T("تعذر التحميل: ", "Load failed: ") + ex.Message;
        }
        _ready = true;
        await ReloadCurrentTabAsync();
    }

    private async Task ReloadCurrentTabAsync()
    {
        if (!_ready) return;
        if (ViewTabs.SelectedItem == AllTab) await LoadAllAsync();
        else await LoadEmployeeAsync();
    }

    private void ExportBtn_Click(object sender, RoutedEventArgs e) => AccountingReportExporter.Run(sender, BuildReport, this);

    // Employee tab: that employee's balances + requests. All tab: every employee.
    private ReportData BuildReport()
    {
        var report = new ReportData { Title = UiText.T("أرصدة الإجازات", "Leave balances"), FileName = "LeaveBalances" }
            .AddInfo(UiText.T("السنة", "Year"), YearCombo.Text);
        if (ViewTabs.SelectedItem == AllTab)
        {
            report.AddInfo(UiText.T("نوع الإجازة", "Leave type"), TypeCombo.Text)
                  .AddSection(AccountingReportExporter.FromDataGrid(AllGrid, UiText.T("كل الموظفين", "All employees")));
        }
        else
        {
            report.AddInfo(UiText.T("الموظف", "Employee"), EmployeeBox.Text)
                  .AddSection(AccountingReportExporter.FromDataGrid(BalancesGrid, UiText.T("الأرصدة", "Balances")))
                  .AddSection(AccountingReportExporter.FromDataGrid(RequestsGrid, RequestsTitle.Text));
        }
        return report;
    }

    private async void Year_Changed(object sender, SelectionChangedEventArgs e) => await ReloadCurrentTabAsync();

    private async void ViewTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // Selection events of the inner grids and combos bubble up to the TabControl.
        if (e.OriginalSource == ViewTabs) await ReloadCurrentTabAsync();
    }

    // ---------- one employee ----------
    private async Task LoadEmployeeAsync(int? keepTypeId = null)
    {
        var version = ++_loadVersion;
        MessageText.Text = string.Empty;
        var employee = SelectedEmployee;
        PickEmployeeText.Visibility = employee == null ? Visibility.Visible : Visibility.Collapsed;
        if (employee == null)
        {
            BalancesGrid.ItemsSource = null;
            RequestsGrid.ItemsSource = null;
            ShowEditCard(null);
            return;
        }
        try
        {
            var year = SelectedYear;
            await using var scope = _scopeFactory.CreateAsyncScope();
            var hr = scope.ServiceProvider.GetRequiredService<IHrService>();
            var balances = await hr.GetLeaveBalancesAsync(employee.Id, year);
            var leaves = await hr.GetLeavesAsync(new DateTime(year, 1, 1), new DateTime(year, 12, 31));
            if (version != _loadVersion) return;
            var rows = balances.Select(x => new BalanceRow(x)).ToList();
            BalancesGrid.ItemsSource = rows;
            RequestsGrid.ItemsSource = leaves.Where(x => x.EmployeeId == employee.Id).Select(x => new RequestRow(x)).ToList();
            BalancesGrid.SelectedItem = keepTypeId.HasValue ? rows.FirstOrDefault(x => x.Item.LeaveTypeId == keepTypeId.Value) : null;
            ShowEditCard(BalancesGrid.SelectedItem as BalanceRow);
        }
        catch (Exception ex)
        {
            if (version == _loadVersion) MessageText.Text = UiText.T("تعذر التحميل: ", "Load failed: ") + ex.Message;
        }
    }

    private async void EmployeeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_ready && SelectedEmployee != null) await LoadEmployeeAsync();
    }

    // Typing only filters the list; balances load once an employee is picked.
    private void EmployeeBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        EmployeeBox.SelectedItem = null;
        Dispatcher.BeginInvoke(new Action(() => FilterEmployees(EmployeeBox.Text)), System.Windows.Threading.DispatcherPriority.Input);
    }

    private async void EmployeeBox_KeyUp(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Back && e.Key != Key.Delete) return;
        if (string.IsNullOrWhiteSpace(EmployeeBox.Text))
        {
            EmployeeBox.ItemsSource = _allEmployees;
            EmployeeBox.SelectedItem = null;
            EmployeeBox.IsDropDownOpen = false;
            await LoadEmployeeAsync();
            return;
        }
        EmployeeBox.SelectedItem = null;
        FilterEmployees(EmployeeBox.Text);
    }

    private void FilterEmployees(string text)
    {
        var filtered = _allEmployees.Where(x => x.Name.Contains(text, StringComparison.OrdinalIgnoreCase)).ToList();
        EmployeeBox.ItemsSource = filtered;
        EmployeeBox.SelectedItem = null;
        EmployeeBox.SelectedIndex = -1;
        EmployeeBox.Text = text;
        EmployeeBox.IsDropDownOpen = filtered.Count > 0;
        if (EmployeeBox.Template.FindName("PART_EditableTextBox", EmployeeBox) is TextBox box)
            box.CaretIndex = box.Text.Length;
    }

    // ---------- manual entitlement ----------
    private void BalancesGrid_SelectionChanged(object sender, SelectionChangedEventArgs e) => ShowEditCard(BalancesGrid.SelectedItem as BalanceRow);

    private void ShowEditCard(BalanceRow? row)
    {
        var editable = row is { Item.DeductsBalance: true };
        EditTitle.Text = row == null
            ? UiText.T("تعديل المستحق يدوياً", "Manual entitlement")
            : UiText.T("المستحق: ", "Entitlement: ") + row.TypeName;
        EntitledBox.Text = editable ? row!.Item.EntitledDays.ToString("0.#", CultureInfo.InvariantCulture) : string.Empty;
        EntitledBox.IsEnabled = editable;
        SaveEntitlementButton.IsEnabled = editable;
        AutoEntitlementButton.IsEnabled = editable && row!.Item.IsManualEntitlement;
    }

    private async void SaveEntitlement_Click(object sender, RoutedEventArgs e)
    {
        if (!decimal.TryParse(EntitledBox.Text.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var days) || days < 0)
        {
            MessageText.Text = UiText.T("أدخل عدد أيام صحيح (0 أو أكثر).", "Enter a valid number of days (0 or more).");
            return;
        }
        await SetEntitlementAsync(days);
    }

    private async void AutoEntitlement_Click(object sender, RoutedEventArgs e) => await SetEntitlementAsync(null);

    private async Task SetEntitlementAsync(decimal? days)
    {
        if (SelectedEmployee is not { } employee || BalancesGrid.SelectedItem is not BalanceRow row) return;
        var typeId = row.Item.LeaveTypeId;
        try
        {
            await using (var scope = _scopeFactory.CreateAsyncScope())
            {
                var result = await scope.ServiceProvider.GetRequiredService<IHrService>().SetLeaveEntitlementAsync(employee.Id, typeId, SelectedYear, days);
                if (!result.Success)
                {
                    MessageText.Text = string.Join(Environment.NewLine, result.Errors.Count > 0 ? result.Errors : new List<string> { result.Message });
                    return;
                }
            }
            await LoadEmployeeAsync(typeId);
        }
        catch (Exception ex)
        {
            MessageText.Text = ex.Message;
        }
    }

    // ---------- all employees ----------
    private async void TypeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_ready && ViewTabs.SelectedItem == AllTab) await LoadAllAsync();
    }

    private async Task LoadAllAsync()
    {
        var version = ++_loadVersion;
        MessageText.Text = string.Empty;
        if (TypeCombo.SelectedItem is not LeaveType type)
        {
            AllGrid.ItemsSource = null;
            return;
        }
        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var rows = await scope.ServiceProvider.GetRequiredService<IHrService>().GetTypeBalancesAsync(type.Id, SelectedYear);
            if (version != _loadVersion) return;
            AllGrid.ItemsSource = rows.Select(x => new EmployeeBalanceRow(x)).ToList();
        }
        catch (Exception ex)
        {
            if (version == _loadVersion) MessageText.Text = UiText.T("تعذر التحميل: ", "Load failed: ") + ex.Message;
        }
    }

    // Double-click an employee → open them in the first tab.
    private void AllGrid_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (AllGrid.SelectedItem is not EmployeeBalanceRow row) return;
        EmployeeBox.ItemsSource = _allEmployees;
        ViewTabs.SelectedItem = EmployeeTab;
        EmployeeBox.SelectedItem = _allEmployees.FirstOrDefault(x => x.Id == row.EmployeeId);
    }
}
