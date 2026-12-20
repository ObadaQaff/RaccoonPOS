using RaccoonWarehouse.Application.Service.Insurance;
using RaccoonWarehouse.Common.Loading;
using RaccoonWarehouse.Domain.Insurance;
using RaccoonWarehouse.Helpers.Localization;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;

namespace RaccoonWarehouse.Insurance;

public partial class InsuranceSettlementWindow : Window
{
    private readonly IInsuranceManagementService _service;
    private readonly ILoadingService _loading;
    private readonly ObservableCollection<InsuranceClaimSummaryDto> _claims = new();
    private readonly RaccoonWarehouse.Core.Permissions.IPermissionService _permissions;
    private bool _canPay;
    private bool _canBatch;

    public InsuranceSettlementWindow(IInsuranceManagementService service, ILoadingService loading, RaccoonWarehouse.Core.Permissions.IPermissionService permissions)
    {
        _permissions = permissions;
        _service = service;
        _loading = loading;

        InitializeComponent();
        ClaimsGrid.ItemsSource = _claims;
        BatchFromDatePicker.SelectedDate = DateTime.Today.AddMonths(-1);
        BatchToDatePicker.SelectedDate = DateTime.Today;
        UiText.ApplyWindow(this);
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        var canPay = _canPay = _permissions.Can("Insurance.Management", RaccoonWarehouse.Domain.Enums.PermissionOperation.Post);
        var canBatch = _canBatch = _permissions.Can("Insurance.Management", RaccoonWarehouse.Domain.Enums.PermissionOperation.Create);
        PaymentClaimIdTextBox.IsEnabled = canPay;
        ReceiptNumberTextBox.IsEnabled = canPay;
        PaymentAmountTextBox.IsEnabled = canPay;
        PaymentCompanyIdTextBox.IsEnabled = canPay;
        PaymentReferenceTextBox.IsEnabled = canPay;
        await LoadAsync();
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadAsync();

    private async Task LoadAsync()
    {
        _loading.Show();
        try
        {
            var result = await _service.GetClaimsAsync();
            if (!result.Success)
            {
                MessageBox.Show(result.Message, UiText.T("خطأ", "Error"));
                return;
            }
            _claims.Clear();
            foreach (var claim in result.Data ?? new List<InsuranceClaimSummaryDto>())
                if (claim.OutstandingAmount > 0)
                    _claims.Add(claim);
        }
        finally
        {
            _loading.Hide();
        }
    }

    private static void ShowDenied() => MessageBox.Show(
        UiText.T("ليس لديك صلاحية لتنفيذ هذه العملية.", "You do not have permission to perform this operation."),
        UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);

    private async void RecordPayment_Click(object sender, RoutedEventArgs e)
    {
        if (!_canPay) { ShowDenied(); return; }
        RaccoonWarehouse.Navigation.WindowManager.ShowDialog<RaccoonWarehouse.Vouchers.CreateVoucher>(
            RaccoonWarehouse.Navigation.WindowSizeType.LargeRectangle,
            window => window.InitializeInsuranceReceipt());
        await LoadAsync();
        return;

        if (!int.TryParse(PaymentClaimIdTextBox.Text, out var claimId)
            || !int.TryParse(PaymentCompanyIdTextBox.Text, out var companyId)
            || !decimal.TryParse(PaymentAmountTextBox.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out var amount)
            || amount <= 0
            || string.IsNullOrWhiteSpace(ReceiptNumberTextBox.Text))
        {
            MessageBox.Show(UiText.T("أدخل رقم المطالبة والشركة والمبلغ ورقم الإيصال بشكل صحيح.", "Enter valid claim, company, amount, and receipt values."));
            return;
        }

        var result = await _service.RecordPaymentAsync(new InsuranceClaimPaymentWriteDto
        {
            InsuranceCompanyId = companyId,
            ReceiptNumber = ReceiptNumberTextBox.Text.Trim(),
            PaymentDate = DateTime.Today,
            Amount = amount,
            ReferenceNumber = PaymentReferenceTextBox.Text.Trim(),
            Allocations = new List<InsuranceClaimPaymentAllocationDto>
            {
                new() { InsuranceClaimId = claimId, Amount = amount }
            }
        });
        MessageBox.Show(result.Message, result.Success ? UiText.T("تم", "Success") : UiText.T("خطأ", "Error"));
        if (result.Success)
            await LoadAsync();
#pragma warning restore CS0162
    }

    private async void CreateBatch_Click(object sender, RoutedEventArgs e)
    {if (!_canBatch) { ShowDenied(); return; }
        if (!int.TryParse(BatchCompanyIdTextBox.Text, out var companyId)
            || BatchFromDatePicker.SelectedDate is not DateTime from
            || BatchToDatePicker.SelectedDate is not DateTime to)
        {
            MessageBox.Show(UiText.T("أدخل الشركة والفترة بشكل صحيح.", "Enter a valid company and date range."));
            return;
        }

        var result = await _service.CreateClaimBatchAsync(companyId, from.Date, to.Date.AddDays(1).AddTicks(-1));
        MessageBox.Show(result.Message, result.Success ? UiText.T("تم", "Success") : UiText.T("خطأ", "Error"));
        if (result.Success)
            await LoadAsync();
    }

    // Receivable aging + outstanding claims in the shared preview (print / PDF / Excel).
    private async void Aging_Click(object sender, RoutedEventArgs e)
    {
        var result = await _service.GetReceivableAgingAsync();
        if (!result.Success)
        {
            MessageBox.Show(result.Message, UiText.T("خطأ", "Error"));
            return;
        }
        var companies = await _service.GetCompaniesAsync();
        var names = (companies.Success ? companies.Data : null)?.GroupBy(x => x.Id).ToDictionary(x => x.Key, x => x.First().Name) ?? new Dictionary<int, string>();
        var aging = result.Data ?? new List<InsuranceReceivableAgingDto>();
        var claims = _claims.ToList();
        string Company(int id) => names.TryGetValue(id, out var name) ? name : id.ToString(CultureInfo.InvariantCulture);

        RaccoonWarehouse.Helpers.Reports.AccountingReportExporter.Show(RaccoonWarehouse.Helpers.Printing.PreviewAction.Print, () =>
        {
            var report = new RaccoonWarehouse.Helpers.Reports.ReportData { Title = UiText.T("أعمار ذمم التأمين", "Insurance receivable aging"), FileName = "InsuranceAging" }
                .AddInfo(UiText.T("إجمالي الذمم", "Total receivable"), aging.Sum(x => x.Amount).ToString("N3", CultureInfo.InvariantCulture))
                .AddInfo(UiText.T("المطالبات غير المسددة", "Outstanding claims"), claims.Count.ToString(CultureInfo.InvariantCulture));
            if (aging.Count > 0)
                report.AddSection(RaccoonWarehouse.Helpers.Reports.ReportSection.Create(
                    new[] { UiText.T("شركة التأمين", "Insurance company"), UiText.T("الفترة", "Bucket"), UiText.T("المبلغ", "Amount"), UiText.T("عدد المطالبات", "Claims") },
                    aging, x => new object?[] { Company(x.InsuranceCompanyId), x.Bucket, x.Amount, x.ClaimCount }, UiText.T("أعمار الذمم", "Aging")));
            if (claims.Count > 0)
                report.AddSection(RaccoonWarehouse.Helpers.Reports.ReportSection.Create(
                    new[] { UiText.T("المطالبة", "Claim"), UiText.T("شركة التأمين", "Insurance company"), UiText.T("المقدم", "Submitted"), UiText.T("المعتمد", "Approved"), UiText.T("المدفوع", "Paid"), UiText.T("المتبقي", "Outstanding") },
                    claims, x => new object?[] { x.ClaimNumber, Company(x.InsuranceCompanyId), x.SubmittedAmount, x.ApprovedAmount, x.PaidAmount, x.OutstandingAmount },
                    UiText.T("المطالبات غير المسددة", "Outstanding claims")));
            return report;
        }, this);
    }
}
