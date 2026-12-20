using Microsoft.EntityFrameworkCore;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.HR;

namespace RaccoonWarehouse.Application.Service.HR;

/// <summary>
/// Turns one month of attendance into money per employee, using the organization's payroll rules:
/// daily rate = salary / month divisor; hourly rate = daily rate / that day's shift hours.
/// Computed on read; the manager's decisions are stored separately (PayrollAttendanceReview).
/// </summary>
internal sealed class PayrollAttendanceCalculator
{
    private readonly ApplicationDbContext _db;
    private readonly IAttendanceDayService _days;

    public PayrollAttendanceCalculator(ApplicationDbContext db, IAttendanceDayService days)
    {
        _db = db;
        _days = days;
    }

    public async Task<IReadOnlyList<PayrollAttendanceSummaryDto>> ComputeAsync(DateTime periodMonth, CancellationToken cancellationToken = default)
    {
        var rules = await _days.GetPayrollRulesAsync(cancellationToken);
        var monthStart = new DateTime(periodMonth.Year, periodMonth.Month, 1);
        var monthEnd = monthStart.AddMonths(1).AddDays(-1);
        // Days that have not come yet are never counted.
        var to = monthEnd < DateTime.Today ? monthEnd : DateTime.Today;

        var employees = await _db.Employees.AsNoTracking()
            // Active employees, plus those whose contract ended during this month (their last, prorated salary).
            .Where(e => e.Status == EmployeeStatus.Active
                || (e.ContractEndDate != null && e.ContractEndDate >= monthStart && e.ContractEndDate < monthStart.AddMonths(1)))
            .OrderBy(e => e.FullName)
            .Select(e => new { e.Id, e.FullName, e.MonthlyBasicSalary, e.EmploymentDate, e.ContractStartDate, e.ContractEndDate })
            .ToListAsync(cancellationToken);

        var days = to >= monthStart
            ? await _days.GetDaysAsync(monthStart, to, null, cancellationToken)
            : Array.Empty<AttendanceDayDto>();
        var daysByEmployee = days.GroupBy(d => d.EmployeeId).ToDictionary(g => g.Key, g => g.ToList());

        var unpaidLeaves = await _db.LeaveRequests.AsNoTracking()
            .Where(l => l.Status == LeaveRequestStatus.Approved
                && !l.LeaveType!.IsPaid
                && l.StartDate.Date <= monthEnd && l.EndDate.Date >= monthStart)
            .Select(l => new { l.EmployeeId, Start = l.StartDate.Date, End = l.EndDate.Date, l.IsHalfDay })
            .ToListAsync(cancellationToken);

        var result = new List<PayrollAttendanceSummaryDto>(employees.Count);
        foreach (var employee in employees)
        {
            // Service start: employment date, or the contract start when it was never entered.
            var serviceStart = (employee.EmploymentDate ?? employee.ContractStartDate).Date;
            var serviceEnd = employee.ContractEndDate?.Date;
            bool InService(DateTime date) => date >= serviceStart && (serviceEnd == null || date <= serviceEnd.Value);

            var dailyRate = employee.MonthlyBasicSalary / rules.MonthDivisorDays;
            var mine = daysByEmployee.TryGetValue(employee.Id, out var list)
                ? list.Where(d => InService(d.Date.Date)).ToList()
                : new List<AttendanceDayDto>();

            int overtimeMinutes = 0, holidayOvertimeMinutes = 0, lateMinutes = 0;
            decimal overtimeAmount = 0m, holidayOvertimeAmount = 0m, lateAmount = 0m;
            foreach (var day in mine)
            {
                var hours = day.ScheduledHours > 0 ? day.ScheduledHours : rules.FallbackDailyHours;
                var hourly = dailyRate / hours;

                if (day.OvertimeMinutes > 0)
                {
                    // Work on a public holiday or outside the roster (rest day) is paid at the holiday rate.
                    if (day.IsHoliday || day.Status == AttendanceDayStatus.Unscheduled)
                    {
                        holidayOvertimeMinutes += day.OvertimeMinutes;
                        holidayOvertimeAmount += day.OvertimeMinutes / 60m * hourly * rules.HolidayOvertimeRate;
                    }
                    else
                    {
                        overtimeMinutes += day.OvertimeMinutes;
                        overtimeAmount += day.OvertimeMinutes / 60m * hourly * rules.OvertimeRate;
                    }
                }

                var late = day.LateMinutes + day.EarlyLeaveMinutes;
                if (late > 0)
                {
                    lateMinutes += late;
                    if (rules.LateDeductionEnabled)
                        lateAmount += late / 60m * hourly;
                }
            }

            // Absent = every shift of that date was missed (a second shift that was worked cancels it).
            var absentDays = mine
                .GroupBy(d => d.Date.Date)
                .Count(g => g.All(d => d.Status == AttendanceDayStatus.Absent));

            // Unpaid leave: counted on scheduled, non-holiday days only; a half-day request costs half a day.
            decimal unpaidLeaveDays = 0m;
            foreach (var group in mine.GroupBy(d => d.Date.Date))
            {
                var date = group.Key;
                var leave = unpaidLeaves.FirstOrDefault(l => l.EmployeeId == employee.Id && l.Start <= date && l.End >= date);
                if (leave == null || group.Any(d => d.IsHoliday) || !group.Any(d => d.ScheduledHours > 0))
                    continue;
                if (leave.IsHalfDay)
                    unpaidLeaveDays += 0.5m;
                else if (group.All(d => d.Status == AttendanceDayStatus.OnLeave))
                    unpaidLeaveDays += 1m;
            }

            // Joined or left during the month: paid for the calendar days in service.
            var proration = 1m;
            if (rules.ProrateEnabled)
            {
                var from = serviceStart > monthStart ? serviceStart : monthStart;
                var until = serviceEnd.HasValue && serviceEnd.Value < monthEnd ? serviceEnd.Value : monthEnd;
                var served = until >= from ? (until - from).Days + 1 : 0;
                var daysInMonth = DateTime.DaysInMonth(monthStart.Year, monthStart.Month);
                proration = served >= daysInMonth ? 1m : (decimal)served / daysInMonth;
            }

            result.Add(new PayrollAttendanceSummaryDto(
                employee.Id,
                employee.FullName,
                employee.MonthlyBasicSalary,
                Money(dailyRate),
                overtimeMinutes,
                Money(overtimeAmount),
                holidayOvertimeMinutes,
                Money(holidayOvertimeAmount),
                lateMinutes,
                Money(lateAmount),
                absentDays,
                Money(rules.AutoAbsenceDeduction ? absentDays * dailyRate : 0m),
                unpaidLeaveDays,
                Money(unpaidLeaveDays * dailyRate),
                Math.Round(proration, 4)));
        }

        return result;
    }

    // Jordanian dinar has three decimals.
    private static decimal Money(decimal value) => Math.Round(value, 3, MidpointRounding.AwayFromZero);
}
