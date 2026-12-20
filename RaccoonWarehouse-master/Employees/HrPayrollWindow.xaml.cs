using Microsoft.Extensions.DependencyInjection;
using RaccoonWarehouse.Application.Service.HR;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.HR;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Helpers.Printing;
using RaccoonWarehouse.Helpers.Reports;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace RaccoonWarehouse.Employees;

/// <summary>
/// Monthly payroll: generate the draft from salaries, adjustments and the attendance review,
/// see where every figure came from, edit a draft row, then approve and mark as paid.
/// </summary>
public partial class HrPayrollWindow : Window
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    private readonly IHrService _hr;
    private readonly IServiceScopeFactory _scopeFactory;
    private List<PayrollDetailDto> _allRows = new();
    private List<PayrollDetailDto> _rows = new();

    public HrPayrollWindow(IHrService hr, IServiceScopeFactory scopeFactory)
    {
        _hr = hr;
        _scopeFactory = scopeFactory;
        InitializeComponent();
        TitleText.Text = UiText.T("الرواتب الشهرية", "Monthly payroll");
        SubtitleText.Text = UiText.T("راجع دوام الشهر، أنشئ المسودة، ثم اعتمد الكشف.", "Review the month's attendance, generate the draft, then approve the payroll.");
        MonthLabel.Text = UiText.T("شهر الراتب", "Payroll month");
        SearchLabel.Text = UiText.T("بحث باسم الموظف", "Search by employee name");
        ReviewButton.Content = UiText.T("مراجعة دوام الشهر", "Attendance review");
        GenerateButton.Content = UiText.T("إنشاء مسودة", "Generate draft");
        RegenerateButton.Content = UiText.T("إعادة إنشاء المسودة", "Regenerate draft");
        ApproveButton.Content = UiText.T("اعتماد الكشف", "Approve payroll");
        PaidButton.Content = UiText.T("تسجيل كمدفوع", "Mark as paid");
        PrintSheetButton.Content = UiText.T("طباعة الكشف", "Print payroll sheet");
        PrintSlipsButton.Content = UiText.T("طباعة كل القسائم", "Print all payslips");
        RefreshButton.Content = UiText.T("تحديث", "Refresh");
        ClearButton.Content = UiText.T("مسح", "Clear");
        EmployeesLabel.Text = UiText.T("عدد الموظفين", "Employees");
        GrossLabel.Text = UiText.T("إجمالي الاستحقاقات", "Gross total");
        DeductionsLabel.Text = UiText.T("إجمالي الخصومات", "Total deductions");
        NetLabel.Text = UiText.T("إجمالي الصافي", "Net total");
        StatusLabel.Text = UiText.T("حالة الكشف", "Payroll status");
        EmployeeColumn.Header = UiText.T("الموظف", "Employee");
        BasicColumn.Header = UiText.T("الأساسي", "Basic");
        AllowancesColumn.Header = UiText.T("البدلات", "Allowances");
        BonusesColumn.Header = UiText.T("المكافآت", "Bonuses");
        OvertimeColumn.Header = UiText.T("الإضافي", "Overtime");
        GrossColumn.Header = UiText.T("الإجمالي", "Gross");
        AttendanceColumn.Header = UiText.T("خصم الدوام", "Attendance deduction");
        DeductionsColumn.Header = UiText.T("الخصومات", "Deductions");
        SocialColumn.Header = UiText.T("الضمان", "Social security");
        NetColumn.Header = UiText.T("الصافي", "Net");
        ActionsColumn.Header = UiText.T("الإجراءات", "Actions");
        EmptyText.Text = UiText.T("لا يوجد كشف رواتب لهذا الشهر. اضغط «إنشاء مسودة».", "No payroll for this month. Press \"Generate draft\".");
        PayrollMonth.SelectedDate = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        Loaded += async (_, _) => await RefreshAsync();
    }

    private DateTime SelectedMonth
    {
        get
        {
            var date = PayrollMonth.SelectedDate ?? DateTime.Today;
            return new DateTime(date.Year, date.Month, 1);
        }
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();

    private async void PayrollMonth_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded)
            await RefreshAsync();
    }

    // Overtime approval and late-deduction decisions for the selected month, before the payroll is generated.
    private void Review_Click(object sender, RoutedEventArgs e)
        => new PayrollAttendanceReviewWindow(_scopeFactory, PayrollMonth.SelectedDate) { Owner = this }.ShowDialog();

    private async void Generate_Click(object sender, RoutedEventArgs e) => await GenerateAsync(false);

    private async void Regenerate_Click(object sender, RoutedEventArgs e)
    {
        var answer = MessageBox.Show(
            this,
            UiText.T(
                "سيُحذف كشف المسودة الحالي ويُحسب من جديد من الدوام والمراجعة والتعديلات المعتمدة.\nأي تعديل يدوي على رواتب هذا الشهر سيضيع. متابعة؟",
                "The current draft will be deleted and recalculated from attendance, the review and approved adjustments.\nAny manual edit to this month's salaries will be lost. Continue?"),
            UiText.T("إعادة إنشاء المسودة", "Regenerate draft"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No);
        if (answer == MessageBoxResult.Yes)
            await GenerateAsync(true);
    }

    private async Task GenerateAsync(bool replaceDraft)
    {
        var title = UiText.T("الرواتب", "Payroll");
        try
        {
            var month = SelectedMonth;
            // Overtime that is not approved and late deductions still waiting are left out of the payroll.
            var waiting = await CountWaitingAsync(month);
            if (waiting > 0)
            {
                var answer = MessageBox.Show(
                    this,
                    UiText.T(
                        $"{waiting} موظف ما زال بانتظار قرار في «مراجعة دوام الشهر».\nالإضافي غير المعتمد وخصم التأخير غير المثبّت لن يدخلا الكشف.\nإنشاء المسودة الآن؟",
                        $"{waiting} employee(s) still wait for a decision in \"Attendance review\".\nUnapproved overtime and unconfirmed late deductions will not be included.\nGenerate the draft now?"),
                    title,
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question,
                    MessageBoxResult.No);
                if (answer != MessageBoxResult.Yes)
                    return;
            }

            var result = await _hr.GeneratePayrollAsync(month, replaceDraft);
            MessageBox.Show(
                this,
                result.Success ? UiText.T("تم إنشاء مسودة الرواتب بنجاح.", "Payroll draft generated successfully.") : result.Message,
                UiText.T(result.Success ? "نجاح" : "تعذر إنشاء المسودة", result.Success ? "Success" : "Could not generate draft"),
                MessageBoxButton.OK,
                result.Success ? MessageBoxImage.Information : MessageBoxImage.Warning);
            if (result.Success)
                await RefreshAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // Employees with proposed overtime not approved yet, or a late deduction with no decision.
    private async Task<int> CountWaitingAsync(DateTime month)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var review = await scope.ServiceProvider.GetRequiredService<IHrService>().GetPayrollAttendanceReviewAsync(month);
        return review.Count(r =>
            ((r.Summary.OvertimeMinutes > 0 || r.Summary.HolidayOvertimeMinutes > 0) && !r.OvertimeApproved)
            || (r.Summary.LateDeductionAmount > 0m && r.LateDecision == PayrollAttendanceReviewRowDto.LateWaiting));
    }

    private async void Approve_Click(object sender, RoutedEventArgs e) => await ChangeStatusAsync(PayrollStatus.Approved);

    private async void Paid_Click(object sender, RoutedEventArgs e) => await ChangeStatusAsync(PayrollStatus.Paid);

    private void DetailsButton_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is Button button)
            button.Content = UiText.T("تفصيل", "Details");
    }

    private void EditButton_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is Button button)
            button.Content = UiText.T("تعديل", "Edit");
    }

    private void Details_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: PayrollDetailDto row })
            ShowBreakdown(row);
    }

    private void PayrollGrid_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (PayrollGrid.SelectedItem is PayrollDetailDto row)
            ShowBreakdown(row);
    }

    private async void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: PayrollDetailDto row }) return;
        if (row.Status != PayrollStatus.Draft)
        {
            MessageBox.Show(this, UiText.T("لا يمكن تعديل كشف تم اعتماده أو دفعه.", "Approved or paid payroll cannot be edited."), UiText.T("تعديل الراتب", "Edit payroll"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var editor = new PayrollEditWindow(_hr, row) { Owner = this };
        if (editor.ShowDialog() == true) await RefreshAsync();
    }

    private async Task ChangeStatusAsync(PayrollStatus status)
    {
        var row = _allRows.FirstOrDefault();
        if (row == null) { MessageBox.Show(this, UiText.T("لا يوجد كشف رواتب لهذا الشهر.", "There is no payroll for this month."), UiText.T("الرواتب", "Payroll"), MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        try
        {
            var result = await _hr.SetPayrollStatusAsync(row.PayrollPeriodId, status);
            var successText = status == PayrollStatus.Approved ? UiText.T("تم اعتماد كشف الرواتب بنجاح.", "Payroll approved successfully.") : UiText.T("تم تسجيل كشف الرواتب كمدفوع.", "Payroll marked as paid successfully.");
            MessageBox.Show(this, result.Success ? successText : result.Message, UiText.T(result.Success ? "نجاح" : "تعذر تنفيذ العملية", result.Success ? "Success" : "Could not complete operation"), MessageBoxButton.OK, result.Success ? MessageBoxImage.Information : MessageBoxImage.Warning);
            if (result.Success) await RefreshAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, UiText.T("الرواتب", "Payroll"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        EmployeeSearch.Clear();
        PayrollMonth.SelectedDate = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
    }

    private void EmployeeSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (IsLoaded)
            ApplyView();
    }

    private async Task RefreshAsync()
    {
        try
        {
            _allRows = (await _hr.GetPayrollDetailsAsync(SelectedMonth)).ToList();
            ApplyView();
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, UiText.T("الرواتب", "Payroll"), MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    // The search only filters what is shown; status and buttons follow the whole month.
    private void ApplyView()
    {
        var search = EmployeeSearch.Text.Trim();
        _rows = _allRows.Where(x => search.Length == 0 || x.EmployeeName.Contains(search, StringComparison.CurrentCultureIgnoreCase)).ToList();
        PayrollGrid.ItemsSource = _rows;
        EmptyText.Visibility = _allRows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmployeesCount.Text = _rows.Count.ToString(Invariant);
        GrossTotal.Text = _rows.Sum(x => x.GrossAmount).ToString("N3", Invariant);
        DeductionsTotal.Text = _rows.Sum(x => x.UnpaidAbsence + x.Deductions + x.EmployeeSocialSecurity).ToString("N3", Invariant);
        NetTotal.Text = _rows.Sum(x => x.NetAmount).ToString("N3", Invariant);

        var status = _allRows.Count == 0 ? (PayrollStatus?)null : _allRows[0].Status;
        PeriodStatus.Text = status == null ? UiText.T("لا يوجد", "Not generated") : GetStatusText(status.Value);
        GenerateButton.IsEnabled = status == null;
        RegenerateButton.IsEnabled = status == PayrollStatus.Draft;
        ApproveButton.IsEnabled = status == PayrollStatus.Draft;
        PaidButton.IsEnabled = status == PayrollStatus.Approved;
        PrintSheetButton.IsEnabled = PrintSlipsButton.IsEnabled = _rows.Count > 0;
    }

    // Small window that lists where every figure of one salary came from.
    private void ShowBreakdown(PayrollDetailDto row)
    {
        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock { Text = row.EmployeeName, FontSize = 18, FontWeight = FontWeights.Bold });
        panel.Children.Add(new TextBlock
        {
            Text = row.PeriodMonth.ToString("yyyy-MM", Invariant) + " · " + GetStatusText(row.Status),
            Foreground = new SolidColorBrush(Color.FromRgb(0x5B, 0x6B, 0x7A)),
            Margin = new Thickness(0, 2, 0, 12)
        });

        var lines = row.Lines ?? Array.Empty<PayrollLineDto>();
        if (lines.Count == 0)
        {
            panel.Children.Add(new TextBlock
            {
                Text = UiText.T("لا يوجد تفصيل محفوظ لهذا الراتب (أُنشئ قبل ربط الرواتب بالدوام).", "No saved breakdown for this salary (generated before payroll was linked to attendance)."),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 10)
            });
        }
        foreach (var line in lines)
        {
            // Stored as "Arabic | English".
            var parts = line.Description.Split(" | ", 2);
            var text = parts.Length == 2 ? UiText.T(parts[0], parts[1]) : line.Description;
            panel.Children.Add(BreakdownRow(text, line.Amount == 0m ? "—" : line.Amount.ToString("+0.000;-0.000", Invariant), line.Amount < 0m, false));
        }

        panel.Children.Add(new Separator { Margin = new Thickness(0, 8, 0, 8) });
        panel.Children.Add(BreakdownRow(UiText.T("الإجمالي", "Gross"), row.GrossAmount.ToString("N3", Invariant), false, true));
        panel.Children.Add(BreakdownRow(UiText.T("خصم الدوام (غياب، إجازة بدون راتب، تأخير)", "Attendance deduction (absence, unpaid leave, late)"), row.UnpaidAbsence.ToString("N3", Invariant), true, false));
        if (row.LateDeduction > 0m)
            panel.Children.Add(BreakdownRow(UiText.T("   منها تأخير", "   of which late"), row.LateDeduction.ToString("N3", Invariant), true, false));
        panel.Children.Add(BreakdownRow(UiText.T("الخصومات", "Deductions"), row.Deductions.ToString("N3", Invariant), true, false));
        panel.Children.Add(BreakdownRow(UiText.T("ضمان الموظف", "Employee social security"), row.EmployeeSocialSecurity.ToString("N3", Invariant), true, false));
        panel.Children.Add(BreakdownRow(UiText.T("الصافي", "Net"), row.NetAmount.ToString("N3", Invariant), false, true));
        panel.Children.Add(new TextBlock
        {
            Text = UiText.T("ضمان صاحب العمل: ", "Employer social security: ") + row.EmployerSocialSecurity.ToString("N3", Invariant),
            Foreground = new SolidColorBrush(Color.FromRgb(0x5B, 0x6B, 0x7A)),
            FontSize = 12,
            Margin = new Thickness(0, 10, 0, 0)
        });

        var close = new Button { Content = UiText.T("إغلاق", "Close"), MinWidth = 110, Margin = new Thickness(0, 16, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, IsCancel = true, IsDefault = true };
        if (TryFindResource("Doc.SecondaryButton") is Style style)
            close.Style = style;
        var print = new Button { Content = UiText.T("طباعة القسيمة", "Print payslip"), MinWidth = 130, Margin = new Thickness(0, 16, 8, 0) };
        if (close.Style != null)
            print.Style = close.Style;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(print);
        buttons.Children.Add(close);
        panel.Children.Add(buttons);

        var dialog = new Window
        {
            Owner = this,
            Title = UiText.T("تفصيل الراتب", "Salary breakdown"),
            Width = 560,
            SizeToContent = SizeToContent.Height,
            MaxHeight = 760,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            FlowDirection = UiText.CurrentFlowDirection,
            FontFamily = FontFamily,
            FontSize = 14,
            Background = Brushes.White,
            Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = panel }
        };
        close.Click += (_, _) => dialog.Close();
        print.Click += (_, _) => PreviewPayslips(new[] { row }, dialog);
        dialog.ShowDialog();
    }

    // ---- Printing (shared preview: print / PDF / Excel) ----

    private void PrintSheet_Click(object sender, RoutedEventArgs e) => AccountingReportExporter.Show(PreviewAction.Print, BuildSheetReport, this);

    private void PrintSlips_Click(object sender, RoutedEventArgs e) => PreviewPayslips(_rows.ToList(), this);

    // Payslips as finished documents (one page per employee) in the document preview: Print / PDF only.
    private static void PreviewPayslips(IReadOnlyList<PayrollDetailDto> rows, Window owner)
    {
        if (rows.Count == 0)
        {
            MessageBox.Show(UiText.T("لا توجد رواتب للطباعة.", "There are no salaries to print."), UiText.T("تنبيه", "Notice"));
            return;
        }
        try
        {
            var branding = RaccoonWarehouse.Helpers.Pdf.DocumentPrintRuntime.Branding();
            var month = MonthText(rows[0].PeriodMonth);
            var document = new RaccoonWarehouse.Helpers.Pdf.FormDocumentSet(UiText.T("قسائم الرواتب ", "Payslips ") + month, "Payslips-" + month,
                rows.Select(x => BuildPayslip(x, branding)));
            RaccoonWarehouse.Helpers.Pdf.DocumentPrintRuntime.Preview(document, owner);
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, UiText.T("خطأ", "Error")); }
    }

    private static string MonthText(DateTime month) => month.ToString("yyyy-MM", Invariant);

    // The month's table as shown (search filter included), with a totals row.
    private ReportData BuildSheetReport()
    {
        var rows = _rows.ToList();
        var report = new ReportData { Title = UiText.T("كشف الرواتب", "Payroll sheet"), FileName = "Payroll-" + MonthText(SelectedMonth) }
            .AddInfo(UiText.T("الشهر", "Month"), MonthText(SelectedMonth))
            .AddInfo(UiText.T("حالة الكشف", "Payroll status"), PeriodStatus.Text)
            .AddInfo(UiText.T("عدد الموظفين", "Employees"), rows.Count.ToString(Invariant))
            .AddInfo(UiText.T("بحث", "Search"), EmployeeSearch.Text);

        var headers = new[]
        {
            UiText.T("الموظف", "Employee"), UiText.T("الأساسي", "Basic"), UiText.T("البدلات", "Allowances"), UiText.T("المكافآت", "Bonuses"),
            UiText.T("الإضافي", "Overtime"), UiText.T("الإجمالي", "Gross"), UiText.T("خصم الدوام", "Attendance deduction"),
            UiText.T("الخصومات", "Deductions"), UiText.T("الضمان", "Social security"), UiText.T("الصافي", "Net")
        };
        var section = ReportSection.Create(headers, rows, x => new object?[]
        {
            x.EmployeeName, x.BasicSalary, x.Allowances, x.Bonuses, x.Overtime, x.GrossAmount, x.UnpaidAbsence, x.Deductions, x.EmployeeSocialSecurity, x.NetAmount
        });
        if (rows.Count > 1)
        {
            section.Rows.Add(new object?[]
            {
                UiText.T("المجموع", "Total"), rows.Sum(x => x.BasicSalary), rows.Sum(x => x.Allowances), rows.Sum(x => x.Bonuses), rows.Sum(x => x.Overtime),
                rows.Sum(x => x.GrossAmount), rows.Sum(x => x.UnpaidAbsence), rows.Sum(x => x.Deductions), rows.Sum(x => x.EmployeeSocialSecurity), rows.Sum(x => x.NetAmount)
            });
        }
        return report.AddSection(section);
    }

    // One payslip per employee: the saved lines, then the summary.
    // Payslip document: one page per employee, values exactly as calculated (locked).
    private static RaccoonWarehouse.Helpers.Pdf.FormDocument BuildPayslip(PayrollDetailDto row, RaccoonWarehouse.Domain.Settings.DocumentBranding branding)
    {
        static string N(decimal value) => RaccoonWarehouse.Helpers.Pdf.FormDocument.N(value);
        var lines = new List<string[]>();
        foreach (var line in row.Lines ?? Array.Empty<PayrollLineDto>())
        {
            // Stored as "Arabic | English"; zero-amount lines are notes.
            var parts = line.Description.Split(" | ", 2);
            lines.Add(new[] { parts.Length == 2 ? UiText.T(parts[0], parts[1]) : line.Description, line.Amount == 0m ? "—" : N(line.Amount) });
        }
        if (lines.Count == 0)
        {
            lines.Add(new[] { UiText.T("الراتب الأساسي", "Basic salary"), N(row.BasicSalary) });
            lines.Add(new[] { UiText.T("البدلات", "Allowances"), N(row.Allowances) });
            lines.Add(new[] { UiText.T("المكافآت", "Bonuses"), N(row.Bonuses) });
            lines.Add(new[] { UiText.T("الإضافي", "Overtime"), N(row.Overtime) });
        }
        var month = MonthText(row.PeriodMonth);
        return new RaccoonWarehouse.Helpers.Pdf.FormDocument
        {
            FileName = "Payslip-" + month + "-" + row.EmployeeId.ToString(Invariant),
            Title = UiText.T("قسيمة راتب", "Payslip"),
            Number = month,
            Branding = branding,
            Info = new()
            {
                new(UiText.T("الموظف", "Employee"), row.EmployeeName),
                new(UiText.T("رقم الموظف", "Employee no."), row.EmployeeId.ToString(Invariant)),
                new(UiText.T("الشهر", "Month"), month),
                new(UiText.T("حالة الكشف", "Payroll status"), GetStatusText(row.Status)),
            },
            Tables = new()
            {
                new RaccoonWarehouse.Helpers.Pdf.FormTable
                {
                    Title = UiText.T("تفاصيل الراتب", "Salary details"),
                    Headers = new[] { UiText.T("البند", "Item"), UiText.T("المبلغ", "Amount") },
                    Widths = new float[] { 4f, 1.4f },
                    Rows = lines
                }
            },
            Totals = new()
            {
                new(UiText.T("الإجمالي", "Gross"), N(row.GrossAmount)),
                new(UiText.T("خصم الدوام (غياب، إجازة بدون راتب، تأخير)", "Attendance deduction (absence, unpaid leave, late)"), N(-row.UnpaidAbsence)),
                new(UiText.T("الخصومات", "Deductions"), N(-row.Deductions)),
                new(UiText.T("ضمان الموظف", "Employee social security"), N(-row.EmployeeSocialSecurity)),
                new(UiText.T("الصافي المستحق", "Net pay"), N(row.NetAmount)),
            },
            Signatures = new[] { UiText.T("توقيع الموظف بالاستلام", "Employee signature"), UiText.T("المحاسب", "Accountant"), UiText.T("المدير", "Manager") }
        };
    }

    private static Grid BreakdownRow(string text, string amount, bool isDeduction, bool isTotal)
    {
        var grid = new Grid { Margin = new Thickness(0, 3, 0, 3) };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var weight = isTotal ? FontWeights.Bold : FontWeights.Normal;
        grid.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontWeight = weight, Margin = new Thickness(0, 0, 12, 0) });
        var value = new TextBlock
        {
            Text = amount,
            FontWeight = isTotal ? FontWeights.Bold : FontWeights.SemiBold,
            FlowDirection = FlowDirection.LeftToRight,
            Foreground = isDeduction ? new SolidColorBrush(Color.FromRgb(0xC6, 0x28, 0x28)) : Brushes.Black
        };
        Grid.SetColumn(value, 1);
        grid.Children.Add(value);
        return grid;
    }

    private static string GetStatusText(PayrollStatus status) => status switch { PayrollStatus.Draft => UiText.T("مسودة", "Draft"), PayrollStatus.Approved => UiText.T("معتمد", "Approved"), PayrollStatus.Paid => UiText.T("مدفوع", "Paid"), _ => status.ToString() };
}
