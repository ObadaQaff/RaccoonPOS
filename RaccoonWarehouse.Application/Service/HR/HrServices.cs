using Microsoft.EntityFrameworkCore;
using RaccoonWarehouse.Application.Service.Modules;
using RaccoonWarehouse.Application.Service.Accounting;
using RaccoonWarehouse.Core.Common;
using RaccoonWarehouse.Core.Modules;
using RaccoonWarehouse.Core.Permissions;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.Employees;
using RaccoonWarehouse.Domain.HR;
using RaccoonWarehouse.Domain.Users;
using System.Text.Json;

namespace RaccoonWarehouse.Application.Service.HR;

public interface IHrService
{
    Task<IReadOnlyList<AttendanceRowDto>> GetAttendanceAsync(DateTime from, DateTime to, int? employeeId = null, CancellationToken cancellationToken = default);
    Task<Result<int>> SaveAttendanceAsync(AttendanceEditDto model, CancellationToken cancellationToken = default);
    Task<Result<int>> RecordLoginAttendanceAsync(int userId, CancellationToken cancellationToken = default);
    Task<Result<int>> RecordLogoutAttendanceAsync(int userId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<LeaveRequest>> GetLeavesAsync(DateTime from, DateTime to, CancellationToken cancellationToken = default);
    Task<(int PendingCount, int TodayApprovedCount)> GetLeaveSummaryAsync(DateTime day, CancellationToken cancellationToken = default);
    Task<LeaveRequest?> GetLeaveAsync(int id, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<LeaveType>> GetLeaveTypesAsync(bool activeOnly = true, CancellationToken cancellationToken = default);
    Task<Result<int>> SaveLeaveTypeAsync(LeaveTypeEditDto model, CancellationToken cancellationToken = default);
    Task<Result<int>> SaveLeaveAsync(LeaveRequestEditDto model, CancellationToken cancellationToken = default);
    Task<Result> DecideLeaveAsync(int id, bool approve, string? reason, CancellationToken cancellationToken = default);
    Task<Result<int>> GeneratePayrollAsync(DateTime periodMonth, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PayrollSummaryDto>> GetPayrollAsync(DateTime periodMonth, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PayrollDetailDto>> GetPayrollDetailsAsync(DateTime periodMonth, CancellationToken cancellationToken = default);
    Task<Result> UpdatePayrollAsync(PayrollEditDto model, CancellationToken cancellationToken = default);
    Task<Result> SetPayrollStatusAsync(int periodId, PayrollStatus status, CancellationToken cancellationToken = default);
}

public sealed class HrService : IHrService
{
    private readonly ApplicationDbContext _db; private readonly IModuleStateStore _modules; private readonly IPermissionService? _permissions; private readonly IAccountingService _accounting;
    public HrService(ApplicationDbContext db, IModuleStateStore modules, IAccountingService accounting, IPermissionService? permissions = null) { _db = db; _modules = modules; _accounting = accounting; _permissions = permissions; }
    private void RequireEnabled() { if (!_modules.IsEnabled(ModuleStateStore.HrModuleKey) || !_modules.IsEnabled(ModuleStateStore.EmployeesModuleKey)) throw new InvalidOperationException("HR module is disabled or Employees is unavailable."); Require(PermissionLevel.View); }
    private bool AreHrModulesEnabled() => _modules.IsEnabled(ModuleStateStore.HrModuleKey) && _modules.IsEnabled(ModuleStateStore.EmployeesModuleKey);
    private void Require(PermissionLevel level) { if (_permissions != null && !_permissions.HasPermission("HR", level)) throw new UnauthorizedAccessException("HR permission denied."); }

    public async Task<IReadOnlyList<AttendanceRowDto>> GetAttendanceAsync(DateTime from, DateTime to, int? employeeId = null, CancellationToken cancellationToken = default)
    {
        RequireEnabled(); var query = _db.AttendanceRecords.AsNoTracking().Include(x => x.Employee).Where(x => x.WorkDate >= from.Date && x.WorkDate <= to.Date); if (employeeId.HasValue) query = query.Where(x => x.EmployeeId == employeeId.Value);
        return await query.OrderByDescending(x => x.WorkDate).Select(x => new AttendanceRowDto(x.Id, x.EmployeeId, x.Employee!.FullName, x.WorkDate, x.CheckIn, x.CheckOut, x.WorkedHours, x.LateMinutes, x.EarlyLeaveMinutes, x.Status)).ToListAsync(cancellationToken);
    }

    public async Task<Result<int>> SaveAttendanceAsync(AttendanceEditDto model, CancellationToken cancellationToken = default)
    {
        RequireEnabled(); Require(PermissionLevel.Manage); if (model.CheckIn.HasValue && model.CheckOut.HasValue) { var end = model.CheckOut.Value < model.CheckIn.Value ? model.CheckOut.Value.AddDays(1) : model.CheckOut.Value; var hours = (decimal)(end - model.CheckIn.Value).TotalHours; if (hours < 0 || hours > 24) return Result<int>.ValidationFail(new List<string> { "Invalid attendance duration." }); }
        var entity = model.Id == 0 ? await _db.AttendanceRecords.FirstOrDefaultAsync(x => x.EmployeeId == model.EmployeeId && x.WorkDate == model.WorkDate.Date, cancellationToken) ?? new AttendanceRecord { CreatedDate = DateTime.Now } : await _db.AttendanceRecords.FindAsync(new object[] { model.Id }, cancellationToken) ?? throw new InvalidOperationException("Attendance record was not found.");
        if (entity.Id == 0) _db.AttendanceRecords.Add(entity); entity.EmployeeId = model.EmployeeId; entity.ShiftAssignmentId = model.ShiftAssignmentId; entity.WorkDate = model.WorkDate.Date; entity.CheckIn = model.CheckIn; entity.CheckOut = model.CheckOut; entity.CorrectionReason = model.CorrectionReason; entity.Status = model.CorrectionReason == null ? AttendanceStatus.Present : AttendanceStatus.Corrected;
        if (model.CheckIn.HasValue && model.CheckOut.HasValue) { var end = model.CheckOut.Value < model.CheckIn.Value ? model.CheckOut.Value.AddDays(1) : model.CheckOut.Value; entity.WorkedHours = (decimal)(end - model.CheckIn.Value).TotalHours; } else entity.WorkedHours = 0; entity.UpdatedDate = DateTime.Now;
        await _db.SaveChangesAsync(cancellationToken); return Result<int>.Ok(entity.Id, "Attendance saved.");
    }

    public async Task<Result<int>> RecordLoginAttendanceAsync(int userId, CancellationToken cancellationToken = default)
    {
        if (!AreHrModulesEnabled())
            return Result<int>.Ok(0, "Automatic attendance is skipped because HR or Employees is disabled.");
        var employee = await ResolveAttendanceEmployeeAsync(userId, cancellationToken);
        if (employee == null) return Result<int>.Fail("لا يوجد موظف نشط مرتبط بهذا الحساب. / No active employee is linked to this user.");
        var today = DateTime.Today; var now = DateTime.Now;
        var record = await _db.AttendanceRecords.SingleOrDefaultAsync(x => x.EmployeeId == employee.Id && x.WorkDate == today, cancellationToken);
        if (record == null)
        {
            record = new AttendanceRecord { EmployeeId = employee.Id, WorkDate = today, CheckIn = now, Status = AttendanceStatus.Present, CreatedDate = now, UpdatedDate = now };
            _db.AttendanceRecords.Add(record); await _db.SaveChangesAsync(cancellationToken);
        }
        return Result<int>.Ok(record.Id, "Login attendance recorded.");
    }

    public async Task<Result<int>> RecordLogoutAttendanceAsync(int userId, CancellationToken cancellationToken = default)
    {
        if (!AreHrModulesEnabled())
            return Result<int>.Ok(0, "Automatic attendance is skipped because HR or Employees is disabled.");
        var employee = await ResolveAttendanceEmployeeAsync(userId, cancellationToken);
        if (employee == null) return Result<int>.Fail("لا يوجد موظف نشط مرتبط بهذا الحساب. / No active employee is linked to this user.");
        var today = DateTime.Today; var now = DateTime.Now;
        var record = await _db.AttendanceRecords.SingleOrDefaultAsync(x => x.EmployeeId == employee.Id && x.WorkDate == today, cancellationToken);
        if (record == null)
        {
            record = new AttendanceRecord { EmployeeId = employee.Id, WorkDate = today, CheckOut = now, Status = AttendanceStatus.Present, CreatedDate = now, UpdatedDate = now };
            _db.AttendanceRecords.Add(record);
        }
        else if (!record.CheckOut.HasValue)
        {
            record.CheckOut = now;
            var end = record.CheckIn.HasValue && now < record.CheckIn.Value ? now.AddDays(1) : now;
            record.WorkedHours = record.CheckIn.HasValue ? (decimal)(end - record.CheckIn.Value).TotalHours : 0m; record.UpdatedDate = now;
        }
        await _db.SaveChangesAsync(cancellationToken); return Result<int>.Ok(record.Id, "Logout attendance recorded.");
    }

    private async Task<Employee?> ResolveAttendanceEmployeeAsync(int userId, CancellationToken cancellationToken)
    {
        var employee = await _db.Employees.FirstOrDefaultAsync(x => x.UserId == userId && x.Status == EmployeeStatus.Active, cancellationToken);
        if (employee != null) return employee;

        var user = await _db.Set<User>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == userId, cancellationToken);
        if (user == null) return null;

        var candidates = await _db.Employees
            .Where(x => x.UserId == null && x.Status == EmployeeStatus.Active && (x.PhoneNumber == user.PhoneNumber || x.FullName == user.Name))
            .ToListAsync(cancellationToken);
        var normalizedUserPhone = NormalizeMatchValue(user.PhoneNumber);
        var normalizedUserName = NormalizeMatchValue(user.Name);
        var phoneMatches = string.IsNullOrWhiteSpace(normalizedUserPhone)
            ? new List<Employee>()
            : candidates.Where(x => NormalizeMatchValue(x.PhoneNumber) == normalizedUserPhone).ToList();
        var nameMatches = candidates.Where(x => NormalizeMatchValue(x.FullName) == normalizedUserName).ToList();
        employee = phoneMatches.Count == 1 ? phoneMatches[0] : nameMatches.Count == 1 ? nameMatches[0] : null;
        if (employee == null) return null;

        employee.UserId = userId;
        employee.UpdatedDate = DateTime.Now;
        await _db.SaveChangesAsync(cancellationToken);
        return employee;
    }

    private static string NormalizeMatchValue(string? value) => string.IsNullOrWhiteSpace(value)
        ? string.Empty
        : string.Join(' ', value.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    public async Task<IReadOnlyList<LeaveRequest>> GetLeavesAsync(DateTime from, DateTime to, CancellationToken cancellationToken = default) { RequireEnabled(); return await _db.LeaveRequests.AsNoTracking().Include(x => x.Employee).Include(x => x.LeaveType).Where(x => x.StartDate <= to.Date && x.EndDate >= from.Date).OrderByDescending(x => x.StartDate).ToListAsync(cancellationToken); }
    public async Task<(int PendingCount, int TodayApprovedCount)> GetLeaveSummaryAsync(DateTime day, CancellationToken cancellationToken = default)
    {
        RequireEnabled();
        var targetDay = day.Date;
        var summary = await _db.LeaveRequests
            .AsNoTracking()
            .GroupBy(_ => 1)
            .Select(group => new
            {
                PendingCount = group.Count(x => x.Status == LeaveRequestStatus.Pending),
                TodayApprovedCount = group.Count(x => x.Status == LeaveRequestStatus.Approved && x.StartDate <= targetDay && x.EndDate >= targetDay)
            })
            .SingleOrDefaultAsync(cancellationToken);

        return summary == null ? (0, 0) : (summary.PendingCount, summary.TodayApprovedCount);
    }
    public async Task<LeaveRequest?> GetLeaveAsync(int id, CancellationToken cancellationToken = default) { RequireEnabled(); return await _db.LeaveRequests.AsNoTracking().Include(x => x.Employee).Include(x => x.LeaveType).SingleOrDefaultAsync(x => x.Id == id, cancellationToken); }
    public async Task<IReadOnlyList<LeaveType>> GetLeaveTypesAsync(bool activeOnly = true, CancellationToken cancellationToken = default) { RequireEnabled(); var query = _db.LeaveTypes.AsNoTracking(); if (activeOnly) query = query.Where(x => x.IsActive); return await query.OrderBy(x => x.Name).ToListAsync(cancellationToken); }
    public async Task<Result<int>> SaveLeaveTypeAsync(LeaveTypeEditDto model, CancellationToken cancellationToken = default)
    {
        RequireEnabled(); Require(PermissionLevel.Manage); if (string.IsNullOrWhiteSpace(model.Name)) return Result<int>.ValidationFail(new List<string> { "Leave type name is required." });
        var duplicate = await _db.LeaveTypes.AnyAsync(x => x.Id != model.Id && x.Name == model.Name.Trim(), cancellationToken); if (duplicate) return Result<int>.Fail("A leave type with this name already exists.");
        var entity = model.Id == 0 ? new LeaveType { CreatedDate = DateTime.Now } : await _db.LeaveTypes.FindAsync(new object[] { model.Id }, cancellationToken) ?? throw new InvalidOperationException("Leave type was not found.");
        if (model.Id == 0) _db.LeaveTypes.Add(entity); entity.Name = model.Name.Trim(); entity.IsPaid = model.IsPaid; entity.DefaultAnnualBalance = model.DefaultAnnualBalance; entity.IsActive = model.IsActive; entity.UpdatedDate = DateTime.Now; await _db.SaveChangesAsync(cancellationToken); return Result<int>.Ok(entity.Id, "Leave type saved.");
    }
    public async Task<Result<int>> SaveLeaveAsync(LeaveRequestEditDto model, CancellationToken cancellationToken = default)
    {
        RequireEnabled(); Require(PermissionLevel.Manage); if (model.EndDate.Date < model.StartDate.Date) return Result<int>.ValidationFail(new List<string> { "Leave end date cannot be before start date." });
        var overlap = await _db.LeaveRequests.AnyAsync(x => x.EmployeeId == model.EmployeeId && x.Status == LeaveRequestStatus.Approved && x.Id != model.Id && x.StartDate <= model.EndDate && x.EndDate >= model.StartDate, cancellationToken); if (overlap) return Result<int>.Fail("Approved leave overlaps an existing leave.");
        var entity = model.Id == 0 ? new LeaveRequest { CreatedDate = DateTime.Now } : await _db.LeaveRequests.FindAsync(new object[] { model.Id }, cancellationToken) ?? throw new InvalidOperationException("Leave request was not found."); if (model.Id == 0) _db.LeaveRequests.Add(entity); entity.EmployeeId = model.EmployeeId; entity.LeaveTypeId = model.LeaveTypeId; entity.StartDate = model.StartDate.Date; entity.EndDate = model.EndDate.Date; entity.Days = (decimal)(model.EndDate.Date - model.StartDate.Date).TotalDays + 1; entity.Reason = model.Reason; entity.Status = LeaveRequestStatus.Pending; entity.UpdatedDate = DateTime.Now; await _db.SaveChangesAsync(cancellationToken); return Result<int>.Ok(entity.Id, "Leave request saved.");
    }
    public async Task<Result> DecideLeaveAsync(int id, bool approve, string? reason, CancellationToken cancellationToken = default) { RequireEnabled(); Require(PermissionLevel.Admin); var entity = await _db.LeaveRequests.FindAsync(new object[] { id }, cancellationToken); if (entity == null) return Result.Fail("Leave request was not found."); if (approve && await _db.LeaveRequests.AnyAsync(x => x.Id != id && x.EmployeeId == entity.EmployeeId && x.Status == LeaveRequestStatus.Approved && x.StartDate <= entity.EndDate && x.EndDate >= entity.StartDate, cancellationToken)) return Result.Fail("Approved leave overlaps an existing leave."); entity.Status = approve ? LeaveRequestStatus.Approved : LeaveRequestStatus.Rejected; entity.DecisionReason = reason; entity.UpdatedDate = DateTime.Now; await _db.SaveChangesAsync(cancellationToken); return Result.Ok("Leave decision saved."); }

    public async Task<Result<int>> GeneratePayrollAsync(DateTime periodMonth, CancellationToken cancellationToken = default)
    {
        RequireEnabled(); Require(PermissionLevel.Manage);
        var month = new DateTime(periodMonth.Year, periodMonth.Month, 1);
        var employees = await _db.Employees.AsNoTracking()
            .Where(x => x.Status == EmployeeStatus.Active)
            .ToListAsync(cancellationToken);

        if (employees.Count == 0)
            return Result<int>.Fail("لا يوجد موظفون نشطون لإنشاء كشف رواتب. / No active employees are available to generate payroll.");

        var period = await _db.PayrollPeriods
            .Include(x => x.Payrolls)
            .SingleOrDefaultAsync(x => x.PeriodMonth == month, cancellationToken);

        if (period != null && (period.Status != PayrollStatus.Draft || period.Payrolls.Count > 0))
            return Result<int>.Fail("Payroll already exists for this period.");

        var rule = await _db.SocialSecurityRules.AsNoTracking().Where(x => x.IsActive && x.EffectiveFrom <= month && (x.EffectiveTo == null || x.EffectiveTo >= month)).OrderByDescending(x => x.EffectiveFrom).FirstOrDefaultAsync(cancellationToken);
        period ??= new PayrollPeriod { PeriodMonth = month, CreatedDate = DateTime.Now };
        if (period.Id == 0)
            _db.PayrollPeriods.Add(period);

        foreach (var employee in employees)
        {
            var adjustments = await _db.HrAdjustments.AsNoTracking().Where(x => x.EmployeeId == employee.Id && x.Approved && x.PeriodMonth == month).ToListAsync(cancellationToken);
            var allowances = adjustments.Where(x => x.Type == HrAdjustmentType.Allowance).Sum(x => x.Amount); var bonuses = adjustments.Where(x => x.Type == HrAdjustmentType.Bonus).Sum(x => x.Amount); var overtime = adjustments.Where(x => x.Type == HrAdjustmentType.Overtime).Sum(x => x.Amount); var deductions = adjustments.Where(x => x.Type == HrAdjustmentType.Deduction).Sum(x => x.Amount); var gross = employee.MonthlyBasicSalary + allowances + bonuses + overtime; var baseAmount = Math.Clamp(gross, rule?.MinimumBase ?? 0, rule?.MaximumBase ?? decimal.MaxValue); var employeeSs = baseAmount * (rule?.EmployeeRate ?? 0) / 100; var employerSs = baseAmount * (rule?.EmployerRate ?? 0) / 100; var net = gross - deductions - employeeSs;
            var snapshot = JsonSerializer.Serialize(new { employee.MonthlyBasicSalary, allowances, bonuses, overtime, deductions, employeeSs, employerSs, rule?.EmployeeRate, rule?.EmployerRate }); period.Payrolls.Add(new EmployeePayroll { EmployeeId = employee.Id, EmployeeNameSnapshot = employee.FullName, BasicSalary = employee.MonthlyBasicSalary, Allowances = allowances, Bonuses = bonuses, Overtime = overtime, Deductions = deductions, EmployeeSocialSecurity = employeeSs, EmployerSocialSecurity = employerSs, GrossAmount = gross, NetAmount = net, CalculationSnapshotJson = snapshot, CreatedDate = DateTime.Now });
        }
        await _db.SaveChangesAsync(cancellationToken); return Result<int>.Ok(period.Id, "Payroll draft generated.");
    }
    public async Task<IReadOnlyList<PayrollSummaryDto>> GetPayrollAsync(DateTime periodMonth, CancellationToken cancellationToken = default) { RequireEnabled(); var month = new DateTime(periodMonth.Year, periodMonth.Month, 1); return await _db.EmployeePayrolls.AsNoTracking().Include(x => x.PayrollPeriod).Where(x => x.PayrollPeriod!.PeriodMonth == month).OrderBy(x => x.EmployeeNameSnapshot).Select(x => new PayrollSummaryDto(x.Id, x.EmployeeId, x.EmployeeNameSnapshot, x.PayrollPeriod!.PeriodMonth, x.PayrollPeriod.Status, x.GrossAmount, x.NetAmount)).ToListAsync(cancellationToken); }
    public async Task<IReadOnlyList<PayrollDetailDto>> GetPayrollDetailsAsync(DateTime periodMonth, CancellationToken cancellationToken = default)
    {
        RequireEnabled();
        var month = new DateTime(periodMonth.Year, periodMonth.Month, 1);
        return await _db.EmployeePayrolls.AsNoTracking().Include(x => x.PayrollPeriod)
            .Where(x => x.PayrollPeriod!.PeriodMonth == month)
            .OrderBy(x => x.EmployeeNameSnapshot)
            .Select(x => new PayrollDetailDto(x.Id, x.PayrollPeriodId, x.EmployeeId, x.EmployeeNameSnapshot, x.PayrollPeriod!.PeriodMonth, x.PayrollPeriod.Status, x.BasicSalary, x.Allowances, x.Bonuses, x.Overtime, x.UnpaidAbsence, x.Deductions, x.EmployeeSocialSecurity, x.EmployerSocialSecurity, x.GrossAmount, x.NetAmount))
            .ToListAsync(cancellationToken);
    }
    public async Task<Result> UpdatePayrollAsync(PayrollEditDto model, CancellationToken cancellationToken = default)
    {
        RequireEnabled(); Require(PermissionLevel.Manage);
        if (model.BasicSalary < 0 || model.Allowances < 0 || model.Bonuses < 0 || model.Overtime < 0 || model.UnpaidAbsence < 0 || model.Deductions < 0)
            return Result.Fail("لا يمكن إدخال قيم سالبة. / Negative values are not allowed.");
        var payroll = await _db.EmployeePayrolls.Include(x => x.PayrollPeriod).SingleOrDefaultAsync(x => x.Id == model.Id, cancellationToken);
        if (payroll == null) return Result.Fail("سجل الراتب غير موجود. / Payroll record was not found.");
        if (payroll.PayrollPeriod?.Status != PayrollStatus.Draft) return Result.Fail("لا يمكن تعديل كشف تم اعتماده أو دفعه. / Approved or paid payroll cannot be edited.");
        var month = payroll.PayrollPeriod.PeriodMonth;
        var rule = await _db.SocialSecurityRules.AsNoTracking().Where(x => x.IsActive && x.EffectiveFrom <= month && (x.EffectiveTo == null || x.EffectiveTo >= month)).OrderByDescending(x => x.EffectiveFrom).FirstOrDefaultAsync(cancellationToken);
        payroll.BasicSalary = model.BasicSalary; payroll.Allowances = model.Allowances; payroll.Bonuses = model.Bonuses; payroll.Overtime = model.Overtime; payroll.UnpaidAbsence = model.UnpaidAbsence; payroll.Deductions = model.Deductions;
        payroll.GrossAmount = payroll.BasicSalary + payroll.Allowances + payroll.Bonuses + payroll.Overtime;
        var baseAmount = Math.Clamp(payroll.GrossAmount, rule?.MinimumBase ?? 0, rule?.MaximumBase ?? decimal.MaxValue);
        payroll.EmployeeSocialSecurity = baseAmount * (rule?.EmployeeRate ?? 0) / 100; payroll.EmployerSocialSecurity = baseAmount * (rule?.EmployerRate ?? 0) / 100;
        payroll.NetAmount = payroll.GrossAmount - payroll.UnpaidAbsence - payroll.Deductions - payroll.EmployeeSocialSecurity;
        payroll.CalculationSnapshotJson = JsonSerializer.Serialize(new { payroll.BasicSalary, payroll.Allowances, payroll.Bonuses, payroll.Overtime, payroll.UnpaidAbsence, payroll.Deductions, payroll.EmployeeSocialSecurity, payroll.EmployerSocialSecurity, rule?.EmployeeRate, rule?.EmployerRate }); payroll.UpdatedDate = DateTime.Now;
        await _db.SaveChangesAsync(cancellationToken); return Result.Ok("Payroll updated.");
    }
    public async Task<Result> SetPayrollStatusAsync(int periodId, PayrollStatus status, CancellationToken cancellationToken = default)
    {
        RequireEnabled(); Require(PermissionLevel.Admin);
        var period = await _db.PayrollPeriods.Include(x => x.Payrolls).SingleOrDefaultAsync(x => x.Id == periodId, cancellationToken);
        if (period == null) return Result.Fail("Payroll period was not found.");
        if (status == PayrollStatus.Paid && period.Status != PayrollStatus.Approved) return Result.Fail("Payroll must be approved before payment.");
        if (status == PayrollStatus.Approved && period.Status == PayrollStatus.Draft)
        {
            var posting = await _accounting.PostPayrollEntryAsync(period);
            if (!posting.Success) return Result.Fail($"Payroll approved state was not saved because accounting posting failed. {posting.Message}");
            period.ApprovedAt = DateTime.Now;
        }
        period.Status = status;
        if (status == PayrollStatus.Paid) period.PaidAt = DateTime.Now;
        await _db.SaveChangesAsync(cancellationToken); return Result.Ok("Payroll status saved and accounting journal posted.");
    }
}
