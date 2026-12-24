using RaccoonWarehouse.Application.Service.Insurance;
using RaccoonWarehouse.Domain.Insurance;
using RaccoonWarehouse.Helpers;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Helpers.Reports;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace RaccoonWarehouse.Insurance;

public static class InsuranceReportKeys
{
    public const string Sales = "Insurance.Reports.Sales";
    public const string Companies = "Insurance.Reports.Companies";
    public const string Aging = "Insurance.Reports.Aging";
    public const string Rejections = "Insurance.Reports.Rejections";
    public const string Payments = "Insurance.Reports.Payments";

    public static bool IsReport(string key) => key is Sales or Companies or Aging or Rejections or Payments;

    public static string Title(string key) => key switch
    {
        Sales => UiText.T("مبيعات التأمين", "Insurance sales"),
        Companies => UiText.T("ملخص شركات التأمين", "Insurance companies summary"),
        Aging => UiText.T("أعمار ذمم التأمين", "Insurance receivables aging"),
        Rejections => UiText.T("المرفوضات والخصومات", "Rejections and deductions"),
        _ => UiText.T("دفعات شركات التأمين", "Insurance company payments")
    };
}

/// <summary>One window for all insurance reports; the report key decides the columns and the query. Read-only.</summary>
public partial class InsuranceReportWindow : Window
{
    private readonly InsuranceReportService _reports;
    private readonly IInsuranceManagementService _insurance;
    private readonly ReportPeriodFilter _period;
    private string _key = InsuranceReportKeys.Sales;
    private bool _ready;

    public InsuranceReportWindow(InsuranceReportService reports, IInsuranceManagementService insurance)
    {
        _reports = reports;
        _insurance = insurance;
        InitializeComponent();
        _period = ReportPeriodFilter.Attach(PeriodComboBox, FromPicker, ToPicker, "Insurance.Management", LoadAsync, "this-month");
        UiText.ApplyWindow(this);
    }

    /// <summary>Also called when the window is already open and another report is chosen.</summary>
    public async void ShowReport(string key)
    {
        _key = key;
        Title = TitleText.Text = InsuranceReportKeys.Title(key);
        SubtitleText.Text = Subtitle(key);
        HelpIcon.SetText(ReportHelpButton, Help(key));
        PeriodPanel.Visibility = key == InsuranceReportKeys.Aging ? Visibility.Collapsed : Visibility.Visible;
        ReportGrid.ItemsSource = null;
        SummaryText.Text = string.Empty;
        BuildColumns();
        if (_ready) await LoadAsync();
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        if (_ready) return;
        try
        {
            var companies = await BusyGuard.RunAsync(this, () => _insurance.GetCompaniesAsync());
            if (!companies.Success) throw new InvalidOperationException(companies.Message);
            var list = new[] { new InsuranceCompanyDto { Id = 0, Name = UiText.T("كل الشركات", "All companies") } }
                .Concat(companies.Data ?? new()).ToList();
            InsuranceUi.Search(CompanyFilter, list, x => x.Name);
            CompanyFilter.SelectedItem = list[0];
            _ready = true;
        }
        catch (Exception ex)
        {
            ShowError(ex);
            return;
        }
        await LoadAsync();
    }

    private async void Show_Click(object sender, RoutedEventArgs e) => await LoadAsync();

    private async Task LoadAsync()
    {
        if (!_ready || BusyGuard.IsBusy(this)) return;
        if (CompanyFilter.SelectedItem is not InsuranceCompanyDto company || company.Name != CompanyFilter.Text)
        {
            MessageBox.Show(this, UiText.T("اختر شركة من القائمة.", "Select a company from the list."), Title);
            return;
        }
        _period.EnsureAllowed();
        var key = _key;
        var from = FromPicker.SelectedDate ?? DateTime.MinValue;
        var to = ToPicker.SelectedDate ?? DateTime.MinValue;
        // Aging has no period: it is always as of today.
        if (key != InsuranceReportKeys.Aging && (from == DateTime.MinValue || to == DateTime.MinValue || from > to))
        {
            MessageBox.Show(this, UiText.T("اختر فترة صحيحة.", "Select a valid date range."), Title);
            return;
        }

        int? companyId = company.Id > 0 ? company.Id : null;
        try
        {
            switch (key)
            {
                case InsuranceReportKeys.Sales:
                    var sales = await BusyGuard.RunAsync(this, () => _reports.GetSalesAsync(companyId, from, to));
                    ReportGrid.ItemsSource = sales.Select(x => new SalesRow(x)).ToList();
                    SummaryText.Text = Summary((UiText.T("الفواتير", "Invoices"), sales.Count.ToString()),
                        (UiText.T("الإجمالي قبل الخصم", "Gross"), N(sales.Sum(x => x.GrossAmount))),
                        (UiText.T("الخصم التعاقدي", "Contractual discount"), N(sales.Sum(x => x.ContractualDiscount))),
                        (UiText.T("حصة المريض", "Patient share"), N(sales.Sum(x => x.PatientAmount))),
                        (UiText.T("حصة الشركة", "Insurer share"), N(sales.Sum(x => x.InsurerAmount))),
                        (UiText.T("المرتجع", "Returned"), N(sales.Sum(x => x.ReturnedAmount))));
                    break;
                case InsuranceReportKeys.Companies:
                    var summary = await BusyGuard.RunAsync(this, () => _reports.GetCompanySummaryAsync(companyId, from, to));
                    ReportGrid.ItemsSource = summary;
                    SummaryText.Text = Summary((UiText.T("المطالبات", "Claims"), summary.Sum(x => x.ClaimCount).ToString()),
                        (UiText.T("المقدم", "Submitted"), N(summary.Sum(x => x.Submitted))),
                        (UiText.T("المعتمد", "Approved"), N(summary.Sum(x => x.Approved))),
                        (UiText.T("المرفوض والخصم", "Rejected and deducted"), N(summary.Sum(x => x.Rejected + x.Deduction))),
                        (UiText.T("المدفوع", "Paid"), N(summary.Sum(x => x.Paid))),
                        (UiText.T("المتبقي", "Outstanding"), N(summary.Sum(x => x.Outstanding))));
                    break;
                case InsuranceReportKeys.Aging:
                    var aging = await BusyGuard.RunAsync(this, () => _reports.GetAgingAsync(companyId));
                    ReportGrid.ItemsSource = aging;
                    SummaryText.Text = Summary((UiText.T("المطالبات", "Claims"), aging.Sum(x => x.ClaimCount).ToString()),
                        (UiText.T("المستحق على الشركات", "Total due"), N(aging.Sum(x => x.Total))),
                        (UiText.T("أقدم من 90 يوم", "Older than 90 days"), N(aging.Sum(x => x.Days91To120 + x.Over120))));
                    break;
                case InsuranceReportKeys.Rejections:
                    var rejections = await BusyGuard.RunAsync(this, () => _reports.GetRejectionsAsync(companyId, from, to));
                    ReportGrid.ItemsSource = rejections;
                    SummaryText.Text = Summary((UiText.T("المطالبات", "Claims"), rejections.Count.ToString()),
                        (UiText.T("المقدم", "Submitted"), N(rejections.Sum(x => x.Submitted))),
                        (UiText.T("المرفوض", "Rejected"), N(rejections.Sum(x => x.Rejected))),
                        (UiText.T("الخصم", "Deduction"), N(rejections.Sum(x => x.Deduction))));
                    break;
                default:
                    var payments = await BusyGuard.RunAsync(this, () => _reports.GetPaymentsAsync(companyId, from, to));
                    ReportGrid.ItemsSource = payments;
                    SummaryText.Text = Summary((UiText.T("الدفعات", "Payments"), payments.Count.ToString()),
                        (UiText.T("إجمالي المقبوض", "Total received"), N(payments.Sum(x => x.Amount))));
                    break;
            }
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
        // Another report was chosen from the dashboard while this one was loading.
        if (key != _key) await LoadAsync();
    }

    private void BuildColumns()
    {
        ReportGrid.Columns.Clear();
        switch (_key)
        {
            case InsuranceReportKeys.Sales:
                Date("التاريخ", "Date", "Row.Date"); Code("رقم الفاتورة", "Invoice no.", "Row.InvoiceNumber");
                Words("شركة التأمين", "Insurance company", "Row.CompanyName"); Words("المريض", "Patient", "Row.PatientName");
                Code("رقم العضوية", "Member no.", "Row.MemberNumber"); Money("الإجمالي قبل الخصم", "Gross", "Row.GrossAmount");
                Money("الخصم التعاقدي", "Contractual discount", "Row.ContractualDiscount"); Money("حصة المريض", "Patient share", "Row.PatientAmount");
                Money("حصة الشركة", "Insurer share", "Row.InsurerAmount"); Money("المرتجع", "Returned", "Row.ReturnedAmount");
                Code("حالة المطالبة", "Claim status", "StatusLabel");
                break;
            case InsuranceReportKeys.Companies:
                Words("شركة التأمين", "Insurance company", "CompanyName"); Code("المطالبات", "Claims", "ClaimCount", 90);
                Money("المقدم", "Submitted", "Submitted"); Money("بانتظار القرار", "Undecided", "Undecided"); Money("المعتمد", "Approved", "Approved");
                Money("المرفوض", "Rejected", "Rejected"); Money("الخصم", "Deduction", "Deduction"); Money("المدفوع", "Paid", "Paid");
                Money("المتبقي", "Outstanding", "Outstanding"); Code("نسبة الرفض %", "Rejection %", "RejectionPercent", 95, "0.0");
                Code("متوسط أيام القرار", "Avg. decision days", "AverageDecisionDays", 105, "0.0");
                break;
            case InsuranceReportKeys.Aging:
                Words("شركة التأمين", "Insurance company", "CompanyName"); Code("المطالبات", "Claims", "ClaimCount", 90);
                Money("0-30 يوم", "0-30 days", "Days0To30"); Money("31-60 يوم", "31-60 days", "Days31To60");
                Money("61-90 يوم", "61-90 days", "Days61To90"); Money("91-120 يوم", "91-120 days", "Days91To120");
                Money("أكثر من 120 يوم", "Over 120 days", "Over120"); Money("الإجمالي", "Total", "Total");
                Code("أقدم مطالبة (يوم)", "Oldest claim (days)", "OldestDays", 110);
                break;
            case InsuranceReportKeys.Rejections:
                Date("تاريخ القرار", "Decision date", "DecisionDate"); Code("رقم الفاتورة", "Invoice no.", "InvoiceNumber");
                Words("شركة التأمين", "Insurance company", "CompanyName"); Words("المريض", "Patient", "PatientName");
                Money("المقدم", "Submitted", "Submitted"); Money("المعتمد", "Approved", "Approved"); Money("المرفوض", "Rejected", "Rejected");
                Money("الخصم", "Deduction", "Deduction"); Words("السبب", "Reason", "Reason");
                break;
            default:
                Date("تاريخ الدفعة", "Payment date", "PaymentDate"); Code("رقم السند", "Receipt no.", "ReceiptNumber", 170);
                Words("شركة التأمين", "Insurance company", "CompanyName"); Code("المرجع", "Reference", "Reference", 160);
                Code("المطالبات المسددة", "Claims settled", "ClaimCount", 130); Money("المبلغ", "Amount", "Amount");
                break;
        }

        void Add(string ar, string en, string path, string style, DataGridLength width, string? format) =>
            ReportGrid.Columns.Add(new DataGridTextColumn
            {
                Header = UiText.T(ar, en), Width = width, MinWidth = width.IsStar ? 140 : 0,
                Binding = new Binding(path) { StringFormat = format }, ElementStyle = (Style)FindResource(style)
            });
        void Words(string ar, string en, string path) => Add(ar, en, path, "Doc.TextCell", new DataGridLength(1, DataGridLengthUnitType.Star), null);
        void Code(string ar, string en, string path, double width = 120, string? format = null) => Add(ar, en, path, "Doc.CodeCell", width, format);
        void Date(string ar, string en, string path) => Add(ar, en, path, "Doc.CodeCell", 105, "dd/MM/yyyy");
        void Money(string ar, string en, string path) => Add(ar, en, path, "Doc.NumberCell", 105, "N3");
    }

    private void Export_Click(object sender, RoutedEventArgs e) => AccountingReportExporter.Run(sender, BuildReport, this);

    private ReportData BuildReport()
    {
        var report = new ReportData { Title = InsuranceReportKeys.Title(_key), FileName = _key.Replace(".", string.Empty) }
            .AddInfo(UiText.T("شركة التأمين", "Insurance company"), CompanyFilter.Text);
        if (_key == InsuranceReportKeys.Aging)
            report.AddInfo(UiText.T("حتى تاريخ", "As of"), D(DateTime.Today));
        else
            report.AddInfo(UiText.T("الفترة", "Period"), $"{D(FromPicker.SelectedDate)} - {D(ToPicker.SelectedDate)}");
        return report.AddInfo(UiText.T("الإجماليات", "Totals"), SummaryText.Text)
            .AddSection(AccountingReportExporter.FromDataGrid(ReportGrid));
    }

    private static string Subtitle(string key) => key switch
    {
        InsuranceReportKeys.Sales => UiText.T("فواتير التأمين خلال الفترة موزعة بين المريض والشركة", "Insurance invoices of the period, split between patient and insurer"),
        InsuranceReportKeys.Companies => UiText.T("مطالبات الفترة لكل شركة: المعتمد والمرفوض والمدفوع والمتبقي حاليًا", "The period's claims per company: approved, rejected, paid and currently outstanding"),
        InsuranceReportKeys.Aging => UiText.T("المستحق على كل شركة اليوم حسب عمر المطالبة", "What each company owes today by claim age"),
        InsuranceReportKeys.Rejections => UiText.T("المطالبات اللي انرفض أو انخصم منها مبلغ، حسب تاريخ القرار", "Claims with a rejected or deducted amount, by decision date"),
        _ => UiText.T("الدفعات المسجلة على المطالبات خلال الفترة", "Payments recorded against claims over the period")
    };

    private static string Help(string key) => key switch
    {
        InsuranceReportKeys.Sales => UiText.T("كل فاتورة تأمين في الفترة، وكيف توزعت:\nالإجمالي قبل الخصم = الخصم التعاقدي + حصة المريض + حصة الشركة.\nالخصم التعاقدي: خصم الصيدلية للشركة.\nحصة المريض: ما دفعه عند البيع.\nحصة الشركة: ما طُلب من شركة التأمين.\nالمرتجع: قيمة ما رجع من الفاتورة لاحقًا. الحصص المعروضة هي وقت البيع قبل المرتجع.",
            "Every insurance invoice of the period and its split:\nGross = contractual discount + patient share + insurer share.\nContractual discount: what the pharmacy gives the insurer.\nPatient share: paid at the sale.\nInsurer share: claimed from the insurer.\nReturned: value returned later. The shares shown are as sold, before returns."),
        InsuranceReportKeys.Companies => UiText.T("وضع كل شركة عن مطالبات الفترة:\nالمقدم: ما طُلب منها.\nبانتظار القرار: لم ترد عليه بعد.\nالمعتمد والمرفوض والخصم: نتيجة قراراتها.\nالمدفوع والمتبقي: ما وصل منها وما زال عليها حتى الآن.\nنسبة الرفض % = (المرفوض + الخصم) ÷ مبالغ المطالبات التي صدر قرارها.\nمتوسط أيام القرار: كم يومًا تحتاج الشركة لترد.",
            "Each insurer on the claims of the period:\nSubmitted: what was claimed.\nUndecided: no answer yet.\nApproved, rejected, deduction: its decisions.\nPaid and outstanding: received and still owed as of now.\nRejection % = (rejected + deduction) / amount of the decided claims.\nAvg. decision days: how long it takes to answer."),
        InsuranceReportKeys.Aging => UiText.T("المستحق على كل شركة اليوم، موزعًا حسب عمر المطالبة من تاريخ إنشائها.\nكلما كان المبلغ في عمود أبعد فهو أقدم ويحتاج متابعة أسرع.\nأقدم مطالبة: عدد أيام أقدم مطالبة لم تُدفع بالكامل.\nالتقرير دائمًا حتى اليوم، لذلك لا توجد فترة.",
            "What each insurer owes today, split by claim age from its creation date.\nAmounts in later columns are older and need faster follow-up.\nOldest claim: days since the oldest claim not fully paid.\nAlways as of today, so there is no period."),
        InsuranceReportKeys.Rejections => UiText.T("المطالبات التي رفضتها الشركة أو أنقصت منها، حسب تاريخ القرار.\nالمرفوض: مبلغ لن تدفعه الشركة.\nالخصم: مبلغ أنقصته من المطالبة.\nالسبب: كما كُتب عند تسجيل القرار.\nراجع الأسباب المتكررة لتتجنبها في الفواتير القادمة.",
            "Claims the insurer refused or reduced, by decision date.\nRejected: what it will not pay.\nDeduction: what it took off the claim.\nReason: as written with the decision.\nLook for repeated reasons to avoid them on new invoices."),
        _ => UiText.T("الدفعات التي قبضتها من شركات التأمين في الفترة.\nالمطالبات المسددة: عدد المطالبات التي توزعت عليها الدفعة، من الأقدم للأحدث.\nتظهر هنا سندات (سند قبض تأمين) فقط. السند العادي لا يسدد المطالبات ولا يظهر.",
            "Payments received from insurers in the period.\nClaims settled: how many claims the payment covered, oldest first.\nOnly insurance receipt vouchers appear here. An ordinary receipt does not settle claims.")
    };

    private static string Summary(params (string Label, string Value)[] parts) => string.Join("   |   ", parts.Select(x => $"{x.Label}: {x.Value}"));
    private static string N(decimal value) => value.ToString("N3", CultureInfo.InvariantCulture);
    private static string D(DateTime? value) => value?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? string.Empty;
    private void ShowError(Exception ex) => MessageBox.Show(this,
        UiText.T("تعذر تحميل التقرير: ", "Failed to load the report: ") + ex.Message, UiText.T("خطأ", "Error"));

    private sealed record SalesRow(InsuranceSalesReportRow Row)
    {
        public string StatusLabel => Row.ClaimStatus is InsuranceClaimStatus status ? InsuranceClaimsWindow.StatusText(status) : "—";
    }
}
