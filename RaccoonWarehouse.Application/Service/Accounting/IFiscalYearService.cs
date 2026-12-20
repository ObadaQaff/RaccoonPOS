using Microsoft.EntityFrameworkCore;
using RaccoonWarehouse.Core.Common;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Domain.Accounting.Enums;
using RaccoonWarehouse.Domain.Accounting.Periods;
namespace RaccoonWarehouse.Application.Service.Accounting;
public interface IFiscalYearService
{
    Task<FiscalYear> CreateFiscalYear(string name, DateTime startDate, DateTime endDate);
    Task<List<AccountingPeriod>> GenerateMonthlyPeriods(int fiscalYearId);
    Task ClosePeriod(int periodId);
    Task<AccountingPeriod?> GetCurrentOpenPeriod();

    Task<List<FiscalYearRow>> GetYearsAsync();
    Task<List<AccountingPeriodRow>> GetPeriodsAsync(int fiscalYearId);
    Task<int> GetSuggestedNextCalendarYearAsync();
    Task<Result<FiscalYear>> CreateCalendarYearAsync(int calendarYear);
    Task<Result> ClosePeriodAsync(int periodId);
    Task<Result> ReopenPeriodAsync(int periodId);
    Task<Result<YearClosePreview>> PreviewCloseYearAsync(int fiscalYearId);
    Task<Result> CloseYearAsync(int fiscalYearId);
    Task<Result> ReopenYearAsync(int fiscalYearId);
}

public sealed record FiscalYearRow(
    int Id,
    string Code,
    string Name,
    DateTime StartDate,
    DateTime EndDate,
    FiscalYearStatus Status,
    bool IsClosed,
    bool IsLegacy,
    int PeriodCount,
    int ClosedPeriodCount);

public sealed record AccountingPeriodRow(
    int Id,
    int FiscalYearId,
    int PeriodNumber,
    string Name,
    DateTime StartDate,
    DateTime EndDate,
    AccountingPeriodStatus Status,
    bool IsClosed);

public sealed record YearClosePreview(
    int FiscalYearId,
    string FiscalYearName,
    string NextYearName,
    bool NextYearWillBeCreated,
    decimal NetProfit,
    int OpeningRowCount,
    decimal TotalDebit,
    decimal TotalCredit);
