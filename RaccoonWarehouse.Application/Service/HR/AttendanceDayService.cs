using Microsoft.EntityFrameworkCore;
using RaccoonWarehouse.Application.Service.Cashers;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Domain.Cashiers;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.HR;
using RaccoonWarehouse.Domain.Settings;
using System.Globalization;

namespace RaccoonWarehouse.Application.Service.HR;

/// <summary>Grace and overtime rules used when attendance is compared with the shift.</summary>
public sealed record HrAttendancePolicy(int LateGraceMinutes, int EarlyLeaveGraceMinutes, int OvertimeMinimumMinutes)
{
    public static HrAttendancePolicy Default { get; } = new(10, 10, 15);
}

public enum AttendanceDayStatus
{
    Present = 1,
    Late = 2,
    EarlyLeave = 3,
    LateAndEarly = 4,
    Absent = 5,
    OnLeave = 6,
    Unscheduled = 7,
    Open = 8,
    Upcoming = 9,
    Holiday = 10
}

/// <summary>One employee on one work day: the planned shift against what was recorded.</summary>
public sealed record AttendanceDayDto(
    int EmployeeId,
    string EmployeeName,
    DateTime Date,
    string? ShiftName,
    DateTime? ScheduledStart,
    DateTime? ScheduledEnd,
    DateTime? FirstIn,
    DateTime? LastOut,
    decimal ScheduledHours,
    decimal WorkedHours,
    int LateMinutes,
    int EarlyLeaveMinutes,
    int OvertimeMinutes,
    int RecordCount,
    AttendanceDayStatus Status,
    bool IsHoliday = false,
    string? HolidayName = null);

/// <summary>Official day off shown in the holidays calendar.</summary>
public sealed record PublicHolidayDto(int Id, string Name, DateTime StartDate, DateTime EndDate, string? Notes)
{
    public int Days => (EndDate.Date - StartDate.Date).Days + 1;
}

/// <summary>A cashier session that is still open; forgotten = open longer than the forgotten-session limit.</summary>
// NeedsLateCount = closed administratively and still waiting for its cash/visa count (ClosedAt is set).
public sealed record OpenSessionDto(int Id, string EmployeeName, DateTime OpenedAt, bool IsForgotten, bool NeedsLateCount = false, DateTime? ClosedAt = null);

/// <summary>A leave request waiting for a decision.</summary>
public sealed record PendingLeaveDto(int Id, string EmployeeName, string LeaveTypeName, DateTime StartDate, DateTime EndDate, decimal Days);

/// <summary>Everything the HR "today" board shows, read in one call.</summary>
public sealed record HrTodayBoardDto(
    IReadOnlyList<AttendanceDayDto> Days,
    IReadOnlyList<OpenSessionDto> OpenSessions,
    IReadOnlyList<PendingLeaveDto> PendingLeaves,
    int ActiveEmployees);

public interface IAttendanceDayService
{
    Task<HrAttendancePolicy> GetPolicyAsync(CancellationToken cancellationToken = default);
    Task SavePolicyAsync(HrAttendancePolicy policy, CancellationToken cancellationToken = default);
    Task<HrLeaveRules> GetLeaveRulesAsync(CancellationToken cancellationToken = default);
    Task SaveLeaveRulesAsync(HrLeaveRules rules, CancellationToken cancellationToken = default);
    Task<HrPayrollRules> GetPayrollRulesAsync(CancellationToken cancellationToken = default);
    Task SavePayrollRulesAsync(HrPayrollRules rules, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AttendanceDayDto>> GetDaysAsync(DateTime from, DateTime to, int? employeeId = null, CancellationToken cancellationToken = default);
    Task<List<EmployeeOption>> GetEmployeesAsync(CancellationToken cancellationToken = default);
    Task<List<PublicHolidayDto>> GetHolidaysAsync(int year, CancellationToken cancellationToken = default);
    Task SaveHolidayAsync(PublicHolidayDto holiday, CancellationToken cancellationToken = default);
    Task DeleteHolidayAsync(int id, CancellationToken cancellationToken = default);
    Task<HrTodayBoardDto> GetTodayBoardAsync(CancellationToken cancellationToken = default);
}

// Computed on read (nothing is stored), so manual attendance edits show up at once.
public sealed class AttendanceDayService : IAttendanceDayService
{
    public const string LateGraceKey = "HR.LateGraceMinutes";
    public const string EarlyLeaveGraceKey = "HR.EarlyLeaveGraceMinutes";
    public const string OvertimeMinimumKey = "HR.OvertimeMinimumMinutes";

    /// <summary>A check-in this long before the shift start still belongs to that shift.</summary>
    private static readonly TimeSpan EarlyCheckInWindow = TimeSpan.FromHours(4);

    private readonly ApplicationDbContext _db;

    public AttendanceDayService(ApplicationDbContext db)
    {
        _db = db;
    }

    public async Task<HrAttendancePolicy> GetPolicyAsync(CancellationToken cancellationToken = default)
    {
        var keys = new[] { LateGraceKey, EarlyLeaveGraceKey, OvertimeMinimumKey };
        var values = await _db.AppSettings.AsNoTracking()
            .Where(x => keys.Contains(x.Key))
            .ToDictionaryAsync(x => x.Key, x => x.Value, cancellationToken);

        int Read(string key, int fallback)
            => values.TryGetValue(key, out var text)
                && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
                && value >= 0
                    ? value
                    : fallback;

        var defaults = HrAttendancePolicy.Default;
        return new HrAttendancePolicy(
            Read(LateGraceKey, defaults.LateGraceMinutes),
            Read(EarlyLeaveGraceKey, defaults.EarlyLeaveGraceMinutes),
            Read(OvertimeMinimumKey, defaults.OvertimeMinimumMinutes));
    }

    public async Task SavePolicyAsync(HrAttendancePolicy policy, CancellationToken cancellationToken = default)
    {
        await UpsertAsync(LateGraceKey, policy.LateGraceMinutes, "Late check-in allowed before it counts as late (minutes).", cancellationToken);
        await UpsertAsync(EarlyLeaveGraceKey, policy.EarlyLeaveGraceMinutes, "Early check-out allowed before it counts as early leave (minutes).", cancellationToken);
        await UpsertAsync(OvertimeMinimumKey, policy.OvertimeMinimumMinutes, "Extra work below this is not counted as overtime (minutes).", cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task<HrLeaveRules> GetLeaveRulesAsync(CancellationToken cancellationToken = default)
    {
        var keys = new[] { HrLeaveRules.DefaultRestDaysKey, HrLeaveRules.PendingReservesBalanceKey };
        var values = await _db.AppSettings.AsNoTracking()
            .Where(x => keys.Contains(x.Key))
            .ToDictionaryAsync(x => x.Key, x => x.Value, cancellationToken);
        return HrLeaveRules.Parse(
            values.TryGetValue(HrLeaveRules.DefaultRestDaysKey, out var rest) ? rest : null,
            values.TryGetValue(HrLeaveRules.PendingReservesBalanceKey, out var pending) ? pending : null);
    }

    public async Task SaveLeaveRulesAsync(HrLeaveRules rules, CancellationToken cancellationToken = default)
    {
        await UpsertTextAsync(HrLeaveRules.DefaultRestDaysKey, rules.RestDaysText, "Rest days for employees with no roster (DayOfWeek numbers, 0 = Sunday, comma separated).", cancellationToken);
        await UpsertTextAsync(HrLeaveRules.PendingReservesBalanceKey, rules.PendingReservesBalance ? "1" : "0", "1 = pending leave requests reserve the leave balance.", cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task<HrPayrollRules> GetPayrollRulesAsync(CancellationToken cancellationToken = default)
    {
        var keys = HrPayrollRules.Keys;
        var values = await _db.AppSettings.AsNoTracking()
            .Where(x => keys.Contains(x.Key))
            .ToDictionaryAsync(x => x.Key, x => x.Value ?? string.Empty, cancellationToken);
        return HrPayrollRules.Parse(values);
    }

    public async Task SavePayrollRulesAsync(HrPayrollRules rules, CancellationToken cancellationToken = default)
    {
        static string Number(decimal value) => value.ToString("0.####", CultureInfo.InvariantCulture);
        await UpsertTextAsync(HrPayrollRules.MonthDivisorDaysKey, rules.MonthDivisorDays.ToString(CultureInfo.InvariantCulture), "Payroll: days the monthly salary is divided by to get the daily rate.", cancellationToken);
        await UpsertTextAsync(HrPayrollRules.FallbackDailyHoursKey, Number(rules.FallbackDailyHours), "Payroll: hours per day used for the hourly rate when the day has no shift.", cancellationToken);
        await UpsertTextAsync(HrPayrollRules.OvertimeRateKey, Number(rules.OvertimeRate), "Payroll: overtime multiplier on a normal working day.", cancellationToken);
        await UpsertTextAsync(HrPayrollRules.HolidayOvertimeRateKey, Number(rules.HolidayOvertimeRate), "Payroll: overtime multiplier on a public holiday or rest day.", cancellationToken);
        await UpsertTextAsync(HrPayrollRules.LateDeductionEnabledKey, rules.LateDeductionEnabled ? "1" : "0", "Payroll: 1 = late/early-leave minutes are proposed as a deduction for the manager to confirm.", cancellationToken);
        await UpsertTextAsync(HrPayrollRules.AutoAbsenceDeductionKey, rules.AutoAbsenceDeduction ? "1" : "0", "Payroll: 1 = absent days are deducted automatically.", cancellationToken);
        await UpsertTextAsync(HrPayrollRules.ProrateEnabledKey, rules.ProrateEnabled ? "1" : "0", "Payroll: 1 = salary is prorated for employees who join or leave during the month.", cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);
    }

    private async Task UpsertTextAsync(string key, string value, string description, CancellationToken cancellationToken)
    {
        var now = DateTime.Now;
        var setting = await _db.AppSettings.FirstOrDefaultAsync(x => x.Key == key, cancellationToken);
        if (setting == null)
        {
            setting = new AppSetting { Key = key, Description = description, CreatedDate = now };
            _db.AppSettings.Add(setting);
        }

        setting.Value = value;
        setting.UpdatedDate = now;
    }

    private async Task UpsertAsync(string key, int value, string description, CancellationToken cancellationToken)
    {
        var now = DateTime.Now;
        var setting = await _db.AppSettings.FirstOrDefaultAsync(x => x.Key == key, cancellationToken);
        if (setting == null)
        {
            setting = new AppSetting { Key = key, Description = description, CreatedDate = now };
            _db.AppSettings.Add(setting);
        }

        setting.Value = value.ToString(CultureInfo.InvariantCulture);
        setting.UpdatedDate = now;
    }

    // All employees for the report filter: active first, then by name.
    public async Task<List<EmployeeOption>> GetEmployeesAsync(CancellationToken cancellationToken = default)
    {
        return await _db.Employees.AsNoTracking()
            .OrderBy(e => e.Status == EmployeeStatus.Active ? 0 : 1)
            .ThenBy(e => e.FullName)
            .Select(e => new EmployeeOption(e.Id, e.FullName))
            .ToListAsync(cancellationToken);
    }

    // Read-only snapshot for the HR today board.
    public async Task<HrTodayBoardDto> GetTodayBoardAsync(CancellationToken cancellationToken = default)
    {
        var today = DateTime.Today;
        var days = await GetDaysAsync(today, today, null, cancellationToken);

        var forgottenLimit = DateTime.Now.AddHours(-CashierSessionService.ForgottenAfterHours);
        var sessions = await (
            from s in _db.Set<CashierSession>().AsNoTracking()
            where s.Status == SessionStatus.Open || s.Status == SessionStatus.Closing || s.Status == SessionStatus.Forgotten
                // Closed administratively and not counted yet: still needs follow-up.
                || (s.Status == SessionStatus.Closed && !s.SettlementLocked
                    && s.ClosingNotes != null && s.ClosingNotes.Contains(CashierSessionService.AdminCloseNotePrefix))
            join e in _db.Employees.AsNoTracking() on s.EmployeeId equals (int?)e.Id into employeeJoin
            from e in employeeJoin.DefaultIfEmpty()
            orderby s.OpenedAt
            select new { s.Id, Name = e != null ? e.FullName : s.Cashier.Name, s.OpenedAt, s.Status, s.ClosedAt })
            .ToListAsync(cancellationToken);
        var openSessions = sessions
            .Select(s => s.Status == SessionStatus.Closed
                ? new OpenSessionDto(s.Id, s.Name ?? string.Empty, s.OpenedAt, false, true, s.ClosedAt)
                : new OpenSessionDto(s.Id, s.Name ?? string.Empty, s.OpenedAt,
                    s.Status == SessionStatus.Forgotten || s.OpenedAt < forgottenLimit))
            .ToList();

        var pendingLeaves = await _db.LeaveRequests.AsNoTracking()
            .Where(l => l.Status == LeaveRequestStatus.Pending)
            .OrderBy(l => l.StartDate)
            .Select(l => new PendingLeaveDto(l.Id, l.Employee!.FullName, l.LeaveType!.Name, l.StartDate, l.EndDate, l.Days))
            .ToListAsync(cancellationToken);

        var activeEmployees = await _db.Employees.AsNoTracking()
            .CountAsync(e => e.Status == EmployeeStatus.Active, cancellationToken);

        return new HrTodayBoardDto(days, openSessions, pendingLeaves, activeEmployees);
    }

    // Holidays that touch the year (an Eid range can cross New Year).
    public async Task<List<PublicHolidayDto>> GetHolidaysAsync(int year, CancellationToken cancellationToken = default)
    {
        var yearStart = new DateTime(year, 1, 1);
        var yearEnd = new DateTime(year, 12, 31);
        return await _db.PublicHolidays.AsNoTracking()
            .Where(h => h.IsActive && h.StartDate.Date <= yearEnd && h.EndDate.Date >= yearStart)
            .OrderBy(h => h.StartDate)
            .Select(h => new PublicHolidayDto(h.Id, h.Name, h.StartDate, h.EndDate, h.Notes))
            .ToListAsync(cancellationToken);
    }

    // Id 0 adds a new holiday; otherwise the existing one is updated.
    public async Task SaveHolidayAsync(PublicHolidayDto holiday, CancellationToken cancellationToken = default)
    {
        var name = (holiday.Name ?? string.Empty).Trim();
        if (name.Length == 0)
            throw new InvalidOperationException("اسم العطلة مطلوب. / Holiday name is required.");
        if (holiday.EndDate.Date < holiday.StartDate.Date)
            throw new InvalidOperationException("تاريخ النهاية قبل تاريخ البداية. / End date is before start date.");

        var now = DateTime.Now;
        PublicHoliday? entity;
        if (holiday.Id == 0)
        {
            entity = new PublicHoliday { CreatedDate = now };
            _db.PublicHolidays.Add(entity);
        }
        else
        {
            entity = await _db.PublicHolidays.FirstOrDefaultAsync(h => h.Id == holiday.Id, cancellationToken)
                ?? throw new InvalidOperationException("العطلة غير موجودة. / Holiday not found.");
        }

        entity.Name = name;
        entity.StartDate = holiday.StartDate.Date;
        entity.EndDate = holiday.EndDate.Date;
        entity.Notes = string.IsNullOrWhiteSpace(holiday.Notes) ? null : holiday.Notes.Trim();
        entity.IsActive = true;
        entity.UpdatedDate = now;
        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteHolidayAsync(int id, CancellationToken cancellationToken = default)
    {
        var entity = await _db.PublicHolidays.FirstOrDefaultAsync(h => h.Id == id, cancellationToken);
        if (entity == null)
            return;
        _db.PublicHolidays.Remove(entity);
        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<AttendanceDayDto>> GetDaysAsync(DateTime from, DateTime to, int? employeeId = null, CancellationToken cancellationToken = default)
    {
        var fromDate = from.Date;
        var toDate = to.Date;
        var now = DateTime.Now;
        var policy = await GetPolicyAsync(cancellationToken);

        var employees = await _db.Employees.AsNoTracking()
            .Where(e => employeeId == null || e.Id == employeeId)
            .Select(e => new { e.Id, e.FullName, e.Status })
            .ToListAsync(cancellationToken);

        var assignments = await _db.EmployeeShiftAssignments.AsNoTracking()
            .Where(a => a.IsActive
                && a.ShiftTemplate!.IsActive
                && (employeeId == null || a.EmployeeId == employeeId)
                && a.StartDate.Date <= toDate
                && (a.EndDate == null || a.EndDate.Value.Date >= fromDate))
            .Select(a => new
            {
                a.EmployeeId,
                a.DayOfWeek,
                StartDate = a.StartDate.Date,
                EndDate = a.EndDate,
                a.ShiftTemplate!.Name,
                a.ShiftTemplate.StartTime,
                a.ShiftTemplate.EndTime,
                a.ShiftTemplate.IsOvernight
            })
            .ToListAsync(cancellationToken);

        // Wider than the range: an overnight shift or an early check-in crosses midnight.
        var recordsFrom = fromDate.AddDays(-1);
        var recordsTo = toDate.AddDays(2);
        var records = await _db.AttendanceRecords.AsNoTracking()
            .Where(r => r.CheckIn != null
                && r.CheckIn >= recordsFrom && r.CheckIn < recordsTo
                && (employeeId == null || r.EmployeeId == employeeId))
            .Select(r => new { r.Id, r.EmployeeId, r.WorkDate, CheckIn = r.CheckIn!.Value, r.CheckOut })
            .ToListAsync(cancellationToken);

        var leaves = await _db.LeaveRequests.AsNoTracking()
            .Where(l => l.Status == LeaveRequestStatus.Approved
                && l.StartDate.Date <= toDate && l.EndDate.Date >= fromDate
                && (employeeId == null || l.EmployeeId == employeeId))
            .Select(l => new { l.EmployeeId, Start = l.StartDate.Date, End = l.EndDate.Date })
            .ToListAsync(cancellationToken);

        var holidays = await _db.PublicHolidays.AsNoTracking()
            .Where(h => h.IsActive && h.StartDate.Date <= toDate && h.EndDate.Date >= fromDate)
            .Select(h => new { h.Name, Start = h.StartDate.Date, End = h.EndDate.Date })
            .ToListAsync(cancellationToken);

        static decimal Hours(DateTime start, DateTime end) => end > start ? (decimal)(end - start).TotalHours : 0m;
        static int Minutes(TimeSpan span) => span > TimeSpan.Zero ? (int)Math.Floor(span.TotalMinutes) : 0;

        var result = new List<AttendanceDayDto>();
        foreach (var employee in employees)
        {
            var pool = records.Where(r => r.EmployeeId == employee.Id).OrderBy(r => r.CheckIn).ToList();
            var claimed = new HashSet<int>();

            for (var date = fromDate; date <= toDate; date = date.AddDays(1))
            {
                var day = date;
                var holidayName = holidays.FirstOrDefault(h => h.Start <= day && h.End >= day)?.Name;
                var isHoliday = holidayName != null;
                var shifts = assignments
                    .Where(a => a.EmployeeId == employee.Id
                        && a.DayOfWeek == day.DayOfWeek
                        && a.StartDate <= day
                        && (a.EndDate == null || a.EndDate.Value.Date >= day))
                    .OrderBy(a => a.StartTime)
                    .ToList();

                foreach (var shift in shifts)
                {
                    var start = day + shift.StartTime;
                    var end = day + shift.EndTime;
                    if (shift.IsOvernight || shift.EndTime <= shift.StartTime)
                        end = end.AddDays(1);

                    var mine = pool
                        .Where(r => !claimed.Contains(r.Id) && r.CheckIn >= start - EarlyCheckInWindow && r.CheckIn < end)
                        .ToList();
                    foreach (var r in mine)
                        claimed.Add(r.Id);

                    var scheduledHours = Hours(start, end);

                    if (mine.Count == 0)
                    {
                        var onLeave = leaves.Any(l => l.EmployeeId == employee.Id && l.Start <= day && l.End >= day);
                        // A public holiday is never an absence.
                        var status = isHoliday
                            ? AttendanceDayStatus.Holiday
                            : onLeave
                                ? AttendanceDayStatus.OnLeave
                                : start > now ? AttendanceDayStatus.Upcoming : AttendanceDayStatus.Absent;
                        // An absence is only counted once the shift has started and the employee is active.
                        if (status == AttendanceDayStatus.Absent && employee.Status != EmployeeStatus.Active)
                            continue;
                        result.Add(new AttendanceDayDto(employee.Id, employee.FullName, day, shift.Name, start, end,
                            null, null, scheduledHours, 0m, 0, 0, 0, 0, status, isHoliday, holidayName));
                        continue;
                    }

                    var firstIn = mine.Min(r => r.CheckIn);
                    var isOpen = mine.Any(r => r.CheckOut == null);
                    DateTime? lastOut = isOpen ? null : mine.Max(r => r.CheckOut!.Value);
                    var worked = mine.Sum(r => Hours(r.CheckIn, r.CheckOut ?? now));

                    var late = Minutes(firstIn - start);
                    if (late <= policy.LateGraceMinutes) late = 0;
                    var early = lastOut.HasValue ? Minutes(end - lastOut.Value) : 0;
                    if (early <= policy.EarlyLeaveGraceMinutes) early = 0;
                    var overtime = isOpen ? 0 : Minutes(TimeSpan.FromHours((double)(worked - scheduledHours)));
                    if (overtime < policy.OvertimeMinimumMinutes) overtime = 0;

                    var dayStatus = isOpen
                        ? AttendanceDayStatus.Open
                        : late > 0 && early > 0 ? AttendanceDayStatus.LateAndEarly
                        : late > 0 ? AttendanceDayStatus.Late
                        : early > 0 ? AttendanceDayStatus.EarlyLeave
                        : AttendanceDayStatus.Present;

                    result.Add(new AttendanceDayDto(employee.Id, employee.FullName, day, shift.Name, start, end,
                        firstIn, lastOut, scheduledHours, worked, late, early, overtime, mine.Count, dayStatus, isHoliday, holidayName));
                }
            }

            // Work outside the roster: every worked minute is overtime.
            var extra = pool
                .Where(r => !claimed.Contains(r.Id) && r.WorkDate.Date >= fromDate && r.WorkDate.Date <= toDate)
                .GroupBy(r => r.WorkDate.Date);
            foreach (var group in extra)
            {
                var isOpen = group.Any(r => r.CheckOut == null);
                var worked = group.Sum(r => Hours(r.CheckIn, r.CheckOut ?? now));
                var overtime = isOpen ? 0 : Minutes(TimeSpan.FromHours((double)worked));
                if (overtime < policy.OvertimeMinimumMinutes) overtime = 0;
                var extraHoliday = holidays.FirstOrDefault(h => h.Start <= group.Key && h.End >= group.Key)?.Name;
                result.Add(new AttendanceDayDto(employee.Id, employee.FullName, group.Key, null, null, null,
                    group.Min(r => r.CheckIn),
                    isOpen ? null : group.Max(r => r.CheckOut!.Value),
                    0m, worked, 0, 0, overtime, group.Count(),
                    isOpen ? AttendanceDayStatus.Open : AttendanceDayStatus.Unscheduled,
                    extraHoliday != null, extraHoliday));
            }
        }

        return result
            .OrderByDescending(d => d.Date)
            .ThenBy(d => d.EmployeeName)
            .ThenBy(d => d.ScheduledStart)
            .ToList();
    }
}
