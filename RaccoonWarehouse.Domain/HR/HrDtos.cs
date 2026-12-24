using RaccoonWarehouse.Domain.Enums;
namespace RaccoonWarehouse.Domain.HR;
public sealed record AttendanceRowDto(int Id, int EmployeeId, string EmployeeName, DateTime WorkDate, DateTime? CheckIn, DateTime? CheckOut, decimal WorkedHours, int LateMinutes, int EarlyLeaveMinutes, AttendanceStatus Status);
public sealed class AttendanceEditDto { public int Id { get; set; } public int EmployeeId { get; set; } public int? ShiftAssignmentId { get; set; } public DateTime WorkDate { get; set; } = DateTime.Today; public DateTime? CheckIn { get; set; } public DateTime? CheckOut { get; set; } public string? CorrectionReason { get; set; } }
public sealed class LeaveRequestEditDto { public int Id { get; set; } public int EmployeeId { get; set; } public int LeaveTypeId { get; set; } public DateTime StartDate { get; set; } = DateTime.Today; public DateTime EndDate { get; set; } = DateTime.Today; public string? Reason { get; set; } public bool IsHalfDay { get; set; } }
public sealed class LeaveTypeEditDto { public int Id { get; set; } public string Name { get; set; } = string.Empty; public bool IsPaid { get; set; } = true; public decimal DefaultAnnualBalance { get; set; } public bool IsActive { get; set; } = true; public bool DeductsBalance { get; set; } = true; public decimal SeniorAnnualBalance { get; set; } public int SeniorAfterYears { get; set; } public decimal MaxCarryOverDays { get; set; } public bool CountHolidays { get; set; } public bool CountRestDays { get; set; } public bool AllowHalfDay { get; set; } }
public sealed record LeaveBalanceDto(int EmployeeId, int LeaveTypeId, string LeaveTypeName, int Year, bool DeductsBalance, decimal EntitledDays, decimal CarriedOverDays, decimal UsedDays, decimal PendingDays, bool IsManualEntitlement = false) { public decimal RemainingDays => EntitledDays + CarriedOverDays - UsedDays - PendingDays; }
/// <summary>One employee's balance of a leave type (all-employees view).</summary>
public sealed record EmployeeLeaveBalanceDto(int EmployeeId, string EmployeeName, int ServiceYears, LeaveBalanceDto Balance);
public sealed record LeaveDayPreviewDto(decimal Days, LeaveBalanceDto? Balance);
/// <summary>Organization-wide leave rules (HR settings). Defaults: Friday rest, pending requests reserve the balance.</summary>
public sealed record HrLeaveRules(IReadOnlyList<DayOfWeek> DefaultRestDays, bool PendingReservesBalance)
{
    public const string DefaultRestDaysKey = "HR.DefaultRestDays";
    public const string PendingReservesBalanceKey = "HR.PendingReservesLeaveBalance";
    public static HrLeaveRules Default { get; } = new(new[] { DayOfWeek.Friday }, true);
    /// <summary>Reads the two AppSettings values; a missing value keeps its default.</summary>
    public static HrLeaveRules Parse(string? restDays, string? pendingReserves)
    {
        var days = restDays == null
            ? Default.DefaultRestDays
            : restDays.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(x => int.TryParse(x, out var n) && n is >= 0 and <= 6 ? (DayOfWeek?)n : null)
                .Where(x => x.HasValue).Select(x => x!.Value).Distinct().ToList();
        var reserves = pendingReserves == null ? Default.PendingReservesBalance : pendingReserves.Trim() != "0";
        return new HrLeaveRules(days, reserves);
    }
    public string RestDaysText => string.Join(",", DefaultRestDays.Select(d => (int)d));
}
/// <summary>Organization-wide payroll rules (AppSettings). Jordan-law values are only the defaults.</summary>
public sealed record HrPayrollRules(
    int MonthDivisorDays,
    decimal FallbackDailyHours,
    decimal OvertimeRate,
    decimal HolidayOvertimeRate,
    bool LateDeductionEnabled,
    bool AutoAbsenceDeduction,
    bool ProrateEnabled)
{
    public const string MonthDivisorDaysKey = "HR.Payroll.MonthDivisorDays";
    public const string FallbackDailyHoursKey = "HR.Payroll.FallbackDailyHours";
    public const string OvertimeRateKey = "HR.Payroll.OvertimeRate";
    public const string HolidayOvertimeRateKey = "HR.Payroll.HolidayOvertimeRate";
    public const string LateDeductionEnabledKey = "HR.Payroll.LateDeductionEnabled";
    public const string AutoAbsenceDeductionKey = "HR.Payroll.AutoAbsenceDeduction";
    public const string ProrateEnabledKey = "HR.Payroll.ProrateEnabled";
    public static readonly string[] Keys = { MonthDivisorDaysKey, FallbackDailyHoursKey, OvertimeRateKey, HolidayOvertimeRateKey, LateDeductionEnabledKey, AutoAbsenceDeductionKey, ProrateEnabledKey };
    public static HrPayrollRules Default { get; } = new(30, 8m, 1.25m, 1.50m, true, true, true);

    /// <summary>Reads the AppSettings values; a missing or invalid value keeps its default.</summary>
    public static HrPayrollRules Parse(IReadOnlyDictionary<string, string> values)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        int Int(string key, int fallback, int min, int max)
            => values.TryGetValue(key, out var text) && int.TryParse(text, System.Globalization.NumberStyles.Integer, inv, out var n) && n >= min && n <= max ? n : fallback;
        decimal Dec(string key, decimal fallback, decimal min, decimal max)
            => values.TryGetValue(key, out var text) && decimal.TryParse(text, System.Globalization.NumberStyles.Number, inv, out var n) && n >= min && n <= max ? n : fallback;
        bool Flag(string key, bool fallback)
            => values.TryGetValue(key, out var text) && !string.IsNullOrWhiteSpace(text) ? text.Trim() != "0" : fallback;
        return new HrPayrollRules(
            Int(MonthDivisorDaysKey, Default.MonthDivisorDays, 1, 31),
            Dec(FallbackDailyHoursKey, Default.FallbackDailyHours, 1m, 24m),
            Dec(OvertimeRateKey, Default.OvertimeRate, 0m, 10m),
            Dec(HolidayOvertimeRateKey, Default.HolidayOvertimeRate, 0m, 10m),
            Flag(LateDeductionEnabledKey, Default.LateDeductionEnabled),
            Flag(AutoAbsenceDeductionKey, Default.AutoAbsenceDeduction),
            Flag(ProrateEnabledKey, Default.ProrateEnabled));
    }
}

/// <summary>
/// What one employee's attendance means for one month's pay, before the manager's review.
/// Overtime and late amounts are proposals; absence and unpaid leave are deducted as they are.
/// </summary>
public sealed record PayrollAttendanceSummaryDto(
    int EmployeeId,
    string EmployeeName,
    decimal MonthlySalary,
    decimal DailyRate,
    int OvertimeMinutes,
    decimal OvertimeAmount,
    int HolidayOvertimeMinutes,
    decimal HolidayOvertimeAmount,
    int LateMinutes,
    decimal LateDeductionAmount,
    decimal AbsentDays,
    decimal AbsenceAmount,
    decimal UnpaidLeaveDays,
    decimal UnpaidLeaveAmount,
    decimal ProrationFactor);
/// <summary>
/// One employee in the monthly attendance review: the computed figures plus the manager's decision.
/// The per-minute rates price overtime the manager types in when nothing was proposed.
/// </summary>
public sealed record PayrollAttendanceReviewRowDto(
    PayrollAttendanceSummaryDto Summary,
    int ApprovedOvertimeMinutes,
    int ApprovedHolidayOvertimeMinutes,
    bool OvertimeApproved,
    int LateDecision,
    decimal ApprovedOvertimeAmount,
    decimal ConfirmedLateAmount,
    string? Note,
    bool IsLocked,
    decimal OvertimeMinuteRate,
    decimal HolidayOvertimeMinuteRate)
{
    public const int LateWaiting = 0;
    public const int LateConfirmed = 1;
    public const int LateCancelled = 2;

    /// <summary>Approved overtime money: the proposal scaled to the approved minutes, or the fallback rate when nothing was proposed.</summary>
    public static decimal OvertimeAmountFor(int approvedMinutes, int proposedMinutes, decimal proposedAmount, decimal minuteRate)
        => approvedMinutes <= 0 ? 0m
            : Math.Round(proposedMinutes > 0 ? proposedAmount * approvedMinutes / proposedMinutes : approvedMinutes * minuteRate, 3, MidpointRounding.AwayFromZero);
}

public sealed class PayrollAttendanceReviewEditDto
{
    public int EmployeeId { get; set; }
    public int ApprovedOvertimeMinutes { get; set; }
    public int ApprovedHolidayOvertimeMinutes { get; set; }
    public bool OvertimeApproved { get; set; }
    public int LateDecision { get; set; }
    public string? Note { get; set; }
}
public sealed record PayrollSummaryDto(int Id, int EmployeeId, string EmployeeName, DateTime PeriodMonth, PayrollStatus Status, decimal GrossAmount, decimal NetAmount);
public sealed record PayrollDetailDto(int Id, int PayrollPeriodId, int EmployeeId, string EmployeeName, DateTime PeriodMonth, PayrollStatus Status, decimal BasicSalary, decimal Allowances, decimal Bonuses, decimal Overtime, decimal UnpaidAbsence, decimal Deductions, decimal EmployeeSocialSecurity, decimal EmployerSocialSecurity, decimal GrossAmount, decimal NetAmount, decimal LateDeduction = 0m, IReadOnlyList<PayrollLineDto>? Lines = null);
/// <summary>One line of a salary's breakdown. Description is "Arabic | English"; deductions are negative.</summary>
public sealed record PayrollLineDto(string Description, decimal Amount);
public sealed class PayrollEditDto { public int Id { get; set; } public decimal BasicSalary { get; set; } public decimal Allowances { get; set; } public decimal Bonuses { get; set; } public decimal Overtime { get; set; } public decimal UnpaidAbsence { get; set; } public decimal Deductions { get; set; } }
