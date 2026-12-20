using RaccoonWarehouse.Domain.Base;
using RaccoonWarehouse.Domain.Employees;
using RaccoonWarehouse.Domain.Enums;

namespace RaccoonWarehouse.Domain.HR;

public sealed class AttendanceRecord : BaseEntity
{
    public int EmployeeId { get; set; } public Employee? Employee { get; set; }
    public int? ShiftAssignmentId { get; set; } public EmployeeShiftAssignment? ShiftAssignment { get; set; }
    public DateTime WorkDate { get; set; } public DateTime? CheckIn { get; set; } public DateTime? CheckOut { get; set; }
    public decimal WorkedHours { get; set; } public int LateMinutes { get; set; } public int EarlyLeaveMinutes { get; set; }
    public AttendanceStatus Status { get; set; } = AttendanceStatus.Present; public string? CorrectionReason { get; set; }
}

public sealed class LeaveType : BaseEntity
{
    public string Name { get; set; } = string.Empty; public bool IsPaid { get; set; } public decimal DefaultAnnualBalance { get; set; } public bool IsActive { get; set; } = true;
    /// <summary>False = no balance (e.g. unpaid leave): no check, no deduction.</summary>
    public bool DeductsBalance { get; set; } = true;
    /// <summary>Yearly days once the employee has SeniorAfterYears full years of service (0 = not used).</summary>
    public decimal SeniorAnnualBalance { get; set; }
    public int SeniorAfterYears { get; set; }
    /// <summary>Unused days moved to the next year, at most this many (0 = no carry-over).</summary>
    public decimal MaxCarryOverDays { get; set; }
    /// <summary>True = public holidays inside the period are counted as leave days.</summary>
    public bool CountHolidays { get; set; }
    /// <summary>True = rest days inside the period are counted as leave days.</summary>
    public bool CountRestDays { get; set; }
    public bool AllowHalfDay { get; set; }
}
public sealed class LeaveRequest : BaseEntity
{
    public int EmployeeId { get; set; } public Employee? Employee { get; set; } public int LeaveTypeId { get; set; } public LeaveType? LeaveType { get; set; }
    public DateTime StartDate { get; set; } public DateTime EndDate { get; set; } public decimal Days { get; set; } public bool IsHalfDay { get; set; } public LeaveRequestStatus Status { get; set; } = LeaveRequestStatus.Pending; public string? Reason { get; set; } public string? DecisionReason { get; set; }
}
public sealed class LeaveBalance : BaseEntity { public int EmployeeId { get; set; } public Employee? Employee { get; set; } public int LeaveTypeId { get; set; } public LeaveType? LeaveType { get; set; } public int Year { get; set; } public decimal EntitledDays { get; set; } public decimal UsedDays { get; set; } public decimal CarriedOverDays { get; set; }
    // True = EntitledDays was set by hand and is not recalculated.
    public bool IsManualEntitlement { get; set; } }
/// <summary>Official day off (one day or a range such as Eid). An employee with no attendance on it is not absent.</summary>
public sealed class PublicHoliday : BaseEntity { public string Name { get; set; } = string.Empty; public DateTime StartDate { get; set; } public DateTime EndDate { get; set; } public string? Notes { get; set; } public bool IsActive { get; set; } = true; }
public sealed class HrAdjustment : BaseEntity { public int EmployeeId { get; set; } public Employee? Employee { get; set; } public DateTime PeriodMonth { get; set; } public HrAdjustmentType Type { get; set; } public decimal Amount { get; set; } public decimal Hours { get; set; } public bool Approved { get; set; } public string Reason { get; set; } = string.Empty; }
public sealed class SocialSecurityRule : BaseEntity { public string Name { get; set; } = string.Empty; public DateTime EffectiveFrom { get; set; } public DateTime? EffectiveTo { get; set; } public decimal EmployeeRate { get; set; } public decimal EmployerRate { get; set; } public decimal? MinimumBase { get; set; } public decimal? MaximumBase { get; set; } public bool IsActive { get; set; } = true; }
public sealed class PayrollPeriod : BaseEntity { public DateTime PeriodMonth { get; set; } public PayrollStatus Status { get; set; } = PayrollStatus.Draft; public DateTime? ApprovedAt { get; set; } public DateTime? PaidAt { get; set; } public string? ApprovalNote { get; set; } public ICollection<EmployeePayroll> Payrolls { get; set; } = new List<EmployeePayroll>(); }
public sealed class EmployeePayroll : BaseEntity { public int PayrollPeriodId { get; set; } public PayrollPeriod? PayrollPeriod { get; set; } public int EmployeeId { get; set; } public Employee? Employee { get; set; } public string EmployeeNameSnapshot { get; set; } = string.Empty; public decimal BasicSalary { get; set; } public decimal Allowances { get; set; } public decimal Bonuses { get; set; } public decimal Overtime { get; set; } public decimal UnpaidAbsence { get; set; } public decimal Deductions { get; set; } public decimal LateDeduction { get; set; } public decimal EmployeeSocialSecurity { get; set; } public decimal EmployerSocialSecurity { get; set; } public decimal GrossAmount { get; set; } public decimal NetAmount { get; set; } public string CalculationSnapshotJson { get; set; } = string.Empty; public ICollection<EmployeePayrollLine> Lines { get; set; } = new List<EmployeePayrollLine>(); }
/// <summary>
/// The manager's decision on one employee's attendance for one payroll month:
/// approved overtime and whether the proposed late deduction is confirmed or cancelled.
/// </summary>
public sealed class PayrollAttendanceReview : BaseEntity
{
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public DateTime PeriodMonth { get; set; }
    public int ApprovedOvertimeMinutes { get; set; }
    public int ApprovedHolidayOvertimeMinutes { get; set; }
    public bool OvertimeApproved { get; set; }
    // 0 = waiting, 1 = confirmed as a deduction, 2 = cancelled.
    public int LateDecision { get; set; }
    public decimal OvertimeAmount { get; set; }
    public decimal LateDeductionAmount { get; set; }
    public string? Note { get; set; }
    public int? ReviewedBy { get; set; }
    public DateTime? ReviewedAt { get; set; }
}
public sealed class EmployeePayrollLine : BaseEntity { public int EmployeePayrollId { get; set; } public EmployeePayroll? EmployeePayroll { get; set; } public string Description { get; set; } = string.Empty; public decimal Amount { get; set; } }
