using Microsoft.EntityFrameworkCore;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.HR;

namespace RaccoonWarehouse.Application.Service.HR;

/// <summary>
/// Phase 4: leave day counting and yearly balances.
/// Days = working days only: public holidays and rest days are skipped.
/// Rest day = no roster shift on that weekday; an employee with no roster on that date uses HR.DefaultRestDays.
/// Each leave type can count holidays / rest days instead (CountHolidays / CountRestDays).
/// Balance of a year = entitlement (+21 after N years of service) + carry-over (capped per type) - approved - pending (pending only when HR.PendingReservesLeaveBalance is on).
/// </summary>
internal sealed class LeaveBalanceCalculator
{
    private readonly ApplicationDbContext _db;
    public LeaveBalanceCalculator(ApplicationDbContext db) => _db = db;

    /// <summary>Organization-wide leave rules from AppSettings (rest days without roster, pending reserves balance).</summary>
    public async Task<HrLeaveRules> GetRulesAsync(CancellationToken ct)
    {
        var keys = new[] { HrLeaveRules.DefaultRestDaysKey, HrLeaveRules.PendingReservesBalanceKey };
        var values = await _db.AppSettings.AsNoTracking()
            .Where(x => keys.Contains(x.Key))
            .ToDictionaryAsync(x => x.Key, x => x.Value, ct);
        return HrLeaveRules.Parse(
            values.TryGetValue(HrLeaveRules.DefaultRestDaysKey, out var rest) ? rest : null,
            values.TryGetValue(HrLeaveRules.PendingReservesBalanceKey, out var pending) ? pending : null);
    }

    /// <summary>Leave days in the range. The leave type decides whether holidays and rest days count.</summary>
    public async Task<int> CountWorkingDaysAsync(int employeeId, DateTime from, DateTime to, LeaveType type, CancellationToken ct)
    {
        var fromDate = from.Date;
        var toDate = to.Date;
        if (toDate < fromDate) return 0;
        var rules = await GetRulesAsync(ct);

        var holidays = await _db.PublicHolidays.AsNoTracking()
            .Where(h => h.IsActive && h.StartDate.Date <= toDate && h.EndDate.Date >= fromDate)
            .Select(h => new { Start = h.StartDate.Date, End = h.EndDate.Date })
            .ToListAsync(ct);
        var assignments = await _db.EmployeeShiftAssignments.AsNoTracking()
            .Where(a => a.EmployeeId == employeeId && a.IsActive && a.ShiftTemplate!.IsActive
                && a.StartDate.Date <= toDate && (a.EndDate == null || a.EndDate.Value.Date >= fromDate))
            .Select(a => new { a.DayOfWeek, Start = a.StartDate.Date, a.EndDate })
            .ToListAsync(ct);

        var count = 0;
        for (var day = fromDate; day <= toDate; day = day.AddDays(1))
        {
            var d = day;
            if (!type.CountHolidays && holidays.Any(h => h.Start <= d && h.End >= d)) continue;
            var covering = assignments.Where(a => a.Start <= d && (a.EndDate == null || a.EndDate.Value.Date >= d)).ToList();
            var works = type.CountRestDays
                || (covering.Count > 0
                    ? covering.Any(a => a.DayOfWeek == d.DayOfWeek)
                    : !rules.DefaultRestDays.Contains(d.DayOfWeek));
            if (works) count++;
        }
        return count;
    }

    /// <param name="excludeRequestId">The request being saved or decided: left out of used/pending.</param>
    public async Task<LeaveBalanceDto> GetBalanceAsync(int employeeId, LeaveType type, int year, int? excludeRequestId, CancellationToken ct)
    {
        var employee = await _db.Employees.AsNoTracking()
            .Where(e => e.Id == employeeId)
            .Select(e => new { e.EmploymentDate, e.ContractStartDate })
            .SingleAsync(ct);
        var serviceStart = (employee.EmploymentDate ?? employee.ContractStartDate).Date;
        var reservePending = (await GetRulesAsync(ct)).PendingReservesBalance;

        var requests = await _db.LeaveRequests.AsNoTracking()
            .Where(r => r.EmployeeId == employeeId && r.LeaveTypeId == type.Id
                && (r.Status == LeaveRequestStatus.Approved || r.Status == LeaveRequestStatus.Pending)
                && (excludeRequestId == null || r.Id != excludeRequestId))
            .Select(r => new { Year = r.StartDate.Year, r.Days, r.Status })
            .ToListAsync(ct);
        var rows = await _db.LeaveBalances.AsNoTracking()
            .Where(b => b.EmployeeId == employeeId && b.LeaveTypeId == type.Id)
            .Select(b => new { b.Year, b.EntitledDays, b.IsManualEntitlement })
            .ToListAsync(ct);

        decimal Used(int y) => requests.Where(r => r.Year == y && r.Status == LeaveRequestStatus.Approved).Sum(r => r.Days);
        decimal Pending(int y) => !reservePending ? 0m : requests.Where(r => r.Year == y && r.Status == LeaveRequestStatus.Pending).Sum(r => r.Days);
        decimal Entitled(int y)
        {
            var manual = rows.FirstOrDefault(r => r.Year == y && r.IsManualEntitlement);
            if (manual != null) return manual.EntitledDays;
            if (serviceStart.Year > y) return 0m;
            // Full years of service completed by 1 January of that year.
            var yearStart = new DateTime(y, 1, 1);
            var serviceYears = y - serviceStart.Year;
            if (serviceStart.AddYears(serviceYears) > yearStart) serviceYears--;
            return type.SeniorAfterYears > 0 && type.SeniorAnnualBalance > 0 && serviceYears >= type.SeniorAfterYears
                ? type.SeniorAnnualBalance
                : type.DefaultAnnualBalance;
        }

        // Carry-over starts from the first year the system has data for (no invented history before it).
        var dataYears = requests.Select(r => r.Year).Concat(rows.Select(r => r.Year)).ToList();
        var firstYear = Math.Max(serviceStart.Year, dataYears.Count > 0 ? dataYears.Min() : year);
        decimal carried = 0m;
        if (type.MaxCarryOverDays > 0)
        {
            for (var y = firstYear; y < year; y++)
            {
                var left = Entitled(y) + carried - Used(y) - Pending(y);
                carried = Math.Min(type.MaxCarryOverDays, Math.Max(0m, left));
            }
        }

        return new LeaveBalanceDto(employeeId, type.Id, type.Name, year, type.DeductsBalance,
            Entitled(year), carried, Used(year), Pending(year), rows.Any(r => r.Year == year && r.IsManualEntitlement));
    }

    /// <summary>Stores the year's figures in dbo.LeaveBalances (the record of what was deducted). Call after the request change is saved.</summary>
    public async Task SyncBalanceRowAsync(int employeeId, LeaveType type, int year, CancellationToken ct)
    {
        if (!type.DeductsBalance) return;
        var balance = await GetBalanceAsync(employeeId, type, year, null, ct);
        var row = await _db.LeaveBalances.SingleOrDefaultAsync(b => b.EmployeeId == employeeId && b.LeaveTypeId == type.Id && b.Year == year, ct);
        if (row == null)
        {
            row = new LeaveBalance { EmployeeId = employeeId, LeaveTypeId = type.Id, Year = year, CreatedDate = DateTime.Now };
            _db.LeaveBalances.Add(row);
        }
        if (!row.IsManualEntitlement) row.EntitledDays = balance.EntitledDays;
        row.CarriedOverDays = balance.CarriedOverDays;
        row.UsedDays = balance.UsedDays;
        row.UpdatedDate = DateTime.Now;
        await _db.SaveChangesAsync(ct);
    }
}
