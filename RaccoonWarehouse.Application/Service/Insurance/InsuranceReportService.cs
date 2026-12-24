using Microsoft.EntityFrameworkCore;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.Insurance;
using RaccoonWarehouse.Domain.Invoices;
using System.Text.Json;

namespace RaccoonWarehouse.Application.Service.Insurance;

public sealed record InsuranceSalesReportRow(DateTime Date, string InvoiceNumber, string CompanyName, string PatientName,
    string MemberNumber, decimal GrossAmount, decimal ContractualDiscount, decimal PatientAmount, decimal InsurerAmount,
    decimal ReturnedAmount, InsuranceClaimStatus? ClaimStatus);

public sealed record InsuranceCompanySummaryRow(string CompanyName, int ClaimCount, decimal Submitted, decimal Undecided,
    decimal Approved, decimal Rejected, decimal Deduction, decimal Paid, decimal Outstanding,
    decimal RejectionPercent, decimal? AverageDecisionDays);

public sealed record InsuranceAgingReportRow(string CompanyName, int ClaimCount, decimal Days0To30, decimal Days31To60,
    decimal Days61To90, decimal Days91To120, decimal Over120, decimal Total, int OldestDays);

public sealed record InsuranceRejectionReportRow(DateTime DecisionDate, string ClaimNumber, string InvoiceNumber, string CompanyName,
    string PatientName, decimal Submitted, decimal Approved, decimal Rejected, decimal Deduction, string Reason);

public sealed record InsurancePaymentReportRow(DateTime PaymentDate, string ReceiptNumber, string CompanyName, string Reference,
    int ClaimCount, decimal Amount);

/// <summary>Read-only insurance reports. Nothing here changes data.</summary>
public sealed class InsuranceReportService
{
    private readonly ApplicationDbContext _db;
    public InsuranceReportService(ApplicationDbContext db) => _db = db;

    /// <summary>Insurance invoices of the period, split between the patient and the insurer.</summary>
    public async Task<List<InsuranceSalesReportRow>> GetSalesAsync(int? companyId, DateTime from, DateTime to)
    {
        var (start, end) = Range(from, to);
        var coverages = _db.InsuranceInvoiceCoverages.AsNoTracking()
            .Where(x => x.CreatedDate >= start && x.CreatedDate < end && (companyId == null || x.InsuranceCompanyId == companyId));

        var rows = await (from coverage in coverages
                          join company in _db.InsuranceCompanies.AsNoTracking() on coverage.InsuranceCompanyId equals company.Id
                          join invoice in _db.Set<Invoice>().AsNoTracking() on coverage.InvoiceId equals invoice.Id
                          orderby coverage.CreatedDate descending
                          select new
                          {
                              coverage.Id, coverage.InvoiceId, coverage.CreatedDate, coverage.GrossAmount, coverage.DiscountAmount,
                              coverage.PatientAmount, coverage.InsurerAmount, coverage.SnapshotJson,
                              company.Name, invoice.InvoiceNumber
                          }).ToListAsync();

        // A return points to its sale by invoice number.
        var returns = (await (from coverage in coverages
                              join invoice in _db.Set<Invoice>().AsNoTracking() on coverage.InvoiceId equals invoice.Id
                              join back in _db.Set<Invoice>().AsNoTracking() on invoice.InvoiceNumber equals back.OriginalInvoiceId
                              where back.InvoiceType == InvoiceType.Return
                                  && back.Status != InvoiceStatus.Draft && back.Status != InvoiceStatus.OnHold
                                  && back.Status != InvoiceStatus.Cancelled
                              select new { InvoiceId = invoice.Id, back.TotalAmount }).ToListAsync())
            .GroupBy(x => x.InvoiceId).ToDictionary(x => x.Key, x => x.Sum(r => Math.Abs(r.TotalAmount)));

        var statuses = (await (from coverage in coverages
                               join claim in _db.InsuranceClaims.AsNoTracking() on coverage.Id equals claim.InsuranceInvoiceCoverageId
                               select new { coverage.Id, claim.Status }).ToListAsync())
            .GroupBy(x => x.Id).ToDictionary(x => x.Key, x => x.First().Status);

        return rows.Select(x =>
        {
            var snapshot = Snapshot(x.SnapshotJson);
            return new InsuranceSalesReportRow(x.CreatedDate, x.InvoiceNumber, x.Name, Text(snapshot?.CustomerName), Text(snapshot?.MemberNumber),
                x.GrossAmount, x.DiscountAmount, x.PatientAmount, x.InsurerAmount,
                returns.GetValueOrDefault(x.InvoiceId), statuses.TryGetValue(x.Id, out var status) ? status : null);
        }).ToList();
    }

    /// <summary>Claims created in the period, totalled per company with their current amounts.</summary>
    public async Task<List<InsuranceCompanySummaryRow>> GetCompanySummaryAsync(int? companyId, DateTime from, DateTime to)
    {
        var (start, end) = Range(from, to);
        var claims = await (from claim in _db.InsuranceClaims.AsNoTracking()
                            join company in _db.InsuranceCompanies.AsNoTracking() on claim.InsuranceCompanyId equals company.Id
                            where claim.CreatedDate >= start && claim.CreatedDate < end && claim.Status != InsuranceClaimStatus.Cancelled
                                && (companyId == null || claim.InsuranceCompanyId == companyId)
                            select new
                            {
                                company.Id, company.Name, claim.CreatedDate, claim.DecisionDate, claim.SubmittedAmount, claim.ApprovedAmount,
                                claim.RejectedAmount, claim.DeductionAmount, claim.PaidAmount, claim.OutstandingAmount
                            }).ToListAsync();

        return claims.GroupBy(x => new { x.Id, x.Name }).Select(group =>
        {
            var decided = group.Where(x => x.DecisionDate.HasValue).ToList();
            var decidedAmount = decided.Sum(x => x.SubmittedAmount);
            var refused = decided.Sum(x => x.RejectedAmount + x.DeductionAmount);
            return new InsuranceCompanySummaryRow(group.Key.Name, group.Count(), group.Sum(x => x.SubmittedAmount),
                group.Where(x => !x.DecisionDate.HasValue).Sum(x => x.SubmittedAmount),
                group.Sum(x => x.ApprovedAmount), group.Sum(x => x.RejectedAmount), group.Sum(x => x.DeductionAmount),
                group.Sum(x => x.PaidAmount), group.Sum(x => x.OutstandingAmount),
                decidedAmount == 0m ? 0m : Math.Round(refused / decidedAmount * 100m, 1),
                decided.Count == 0 ? null : Math.Round((decimal)decided.Average(x => (x.DecisionDate!.Value - x.CreatedDate).TotalDays), 1));
        }).OrderByDescending(x => x.Outstanding).ThenBy(x => x.CompanyName).ToList();
    }

    /// <summary>What each company owes today, split by claim age (same buckets as the settlements screen).</summary>
    public async Task<List<InsuranceAgingReportRow>> GetAgingAsync(int? companyId)
    {
        var now = DateTime.Now;
        var claims = await (from claim in _db.InsuranceClaims.AsNoTracking()
                            join company in _db.InsuranceCompanies.AsNoTracking() on claim.InsuranceCompanyId equals company.Id
                            where claim.OutstandingAmount > 0m && (companyId == null || claim.InsuranceCompanyId == companyId)
                            select new { company.Id, company.Name, claim.CreatedDate, claim.OutstandingAmount }).ToListAsync();

        return claims.GroupBy(x => new { x.Id, x.Name }).Select(group =>
        {
            decimal Between(double after, double upTo) => group
                .Where(x => (now - x.CreatedDate).TotalDays > after && (now - x.CreatedDate).TotalDays <= upTo)
                .Sum(x => x.OutstandingAmount);
            return new InsuranceAgingReportRow(group.Key.Name, group.Count(), Between(double.MinValue, 30), Between(30, 60),
                Between(60, 90), Between(90, 120), Between(120, double.MaxValue), group.Sum(x => x.OutstandingAmount),
                (int)Math.Max(0, group.Max(x => (now - x.CreatedDate).TotalDays)));
        }).OrderByDescending(x => x.Total).ToList();
    }

    /// <summary>Claims with a rejected or deducted amount, by decision date.</summary>
    public async Task<List<InsuranceRejectionReportRow>> GetRejectionsAsync(int? companyId, DateTime from, DateTime to)
    {
        var (start, end) = Range(from, to);
        var rows = await (from claim in _db.InsuranceClaims.AsNoTracking()
                          join company in _db.InsuranceCompanies.AsNoTracking() on claim.InsuranceCompanyId equals company.Id
                          join coverage in _db.InsuranceInvoiceCoverages.AsNoTracking() on claim.InsuranceInvoiceCoverageId equals coverage.Id
                          join invoice in _db.Set<Invoice>().AsNoTracking() on claim.InvoiceId equals invoice.Id
                          where claim.DecisionDate >= start && claim.DecisionDate < end
                              && (claim.RejectedAmount > 0m || claim.DeductionAmount > 0m)
                              && (companyId == null || claim.InsuranceCompanyId == companyId)
                          orderby claim.DecisionDate descending
                          select new
                          {
                              claim.DecisionDate, claim.ClaimNumber, invoice.InvoiceNumber, company.Name, coverage.SnapshotJson,
                              claim.SubmittedAmount, claim.ApprovedAmount, claim.RejectedAmount, claim.DeductionAmount, claim.RejectionReason
                          }).ToListAsync();

        return rows.Select(x => new InsuranceRejectionReportRow(x.DecisionDate!.Value, x.ClaimNumber, x.InvoiceNumber, x.Name,
            Text(Snapshot(x.SnapshotJson)?.CustomerName), x.SubmittedAmount, x.ApprovedAmount, x.RejectedAmount, x.DeductionAmount,
            Text(x.RejectionReason))).ToList();
    }

    /// <summary>Company payments that were recorded against claims.</summary>
    public async Task<List<InsurancePaymentReportRow>> GetPaymentsAsync(int? companyId, DateTime from, DateTime to)
    {
        var (start, end) = Range(from, to);
        var rows = await (from payment in _db.InsuranceClaimPayments.AsNoTracking()
                          join company in _db.InsuranceCompanies.AsNoTracking() on payment.InsuranceCompanyId equals company.Id
                          where payment.PaymentDate >= start && payment.PaymentDate < end
                              && (companyId == null || payment.InsuranceCompanyId == companyId)
                          orderby payment.PaymentDate descending
                          select new
                          {
                              payment.PaymentDate, payment.ReceiptNumber, company.Name, payment.ReferenceNumber, payment.Amount,
                              ClaimCount = _db.InsuranceClaimPaymentAllocations.Count(a => a.InsuranceClaimPaymentId == payment.Id)
                          }).ToListAsync();

        return rows.Select(x => new InsurancePaymentReportRow(x.PaymentDate, x.ReceiptNumber, x.Name, Text(x.ReferenceNumber),
            x.ClaimCount, x.Amount)).ToList();
    }

    private static (DateTime Start, DateTime End) Range(DateTime from, DateTime to) => (from.Date, to.Date.AddDays(1));

    private static string Text(string? value) => string.IsNullOrWhiteSpace(value) ? "—" : value.Trim();

    // Patient details are kept in the billing snapshot saved with the invoice.
    private static PosInsuranceBillingDto? Snapshot(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<PosInsuranceBillingDto>(json); }
        catch (JsonException) { return null; }
    }
}
