using Microsoft.Extensions.DependencyInjection;
using RaccoonWarehouse.Application.Service.HR;
using RaccoonWarehouse.Domain.HR;
using RaccoonWarehouse.Helpers.Localization;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace RaccoonWarehouse.Employees;

/// <summary>Leave types and their rules (balance, seniority step, carry-over, what counts as a leave day).</summary>
public partial class LeaveTypesWindow : Window
{
    private sealed record TypeRow(LeaveType Item)
    {
        private static string YesNo(bool value) => value ? UiText.T("نعم", "Yes") : UiText.T("لا", "No");
        public string Name => Item.Name;
        public string Balance => Item.DeductsBalance ? Item.DefaultAnnualBalance.ToString("0.#") : "-";
        public string Senior => Item.SeniorAfterYears > 0 && Item.SeniorAnnualBalance > 0
            ? UiText.T($"{Item.SeniorAnnualBalance:0.#} بعد {Item.SeniorAfterYears} سنوات", $"{Item.SeniorAnnualBalance:0.#} after {Item.SeniorAfterYears} years")
            : "-";
        public string Carry => Item.MaxCarryOverDays > 0 ? Item.MaxCarryOverDays.ToString("0.#") : "-";
        public string Paid => YesNo(Item.IsPaid);
        public string Deducts => YesNo(Item.DeductsBalance);
        public string Holidays => YesNo(Item.CountHolidays);
        public string Rest => YesNo(Item.CountRestDays);
        public string HalfDay => YesNo(Item.AllowHalfDay);
        public string Active => YesNo(Item.IsActive);
    }

    private readonly IServiceScopeFactory _scopeFactory;
    private int _editingId;

    public LeaveTypesWindow(IServiceScopeFactory scopeFactory)
    {
        _scopeFactory = scopeFactory;
        InitializeComponent();
        ApplyLocalization();
        ClearForm();
        Loaded += async (_, _) => await LoadAsync();
    }

    private void ApplyLocalization()
    {
        Title = UiText.T("أنواع الإجازات", "Leave types");
        TitleText.Text = UiText.T("أنواع الإجازات وقواعدها", "Leave types and rules");
        SubtitleText.Text = UiText.T("حدد رصيد كل نوع وكيف تُحسب أيامه", "Set each type's balance and how its days are counted");
        NameLabel.Text = UiText.T("اسم النوع", "Type name");
        BalanceLabel.Text = UiText.T("الرصيد السنوي (أيام)", "Annual balance (days)");
        CarryLabel.Text = UiText.T("أقصى ترحيل للسنة التالية", "Max carry-over to next year");
        SeniorYearsLabel.Text = UiText.T("بعد سنوات خدمة", "After years of service");
        SeniorBalanceLabel.Text = UiText.T("يصبح الرصيد (أيام)", "Balance becomes (days)");
        SeniorHint.Text = UiText.T("اترك 0 إذا لا يوجد. مثال القانون الأردني: 14 يوم، و21 بعد 5 سنوات.", "Leave 0 if not used. Jordan law example: 14 days, 21 after 5 years.");
        PaidCheck.Content = UiText.T("إجازة مدفوعة", "Paid leave");
        DeductsCheck.Content = UiText.T("تخصم من الرصيد", "Uses a balance");
        CountHolidaysCheck.Content = UiText.T("العطل الرسمية تُحسب من الإجازة", "Public holidays count as leave days");
        CountRestDaysCheck.Content = UiText.T("أيام الراحة تُحسب من الإجازة", "Rest days count as leave days");
        HalfDayCheck.Content = UiText.T("مسموح نص يوم", "Half day allowed");
        ActiveCheck.Content = UiText.T("نشط", "Active");
        SaveButton.Content = UiText.T("حفظ", "Save");
        NewButton.Content = UiText.T("جديد", "New");
        NameColumn.Header = UiText.T("النوع", "Type");
        BalanceColumn.Header = UiText.T("الرصيد", "Balance");
        SeniorColumn.Header = UiText.T("حسب الخدمة", "By service");
        CarryColumn.Header = UiText.T("أقصى ترحيل", "Max carry-over");
        PaidColumn.Header = UiText.T("مدفوعة", "Paid");
        DeductsColumn.Header = UiText.T("برصيد", "Uses balance");
        HolidaysColumn.Header = UiText.T("تُحسب العطل", "Counts holidays");
        RestColumn.Header = UiText.T("تُحسب الراحة", "Counts rest days");
        HalfDayColumn.Header = UiText.T("نص يوم", "Half day");
        ActiveColumn.Header = UiText.T("نشط", "Active");
    }

    private async Task LoadAsync()
    {
        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var types = await scope.ServiceProvider.GetRequiredService<IHrService>().GetLeaveTypesAsync(false);
            TypesGrid.ItemsSource = types.Select(x => new TypeRow(x)).ToList();
        }
        catch (Exception ex)
        {
            MessageText.Text = UiText.T("تعذر التحميل: ", "Load failed: ") + ex.Message;
        }
    }

    private void ClearForm()
    {
        _editingId = 0;
        TypesGrid.SelectedItem = null;
        FormTitle.Text = UiText.T("نوع جديد", "New type");
        NameBox.Text = string.Empty;
        BalanceBox.Text = "0";
        CarryBox.Text = "0";
        SeniorYearsBox.Text = "0";
        SeniorBalanceBox.Text = "0";
        PaidCheck.IsChecked = true;
        DeductsCheck.IsChecked = true;
        CountHolidaysCheck.IsChecked = false;
        CountRestDaysCheck.IsChecked = false;
        HalfDayCheck.IsChecked = false;
        ActiveCheck.IsChecked = true;
        MessageText.Text = string.Empty;
    }

    private void TypesGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (TypesGrid.SelectedItem is not TypeRow { Item: var type }) return;
        _editingId = type.Id;
        FormTitle.Text = UiText.T("تعديل: ", "Edit: ") + type.Name;
        NameBox.Text = type.Name;
        BalanceBox.Text = type.DefaultAnnualBalance.ToString("0.#", CultureInfo.InvariantCulture);
        CarryBox.Text = type.MaxCarryOverDays.ToString("0.#", CultureInfo.InvariantCulture);
        SeniorYearsBox.Text = type.SeniorAfterYears.ToString(CultureInfo.InvariantCulture);
        SeniorBalanceBox.Text = type.SeniorAnnualBalance.ToString("0.#", CultureInfo.InvariantCulture);
        PaidCheck.IsChecked = type.IsPaid;
        DeductsCheck.IsChecked = type.DeductsBalance;
        CountHolidaysCheck.IsChecked = type.CountHolidays;
        CountRestDaysCheck.IsChecked = type.CountRestDays;
        HalfDayCheck.IsChecked = type.AllowHalfDay;
        ActiveCheck.IsChecked = type.IsActive;
        MessageText.Text = string.Empty;
    }

    private void New_Click(object sender, RoutedEventArgs e) => ClearForm();

    private static bool TryNumber(string text, out decimal value)
        => decimal.TryParse(text.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out value) && value >= 0;

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!TryNumber(BalanceBox.Text, out var balance) || !TryNumber(CarryBox.Text, out var carry)
            || !TryNumber(SeniorBalanceBox.Text, out var seniorBalance)
            || !int.TryParse(SeniorYearsBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var seniorYears) || seniorYears < 0)
        {
            MessageText.Text = UiText.T("أدخل أرقام صحيحة (0 أو أكثر).", "Enter valid numbers (0 or more).");
            return;
        }

        SaveButton.IsEnabled = false;
        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var result = await scope.ServiceProvider.GetRequiredService<IHrService>().SaveLeaveTypeAsync(new LeaveTypeEditDto
            {
                Id = _editingId,
                Name = NameBox.Text,
                DefaultAnnualBalance = balance,
                MaxCarryOverDays = carry,
                SeniorAfterYears = seniorYears,
                SeniorAnnualBalance = seniorBalance,
                IsPaid = PaidCheck.IsChecked == true,
                DeductsBalance = DeductsCheck.IsChecked == true,
                CountHolidays = CountHolidaysCheck.IsChecked == true,
                CountRestDays = CountRestDaysCheck.IsChecked == true,
                AllowHalfDay = HalfDayCheck.IsChecked == true,
                IsActive = ActiveCheck.IsChecked == true
            });
            if (!result.Success)
            {
                MessageText.Text = string.Join(Environment.NewLine, result.Errors.Count > 0 ? result.Errors : new List<string> { result.Message });
                return;
            }
            await LoadAsync();
            ClearForm();
        }
        catch (Exception ex)
        {
            MessageText.Text = ex.Message;
        }
        finally
        {
            SaveButton.IsEnabled = true;
        }
    }
}
