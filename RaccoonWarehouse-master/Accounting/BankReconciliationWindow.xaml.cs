using ClosedXML.Excel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32;
using RaccoonWarehouse.Application.Service.Accounting;
using RaccoonWarehouse.Common.Loading;
using IPermissionService = RaccoonWarehouse.Core.Permissions.IPermissionService;
using PermissionOperation = RaccoonWarehouse.Domain.Enums.PermissionOperation;
using RaccoonWarehouse.Domain.Accounting.Banks.DTOs;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Helpers.Reports;
using RaccoonWarehouse.Navigation;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace RaccoonWarehouse.Accounting;

public partial class BankReconciliationWindow : Window
{
    private const string Title_ = "تسوية البنك";
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILoadingService _loadingService;
    private readonly IPermissionService _permissions;
    private BankReconciliationReportDto? _report;
    private bool _suppressSelection;

    public BankReconciliationWindow(IServiceScopeFactory scopeFactory, ILoadingService loadingService, IPermissionService permissions)
    {
        _permissions = permissions;
        _scopeFactory = scopeFactory;
        _loadingService = loadingService;

        InitializeComponent();
        UiText.ApplyWindow(this);
        LineDatePicker.SelectedDate = DateTime.Today;
        Loaded += async (_, _) => await LoadBanksAsync(null);
    }

    private BankAccountDto? SelectedBank => BankComboBox.SelectedItem as BankAccountDto;
    private BankStatementDto? SelectedStatement => StatementComboBox.SelectedItem as BankStatementDto;

    /// <summary>Runs a service call with the loading window; it is hidden before any message.</summary>
    private async Task<T?> RunAsync<T>(Func<IBankReconciliationService, Task<T>> action)
    {
        try
        {
            _loadingService.Show();
            using var scope = _scopeFactory.CreateScope();
            var result = await action(scope.ServiceProvider.GetRequiredService<IBankReconciliationService>());
            _loadingService.Hide();
            return result;
        }
        catch (Exception ex)
        {
            _loadingService.Hide();
            MessageBox.Show(this, ex.Message, Title_, MessageBoxButton.OK, MessageBoxImage.Error);
            return default;
        }
    }

    private Task<bool> RunAsync(Func<IBankReconciliationService, Task> action)
        => RunAsync(async service => { await action(service); return true; });

    private async Task LoadBanksAsync(int? selectBankId)
    {
        var data = await RunAsync(async service => new
        {
            Banks = await service.GetBankAccountsAsync(false),
            Counter = await service.GetCounterAccountsAsync()
        });
        if (data == null)
            return;

        CounterAccountComboBox.ItemsSource = data.Counter;
        _suppressSelection = true;
        BankComboBox.ItemsSource = data.Banks;
        BankComboBox.SelectedItem = data.Banks.FirstOrDefault(x => x.Id == selectBankId) ?? data.Banks.FirstOrDefault();
        _suppressSelection = false;

        if (data.Banks.Count == 0)
        {
            ClearStatementView("لا توجد حسابات بنكية. أضف حساباً من (الحسابات البنكية).");
            return;
        }
        await LoadStatementsAsync(null);
    }

    private async Task LoadStatementsAsync(int? selectStatementId)
    {
        if (SelectedBank is not { } bank)
            return;

        var statements = await RunAsync(service => service.GetStatementsAsync(bank.Id));
        if (statements == null)
            return;

        _suppressSelection = true;
        StatementComboBox.ItemsSource = statements;
        StatementComboBox.SelectedItem = statements.FirstOrDefault(x => x.Id == selectStatementId) ?? statements.FirstOrDefault();
        _suppressSelection = false;

        if (SelectedStatement is { } statement)
            await LoadReconciliationAsync(statement);
        else
            await StartNewStatementAsync();
    }

    private async Task LoadReconciliationAsync(BankStatementDto statement)
    {
        StatementDatePicker.SelectedDate = statement.StatementDate;
        OpeningTextBox.Text = statement.OpeningBalance.ToString("0.000", CultureInfo.InvariantCulture);
        ClosingTextBox.Text = statement.ClosingBalance.ToString("0.000", CultureInfo.InvariantCulture);
        StatementModeText.Text = string.Empty;
        LineDatePicker.SelectedDate = statement.StatementDate;

        _report = await RunAsync(service => service.GetReconciliationAsync(statement.Id));
        if (_report == null)
            return;

        StatementLinesGrid.ItemsSource = _report.StatementLines;
        BookLinesGrid.ItemsSource = _report.OutstandingBookLines;
        BankSideText.Text =
            $"رصيد البنك {_report.ClosingBalance:N3}  +  إيداعات بالطريق {_report.DepositsInTransit:N3}  −  مدفوعات معلّقة {_report.OutstandingPayments:N3}  =  رصيد البنك المعدّل {_report.AdjustedBankBalance:N3}";
        BookSideText.Text =
            $"رصيد الدفتر {_report.BookBalance:N3}  +  حركات بنك غير مسجّلة {_report.UnbookedBankLines:N3}  =  رصيد الدفتر المعدّل {_report.AdjustedBookBalance:N3}";
        var balanced = _report.Difference == 0m;
        DifferenceText.Text = balanced ? "الفرق: 0.000 — التسوية متوازنة." : $"الفرق: {_report.Difference:N3}";
        DifferenceText.Foreground = balanced ? Brushes.DarkGreen : Brushes.DarkRed;
        var checkOk = _report.StatementCheckDifference == 0m;
        StatementCheckText.Text = checkOk
            ? "فحص الكشف: أول المدة + الحركات = آخر المدة ✓"
            : $"فحص الكشف: أول المدة + الحركات − آخر المدة = {_report.StatementCheckDifference:N3} (حركات ناقصة أو رصيد خاطئ).";
        StatementCheckText.Foreground = checkOk ? Brushes.DarkGreen : Brushes.DarkOrange;
    }

    private async Task StartNewStatementAsync()
    {
        _suppressSelection = true;
        StatementComboBox.SelectedItem = null;
        _suppressSelection = false;
        ClearStatementView("كشف جديد: أدخل التاريخ والرصيدين ثم (حفظ الكشف).");
        StatementDatePicker.SelectedDate = DateTime.Today;
        ClosingTextBox.Text = string.Empty;
        if (SelectedBank is { } bank)
        {
            var opening = await RunAsync(service => service.SuggestOpeningBalanceAsync(bank.Id, DateTime.Today));
            OpeningTextBox.Text = opening.ToString("0.000", CultureInfo.InvariantCulture);
        }
    }

    private void ClearStatementView(string message)
    {
        _report = null;
        StatementLinesGrid.ItemsSource = null;
        BookLinesGrid.ItemsSource = null;
        BankSideText.Text = BookSideText.Text = DifferenceText.Text = StatementCheckText.Text = string.Empty;
        StatementModeText.Text = message;
    }

    // ───────────── Events ─────────────

    private async void BankComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_suppressSelection && IsLoaded)
            await LoadStatementsAsync(null);
    }

    private async void StatementComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_suppressSelection && IsLoaded && SelectedStatement is { } statement)
            await LoadReconciliationAsync(statement);
    }

    private async void NewStatementBtn_Click(object sender, RoutedEventArgs e) => await StartNewStatementAsync();

    private const string TransactionsArea = "Accounting.FinancialTransactions";

    private bool IsDenied(PermissionOperation operation)
    {
        if (_permissions.Can(TransactionsArea, operation)) return false;
        MessageBox.Show(UiText.T("ليس لديك صلاحية لتنفيذ هذه العملية.", "You do not have permission to perform this operation."), UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
        return true;
    }

    private async void SaveStatementBtn_Click(object sender, RoutedEventArgs e)
    {
        if (IsDenied(SelectedStatement == null ? PermissionOperation.Create : PermissionOperation.Edit)) return;
        if (SelectedBank is not { } bank)
            return;
        if (StatementDatePicker.SelectedDate is not DateTime date
            || !TryParseAmount(OpeningTextBox.Text, out var opening)
            || !TryParseAmount(ClosingTextBox.Text, out var closing))
        {
            MessageBox.Show(this, "أدخل تاريخ الكشف ورصيدي أول وآخر المدة.", Title_, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var id = await RunAsync(service => service.SaveStatementAsync(bank.Id, SelectedStatement?.Id, date, opening, closing));
        if (id > 0)
            await LoadStatementsAsync(id);
    }

    private async void DeleteStatementBtn_Click(object sender, RoutedEventArgs e)
    {
        if (IsDenied(PermissionOperation.Delete)) return;
        if (SelectedStatement is not { } statement)
            return;
        if (MessageBox.Show(this, $"حذف كشف {statement.StatementDate:dd/MM/yyyy} وكل حركاته ومطابقاته؟ القيود المرحّلة منه تبقى.",
                Title_, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;
        if (await RunAsync(service => service.DeleteStatementAsync(statement.Id)))
            await LoadStatementsAsync(null);
    }

    private async void BankAccountsBtn_Click(object sender, RoutedEventArgs e)
    {
        if (IsDenied(PermissionOperation.Edit)) return;
        var current = SelectedBank?.Id;
        WindowManager.ShowDialog<BankAccountsWindow>(WindowSizeType.LargeRectangle);
        await LoadBanksAsync(current);
    }

    private void LineAmountTextBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
            AddLineBtn_Click(sender, e);
    }

    private async void AddLineBtn_Click(object sender, RoutedEventArgs e)
    {
        if (IsDenied(PermissionOperation.Edit)) return;
        if (!RequireSavedStatement(out var statement))
            return;
        if (LineDatePicker.SelectedDate is not DateTime date || !TryParseAmount(LineAmountTextBox.Text, out var amount) || amount == 0m)
        {
            MessageBox.Show(this, "أدخل تاريخ الحركة ومبلغاً (موجب للإيداع، سالب للسحب).", Title_, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var line = new StatementLineDto
        {
            TransactionDate = date,
            Description = LineDescriptionTextBox.Text?.Trim() ?? string.Empty,
            Reference = LineReferenceTextBox.Text?.Trim(),
            Amount = amount
        };
        if (await RunAsync(service => service.AddLinesAsync(statement.Id, new List<StatementLineDto> { line })))
        {
            LineDescriptionTextBox.Text = LineReferenceTextBox.Text = LineAmountTextBox.Text = string.Empty;
            await LoadStatementsAsync(statement.Id);
            LineDescriptionTextBox.Focus();
        }
    }

    private async void ImportExcelBtn_Click(object sender, RoutedEventArgs e)
    {
        if (IsDenied(PermissionOperation.Edit)) return;
        if (!RequireSavedStatement(out var statement))
            return;
        var dialog = new OpenFileDialog { Filter = "Excel (*.xlsx)|*.xlsx" };
        if (dialog.ShowDialog(this) != true)
            return;

        List<StatementLineDto> lines;
        try
        {
            lines = ReadExcel(dialog.FileName);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"تعذر قراءة الملف.\n{ex.Message}", Title_, MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        if (lines.Count == 0)
        {
            MessageBox.Show(this, "لم يتم العثور على حركات. تأكد من عناوين الأعمدة في الصف الأول.", Title_, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (await RunAsync(service => service.AddLinesAsync(statement.Id, lines)))
        {
            await LoadStatementsAsync(statement.Id);
            MessageBox.Show(this, $"تم استيراد {lines.Count} حركة.", Title_, MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private async void AutoMatchBtn_Click(object sender, RoutedEventArgs e)
    {
        if (IsDenied(PermissionOperation.Post)) return;
        if (!RequireSavedStatement(out var statement))
            return;
        var count = await RunAsync(service => service.AutoMatchAsync(statement.Id));
        await LoadStatementsAsync(statement.Id);
        StatementModeText.Text = $"تمت مطابقة {count} حركة تلقائياً ({DateTime.Now:hh:mm tt}).";
    }

    private async void MatchBtn_Click(object sender, RoutedEventArgs e)
    {
        if (IsDenied(PermissionOperation.Post)) return;
        if (!RequireSavedStatement(out var statement))
            return;
        if (StatementLinesGrid.SelectedItem is not StatementLineRowDto line || BookLinesGrid.SelectedItem is not BookLineRowDto book)
        {
            MessageBox.Show(this, "اختر حركة من الكشف وقيداً من الجهة المقابلة.", Title_, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (await RunAsync(service => service.MatchAsync(line.Id, book.JournalEntryLineId)))
            await LoadStatementsAsync(statement.Id);
    }

    private async void UnmatchBtn_Click(object sender, RoutedEventArgs e)
    {
        if (IsDenied(PermissionOperation.Post)) return;
        if (!RequireSavedStatement(out var statement) || StatementLinesGrid.SelectedItem is not StatementLineRowDto line)
            return;
        if (await RunAsync(service => service.UnmatchAsync(line.Id)))
            await LoadStatementsAsync(statement.Id);
    }

    private async void DeleteLineBtn_Click(object sender, RoutedEventArgs e)
    {
        if (IsDenied(PermissionOperation.Edit)) return;
        if (!RequireSavedStatement(out var statement) || StatementLinesGrid.SelectedItem is not StatementLineRowDto line)
            return;
        if (MessageBox.Show(this, $"حذف الحركة ({line.Description}) بمبلغ {line.Amount:N3}؟", Title_,
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        if (await RunAsync(service => service.DeleteLineAsync(line.Id)))
            await LoadStatementsAsync(statement.Id);
    }

    private async void PostLineBtn_Click(object sender, RoutedEventArgs e)
    {
        if (IsDenied(PermissionOperation.Post)) return;
        if (!RequireSavedStatement(out var statement))
            return;
        if (StatementLinesGrid.SelectedItem is not StatementLineRowDto line || line.IsMatched)
        {
            MessageBox.Show(this, "اختر حركة غير مطابقة من الكشف (عمولة، فائدة...).", Title_, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (CounterAccountComboBox.SelectedItem is not LookupItemDto counter)
        {
            MessageBox.Show(this, "اختر الحساب المقابل (مثل مصاريف بنكية).", Title_, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var direction = line.Amount > 0 ? $"مدين البنك / دائن {counter.Label}" : $"مدين {counter.Label} / دائن البنك";
        if (MessageBox.Show(this, $"ترحيل قيد بتاريخ {line.TransactionDate:dd/MM/yyyy} بمبلغ {Math.Abs(line.Amount):N3}\n{direction}\nومطابقته مع الحركة؟",
                Title_, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        var entryNumber = await RunAsync(service => service.PostBankLineEntryAsync(line.Id, counter.Id));
        if (entryNumber == null)
            return;
        await LoadStatementsAsync(statement.Id);
        StatementModeText.Text = $"تم ترحيل القيد {entryNumber} ومطابقته.";
    }

    private void BackBtn_Click(object sender, RoutedEventArgs e) => Close();

    private void ExportBtn_Click(object sender, RoutedEventArgs e)
        => AccountingReportExporter.Run(sender, BuildReport, this);

    private ReportData BuildReport()
    {
        var report = new ReportData { Title = "تسوية البنك", FileName = "BankReconciliation" }
            .AddInfo("الحساب البنكي", _report?.BankLabel)
            .AddInfo("تاريخ الكشف", _report?.StatementDate.ToString("dd/MM/yyyy"))
            .AddInfo("جانب البنك", BankSideText.Text)
            .AddInfo("جانب الدفتر", BookSideText.Text)
            .AddInfo("النتيجة", DifferenceText.Text)
            .AddInfo("فحص الكشف", StatementCheckText.Text);
        report.Sections.Add(AccountingReportExporter.FromDataGrid(StatementLinesGrid, "حركات كشف البنك"));
        report.Sections.Add(AccountingReportExporter.FromDataGrid(BookLinesGrid, "قيود غير مسوّاة"));
        return report;
    }

    // ───────────── Helpers ─────────────

    private bool RequireSavedStatement(out BankStatementDto statement)
    {
        statement = SelectedStatement!;
        if (statement != null)
            return true;
        MessageBox.Show(this, "احفظ الكشف أولاً أو اختر كشفاً.", Title_, MessageBoxButton.OK, MessageBoxImage.Information);
        return false;
    }

    private static bool TryParseAmount(string? text, out decimal value)
    {
        value = 0m;
        if (string.IsNullOrWhiteSpace(text))
            return false;
        var sb = new StringBuilder();
        foreach (var ch in text.Trim())
        {
            if (ch >= '٠' && ch <= '٩') sb.Append((char)('0' + (ch - '٠')));
            else if (ch >= '۰' && ch <= '۹') sb.Append((char)('0' + (ch - '۰')));
            else if (ch == '٫') sb.Append('.');
            else if (ch == ',' || ch == '٬' || ch == ' ') continue;
            else if (ch == '−') sb.Append('-');
            else sb.Append(ch);
        }
        return decimal.TryParse(sb.ToString(), NumberStyles.Number, CultureInfo.InvariantCulture, out value);
    }

    /// <summary>
    /// Reads the first sheet: row 1 = headers. Date, description, reference, then either an amount column
    /// (+ deposit / − withdrawal) or separate deposit (credit) and withdrawal (debit) columns.
    /// </summary>
    private static List<StatementLineDto> ReadExcel(string path)
    {
        using var workbook = new XLWorkbook(path);
        var sheet = workbook.Worksheets.First();
        var used = sheet.RangeUsed();
        if (used == null)
            return new List<StatementLineDto>();

        int? Find(params string[] names)
        {
            foreach (var cell in used.FirstRow().Cells())
            {
                var header = cell.GetString().Trim().ToLowerInvariant();
                if (names.Any(n => header.Contains(n)))
                    return cell.Address.ColumnNumber;
            }
            return null;
        }

        var dateCol = Find("تاريخ", "date") ?? throw new InvalidOperationException("عمود التاريخ غير موجود.");
        var descCol = Find("بيان", "وصف", "تفاصيل", "description", "details", "narrative");
        var refCol = Find("مرجع", "reference", "ref", "cheque", "شيك");
        var amountCol = Find("مبلغ", "amount");
        var depositCol = Find("إيداع", "ايداع", "دائن", "credit", "deposit");
        var withdrawCol = Find("سحب", "مدين", "debit", "withdraw");
        if (amountCol == null && depositCol == null && withdrawCol == null)
            throw new InvalidOperationException("لا يوجد عمود مبلغ أو إيداع/سحب.");

        decimal Number(IXLRow row, int? col)
        {
            if (col == null) return 0m;
            var cell = row.Cell(col.Value);
            if (cell.DataType == XLDataType.Number) return (decimal)cell.GetDouble();
            return TryParseAmount(cell.GetString(), out var v) ? v : 0m;
        }

        var result = new List<StatementLineDto>();
        foreach (var row in sheet.RowsUsed().Skip(1))
        {
            var dateCell = row.Cell(dateCol);
            DateTime date;
            if (dateCell.DataType == XLDataType.DateTime) date = dateCell.GetDateTime();
            else if (!DateTime.TryParseExact(dateCell.GetString().Trim(), new[] { "dd/MM/yyyy", "d/M/yyyy", "yyyy-MM-dd", "dd-MM-yyyy" },
                         CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
                continue;

            var amount = amountCol != null ? Number(row, amountCol) : Number(row, depositCol) - Math.Abs(Number(row, withdrawCol));
            if (amount == 0m)
                continue;

            result.Add(new StatementLineDto
            {
                TransactionDate = date.Date,
                Description = descCol != null ? row.Cell(descCol.Value).GetString().Trim() : string.Empty,
                Reference = refCol != null ? row.Cell(refCol.Value).GetString().Trim() : null,
                Amount = Math.Round(amount, 3, MidpointRounding.AwayFromZero)
            });
        }
        return result;
    }
}
