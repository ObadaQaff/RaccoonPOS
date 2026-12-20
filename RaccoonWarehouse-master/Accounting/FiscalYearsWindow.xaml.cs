using Microsoft.Extensions.DependencyInjection;
using RaccoonWarehouse.Application.Service.Accounting;
using RaccoonWarehouse.Common.Loading;
using IPermissionService = RaccoonWarehouse.Core.Permissions.IPermissionService;
using PermissionOperation = RaccoonWarehouse.Domain.Enums.PermissionOperation;
using PermissionLevel = RaccoonWarehouse.Domain.Enums.PermissionLevel;
using RaccoonWarehouse.Domain.Accounting.Enums;
using RaccoonWarehouse.Helpers.Localization;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;

namespace RaccoonWarehouse.Accounting;

public partial class FiscalYearsWindow : Window
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILoadingService _loadingService;
    private readonly IPermissionService _permissions;

    public ObservableCollection<FiscalYearItem> Years { get; } = new();
    public ObservableCollection<AccountingPeriodItem> Periods { get; } = new();

    public FiscalYearsWindow(IServiceScopeFactory scopeFactory, ILoadingService loadingService, IPermissionService permissions)
    {
        _permissions = permissions;
        _scopeFactory = scopeFactory;
        _loadingService = loadingService;

        InitializeComponent();
        UiText.ApplyWindow(this);
        YearsGrid.ItemsSource = Years;
        PeriodsGrid.ItemsSource = Periods;
        Loaded += async (_, _) => await LoadYearsAsync(null);
    }

    private async Task LoadYearsAsync(int? selectYearId)
    {
        try
        {
            _loadingService.Show();
            using var scope = _scopeFactory.CreateScope();
            var service = scope.ServiceProvider.GetRequiredService<IFiscalYearService>();

            var years = await service.GetYearsAsync();
            var suggested = await service.GetSuggestedNextCalendarYearAsync();

            Years.Clear();
            foreach (var year in years)
                Years.Add(new FiscalYearItem(year));

            if (string.IsNullOrWhiteSpace(NewYearTextBox.Text))
                NewYearTextBox.Text = suggested.ToString();

            UpdateNotice(years);

            var toSelect = selectYearId.HasValue
                ? Years.FirstOrDefault(x => x.Id == selectYearId.Value)
                : Years.FirstOrDefault(x => x.StartDate.Date <= DateTime.Today && x.EndDate.Date >= DateTime.Today && !x.IsLegacy)
                    ?? Years.LastOrDefault();
            YearsGrid.SelectedItem = toSelect;
            if (toSelect == null)
                Periods.Clear();
        }
        catch (Exception ex)
        {
            _loadingService.Hide();
            MessageBox.Show($"{UiText.T("تعذر تحميل السنوات المالية", "Failed to load fiscal years")}: {ex.Message}");
        }
        finally
        {
            _loadingService.Hide();
        }
    }

    private void UpdateNotice(IReadOnlyList<FiscalYearRow> years)
    {
        var today = DateTime.Today;
        var realYears = years.Where(x => !x.IsLegacy).ToList();
        string? notice = null;

        if (realYears.Count == 0)
        {
            notice = UiText.T(
                "النظام يعمل حالياً بالسنة التاريخية فقط، والقيود لا تُربط بسنة أو فترة. أنشئ السنة المالية التالية لتفعيل إقفال الفترات والسنة.",
                "Only the legacy year exists; entries are not linked to a year or period. Create the next fiscal year to enable period and year closing.");
        }
        else
        {
            var lastEnd = realYears.Max(x => x.EndDate.Date);
            if (lastEnd < today)
            {
                notice = UiText.T(
                    $"لا توجد سنة مالية تغطي تاريخ اليوم ({today:yyyy-MM-dd})، وأي ترحيل بهذا التاريخ سيُرفض. أنشئ السنة {lastEnd.AddDays(1).Year} الآن.",
                    $"No fiscal year covers today ({today:yyyy-MM-dd}); postings will be rejected. Create {lastEnd.AddDays(1).Year} now.");
            }
            else if ((lastEnd - today).TotalDays <= 31)
            {
                notice = UiText.T(
                    $"السنة المالية الحالية تنتهي في {lastEnd:yyyy-MM-dd}. أنشئ السنة {lastEnd.AddDays(1).Year} قبل هذا التاريخ حتى لا يتوقف الترحيل.",
                    $"The current fiscal year ends on {lastEnd:yyyy-MM-dd}. Create {lastEnd.AddDays(1).Year} before then so posting does not stop.");
            }
        }

        NoticeText.Text = notice ?? string.Empty;
        NoticeBorder.Visibility = notice == null ? Visibility.Collapsed : Visibility.Visible;
    }

    private async Task LoadPeriodsAsync(FiscalYearItem year)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var service = scope.ServiceProvider.GetRequiredService<IFiscalYearService>();
            var periods = await service.GetPeriodsAsync(year.Id);

            Periods.Clear();
            foreach (var period in periods)
                Periods.Add(new AccountingPeriodItem(period));

            PeriodsTitleText.Text = UiText.T($"الفترات المحاسبية — {year.Name}", $"Accounting periods — {year.Name}");
        }
        catch (Exception ex)
        {
            MessageBox.Show($"{UiText.T("تعذر تحميل الفترات", "Failed to load periods")}: {ex.Message}");
        }
    }

    private async void YearsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (YearsGrid.SelectedItem is FiscalYearItem year)
            await LoadPeriodsAsync(year);
        else
            Periods.Clear();
    }

    private const string TransactionsArea = "Accounting.FinancialTransactions";

    // This screen stays section-manager (Admin) only, as before; the operation check lets a detailed role switch one action off.
    private bool IsDenied(PermissionOperation operation)
    {
        if (_permissions.HasPermission(TransactionsArea, PermissionLevel.Admin) && _permissions.Can(TransactionsArea, operation)) return false;
        MessageBox.Show(UiText.T("ليس لديك صلاحية لتنفيذ هذه العملية.", "You do not have permission to perform this operation."), UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
        return true;
    }

    private async void CreateYearBtn_Click(object sender, RoutedEventArgs e)
    {
        if (IsDenied(PermissionOperation.Create)) return;
        if (!int.TryParse(NewYearTextBox.Text?.Trim(), out var calendarYear))
        {
            MessageBox.Show(UiText.T("اكتب السنة بأربعة أرقام، مثل 2027.", "Enter the year as four digits, e.g. 2027."));
            return;
        }

        var confirmation = MessageBox.Show(
            UiText.T(
                $"سيتم إنشاء السنة المالية {calendarYear} (من {calendarYear}-01-01 إلى {calendarYear}-12-31) مع 12 فترة شهرية.\nإذا كانت هذه أول سنة فعلية، ستُمدّ السنة التاريخية حتى {calendarYear - 1}-12-31 لتغطي كل القيود الحالية.\n\nهل تريد المتابعة؟",
                $"Fiscal year {calendarYear} will be created with 12 monthly periods.\nIf this is the first real year, the legacy year will be extended to {calendarYear - 1}-12-31.\n\nContinue?"),
            UiText.T("إنشاء سنة مالية", "Create fiscal year"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (confirmation != MessageBoxResult.Yes)
            return;

        await RunAsync(service => service.CreateCalendarYearAsync(calendarYear), result => result.Data?.Id);
    }

    private async void CloseYearBtn_Click(object sender, RoutedEventArgs e)
    {
        if (IsDenied(PermissionOperation.Post)) return;
        if (YearsGrid.SelectedItem is not FiscalYearItem year)
        {
            MessageBox.Show(UiText.T("اختر سنة أولاً.", "Select a year first."));
            return;
        }

        YearClosePreview? preview;
        try
        {
            _loadingService.Show();
            using var scope = _scopeFactory.CreateScope();
            var service = scope.ServiceProvider.GetRequiredService<IFiscalYearService>();
            var previewResult = await service.PreviewCloseYearAsync(year.Id);
            _loadingService.Hide();
            if (!previewResult.Success || previewResult.Data == null)
            {
                MessageBox.Show(previewResult.Message, UiText.T("لا يمكن إقفال السنة", "Cannot close year"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            preview = previewResult.Data;
        }
        catch (Exception ex)
        {
            _loadingService.Hide();
            MessageBox.Show($"{UiText.T("تعذر تجهيز إقفال السنة", "Failed to prepare year closing")}: {ex.Message}");
            return;
        }
        finally
        {
            _loadingService.Hide();
        }

        var profitLabel = preview.NetProfit >= 0
            ? UiText.T($"صافي الربح: {preview.NetProfit:N3}", $"Net profit: {preview.NetProfit:N3}")
            : UiText.T($"صافي الخسارة: {-preview.NetProfit:N3}", $"Net loss: {-preview.NetProfit:N3}");
        var nextYearLabel = preview.NextYearWillBeCreated
            ? UiText.T($"{preview.NextYearName} (سيتم إنشاؤها تلقائياً)", $"{preview.NextYearName} (will be created)")
            : preview.NextYearName;

        var confirmation = MessageBox.Show(
            UiText.T(
                $"إقفال السنة {preview.FiscalYearName}:\n\n{profitLabel} ← يُرحَّل إلى الأرباح المحتجزة\nعدد الأرصدة الافتتاحية: {preview.OpeningRowCount}\nإجمالي المدين: {preview.TotalDebit:N3}\nإجمالي الدائن: {preview.TotalCredit:N3}\nالسنة التالية: {nextYearLabel}\n\nبعد الإقفال لن يُسمح بأي ترحيل أو تعديل بتاريخ هذه السنة إلا بعد إعادة فتحها.\nهل تريد المتابعة؟",
                $"Close year {preview.FiscalYearName}:\n\n{profitLabel} → retained earnings\nOpening rows: {preview.OpeningRowCount}\nTotal debit: {preview.TotalDebit:N3}\nTotal credit: {preview.TotalCredit:N3}\nNext year: {nextYearLabel}\n\nContinue?"),
            UiText.T("تأكيد إقفال السنة", "Confirm year closing"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirmation != MessageBoxResult.Yes)
            return;

        await RunAsync(service => service.CloseYearAsync(year.Id), year.Id);
    }

    private async void ReopenYearBtn_Click(object sender, RoutedEventArgs e)
    {
        if (IsDenied(PermissionOperation.Post)) return;
        if (YearsGrid.SelectedItem is not FiscalYearItem year)
        {
            MessageBox.Show(UiText.T("اختر سنة أولاً.", "Select a year first."));
            return;
        }

        var confirmation = MessageBox.Show(
            UiText.T(
                $"سيتم فتح السنة {year.Name}. بعد أي تعديل عليها يجب إعادة إقفالها لتحديث الأرصدة الافتتاحية للسنة التالية.\nهل تريد المتابعة؟",
                $"Year {year.Name} will be reopened. Close it again after any change to refresh next year's opening balances.\nContinue?"),
            UiText.T("إعادة فتح السنة", "Reopen year"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (confirmation != MessageBoxResult.Yes)
            return;

        await RunAsync(service => service.ReopenYearAsync(year.Id), year.Id);
    }

    private async void ClosePeriodBtn_Click(object sender, RoutedEventArgs e)
    {
        if (IsDenied(PermissionOperation.Post)) return;
        if (PeriodsGrid.SelectedItem is not AccountingPeriodItem period)
        {
            MessageBox.Show(UiText.T("اختر فترة أولاً.", "Select a period first."));
            return;
        }

        var confirmation = MessageBox.Show(
            UiText.T(
                $"سيتم إقفال الفترة {period.Name} ({period.StartDate:yyyy-MM-dd} — {period.EndDate:yyyy-MM-dd}).\nلن يُسمح بأي ترحيل أو تعديل أو عكس بتاريخ داخلها.\nهل تريد المتابعة؟",
                $"Period {period.Name} will be closed. No posting, edit or reversal will be allowed inside it.\nContinue?"),
            UiText.T("إقفال الفترة", "Close period"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (confirmation != MessageBoxResult.Yes)
            return;

        await RunAsync(service => service.ClosePeriodAsync(period.Id), period.FiscalYearId);
    }

    private async void ReopenPeriodBtn_Click(object sender, RoutedEventArgs e)
    {
        if (IsDenied(PermissionOperation.Post)) return;
        if (PeriodsGrid.SelectedItem is not AccountingPeriodItem period)
        {
            MessageBox.Show(UiText.T("اختر فترة أولاً.", "Select a period first."));
            return;
        }

        await RunAsync(service => service.ReopenPeriodAsync(period.Id), period.FiscalYearId);
    }

    private async void RefreshBtn_Click(object sender, RoutedEventArgs e)
    {
        await LoadYearsAsync((YearsGrid.SelectedItem as FiscalYearItem)?.Id);
    }

    private void BackBtn_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private Task RunAsync(Func<IFiscalYearService, Task<RaccoonWarehouse.Core.Common.Result>> action, int? reselectYearId)
    {
        return RunCoreAsync(
            async service =>
            {
                var result = await action(service);
                return (result.Success, result.Message, reselectYearId);
            });
    }

    private Task RunAsync<T>(
        Func<IFiscalYearService, Task<RaccoonWarehouse.Core.Common.Result<T>>> action,
        Func<RaccoonWarehouse.Core.Common.Result<T>, int?> reselectYearId)
    {
        return RunCoreAsync(
            async service =>
            {
                var result = await action(service);
                return (result.Success, result.Message, result.Success ? reselectYearId(result) : null);
            });
    }

    /// <summary>Runs a service action, hides the loading overlay before any message, then reloads.</summary>
    private async Task RunCoreAsync(Func<IFiscalYearService, Task<(bool Success, string Message, int? ReselectYearId)>> action)
    {
        (bool Success, string Message, int? ReselectYearId) outcome;
        try
        {
            _loadingService.Show();
            using var scope = _scopeFactory.CreateScope();
            var service = scope.ServiceProvider.GetRequiredService<IFiscalYearService>();
            outcome = await action(service);
        }
        catch (Exception ex)
        {
            _loadingService.Hide();
            MessageBox.Show($"{UiText.T("حدث خطأ", "An error occurred")}: {ex.Message}", UiText.T("خطأ", "Error"), MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        finally
        {
            _loadingService.Hide();
        }

        MessageBox.Show(
            outcome.Message,
            outcome.Success ? UiText.T("تم", "Done") : UiText.T("تعذر التنفيذ", "Not completed"),
            MessageBoxButton.OK,
            outcome.Success ? MessageBoxImage.Information : MessageBoxImage.Warning);

        await LoadYearsAsync(outcome.ReselectYearId ?? (YearsGrid.SelectedItem as FiscalYearItem)?.Id);
    }
}

public sealed class FiscalYearItem
{
    public FiscalYearItem(FiscalYearRow row)
    {
        Id = row.Id;
        Code = row.Code;
        Name = row.Name;
        StartDate = row.StartDate;
        EndDate = row.EndDate;
        IsLegacy = row.IsLegacy;
        KindLabel = row.IsLegacy ? UiText.T("تاريخية", "Legacy") : UiText.T("فعلية", "Fiscal");
        StatusLabel = row.IsClosed || row.Status == FiscalYearStatus.Closed
            ? UiText.T("مقفلة", "Closed")
            : row.Status == FiscalYearStatus.Open ? UiText.T("مفتوحة", "Open") : UiText.T("مسودة", "Draft");
        PeriodsLabel = $"{row.ClosedPeriodCount} / {row.PeriodCount}";
    }

    public int Id { get; }
    public string Code { get; }
    public string Name { get; }
    public DateTime StartDate { get; }
    public DateTime EndDate { get; }
    public bool IsLegacy { get; }
    public string KindLabel { get; }
    public string StatusLabel { get; }
    public string PeriodsLabel { get; }
}

public sealed class AccountingPeriodItem
{
    public AccountingPeriodItem(AccountingPeriodRow row)
    {
        Id = row.Id;
        FiscalYearId = row.FiscalYearId;
        PeriodNumber = row.PeriodNumber;
        Name = row.Name;
        StartDate = row.StartDate;
        EndDate = row.EndDate;
        StatusLabel = row.IsClosed || row.Status == AccountingPeriodStatus.Closed
            ? UiText.T("مقفلة", "Closed")
            : row.Status == AccountingPeriodStatus.Open ? UiText.T("مفتوحة", "Open") : UiText.T("مسودة", "Draft");
    }

    public int Id { get; }
    public int FiscalYearId { get; }
    public int PeriodNumber { get; }
    public string Name { get; }
    public DateTime StartDate { get; }
    public DateTime EndDate { get; }
    public string StatusLabel { get; }
}
