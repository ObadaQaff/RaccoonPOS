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
using System.Globalization;
using System.Text.Json;

namespace RaccoonWarehouse.Application.Service.HR;

public interface IHrService
{
    Task<IReadOnlyList<AttendanceRowDto>> GetAttendanceAsync(DateTime from, DateTime to, int? employeeId = null, CancellationToken cancellationToken = default, bool includeOpen = false);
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
    /// <summary>Cancels a pending or approved request; an approved one needs a reason and gives its days back.</summary>
    Task<Result> CancelLeaveAsync(int id, string? reason, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<LeaveBalanceDto>> GetLeaveBalancesAsync(int employeeId, int year, CancellationToken cancellationToken = default);
    /// <summary>Working days of the request and the balance before it (for the request window).</summary>
    Task<Result<LeaveDayPreviewDto>> PreviewLeaveAsync(LeaveRequestEditDto model, CancellationToken cancellationToken = default);
    /// <summary>Sets the year's entitlement by hand; days = null goes back to the automatic calculation.</summary>
    Task<Result> SetLeaveEntitlementAsync(int employeeId, int leaveTypeId, int year, decimal? days, CancellationToken cancellationToken = default);
    /// <summary>Balance of one leave type for every active employee.</summary>
    Task<IReadOnlyList<EmployeeLeaveBalanceDto>> GetTypeBalancesAsync(int leaveTypeId, int year, CancellationToken cancellationToken = default);
    /// <summary>What each active employee's attendance means for the month's pay (computed, nothing is saved).</summary>
    Task<IReadOnlyList<PayrollAttendanceSummaryDto>> GetPayrollAttendanceSummaryAsync(DateTime periodMonth, CancellationToken cancellationToken = default);
    /// <summary>The month's attendance figures with the manager's saved decisions (overtime approved, late deduction confirmed or cancelled).</summary>
    Task<IReadOnlyList<PayrollAttendanceReviewRowDto>> GetPayrollAttendanceReviewAsync(DateTime periodMonth, CancellationToken cancellationToken = default);
    Task<Result> SavePayrollAttendanceReviewAsync(DateTime periodMonth, IReadOnlyList<PayrollAttendanceReviewEditDto> rows, int? reviewedBy, CancellationToken cancellationToken = default);
    /// <summary>Builds the month's draft from salaries, approved adjustments, attendance and the saved attendance review. replaceDraft rebuilds an existing draft (manual edits are lost).</summary>
    Task<Result<int>> GeneratePayrollAsync(DateTime periodMonth, bool replaceDraft = false, CancellationToken cancellationToken = default);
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

    public async Task<IReadOnlyList<AttendanceRowDto>> GetAttendanceAsync(DateTime from, DateTime to, int? employeeId = null, CancellationToken cancellationToken = default, bool includeOpen = false)
    {
        // includeOpen: also return shifts still open from before the range (employee never logged out).
        RequireEnabled(); var fromDate = from.Date; var toDate = to.Date; var query = _db.AttendanceRecords.AsNoTracking().Include(x => x.Employee).Where(x => (x.WorkDate >= fromDate && x.WorkDate <= toDate) || (includeOpen && x.WorkDate < fromDate && x.CheckIn != null && x.CheckOut == null)); if (employeeId.HasValue) query = query.Where(x => x.EmployeeId == employeeId.Value);
        return await query.OrderByDescending(x => x.WorkDate).Select(x => new AttendanceRowDto(x.Id, x.EmployeeId, x.Employee!.FullName, x.WorkDate, x.CheckIn, x.CheckOut, x.WorkedHours, x.LateMinutes, x.EarlyLeaveMinutes, x.Status)).ToListAsync(cancellationToken);
    }

    public async Task<Result<int>> SaveAttendanceAsync(AttendanceEditDto model, CancellationToken cancellationToken = default)
    {
        RequireEnabled(); Require(PermissionLevel.Manage);

        var errors = new List<string>();
        if (model.EmployeeId <= 0) errors.Add("اختر الموظف. / Select an employee.");
        if (!model.CheckIn.HasValue) errors.Add("وقت الحضور مطلوب. / Check-in time is required.");
        if (model.CheckIn.HasValue && model.CheckOut.HasValue && model.CheckOut.Value <= model.CheckIn.Value) errors.Add("وقت الانصراف يجب أن يكون بعد وقت الحضور. / Check-out must be after check-in.");
        if (string.IsNullOrWhiteSpace(model.CorrectionReason)) errors.Add("سبب التعديل مطلوب. / A correction reason is required.");
        if (errors.Count > 0) return Result<int>.ValidationFail(errors);

        var workDate = model.WorkDate.Date;
        // Several records per day are allowed, but they must not overlap in time
        // (an open record runs until now and beyond, so it overlaps anything after its check-in).
        var newIn = model.CheckIn!.Value; var newOut = model.CheckOut ?? DateTime.MaxValue;
        if (await _db.AttendanceRecords.AnyAsync(x => x.Id != model.Id && x.EmployeeId == model.EmployeeId && x.CheckIn != null
                && x.CheckIn < newOut && (x.CheckOut == null || x.CheckOut > newIn), cancellationToken))
            return Result<int>.ValidationFail(new List<string> { "يتداخل هذا الوقت مع سجل دوام آخر لنفس الموظف. / This time overlaps another attendance record of the same employee." });
        // Only one open shift per employee, otherwise login/logout cannot tell which one to continue or close.
        if (!model.CheckOut.HasValue && await _db.AttendanceRecords.AnyAsync(x => x.Id != model.Id && x.EmployeeId == model.EmployeeId && x.CheckIn != null && x.CheckOut == null, cancellationToken))
            return Result<int>.ValidationFail(new List<string> { "لهذا الموظف دوام مفتوح آخر. أغلقه أولاً. / This employee already has another open shift. Close it first." });

        AttendanceRecord entity;
        if (model.Id == 0)
        {
            entity = new AttendanceRecord { CreatedDate = DateTime.Now };
            _db.AttendanceRecords.Add(entity);
        }
        else
        {
            entity = await _db.AttendanceRecords.FindAsync(new object[] { model.Id }, cancellationToken) ?? throw new InvalidOperationException("Attendance record was not found.");
        }

        entity.EmployeeId = model.EmployeeId; entity.ShiftAssignmentId = model.ShiftAssignmentId; entity.WorkDate = workDate;
        entity.CheckIn = model.CheckIn; entity.CheckOut = model.CheckOut;
        entity.CorrectionReason = model.CorrectionReason!.Trim(); entity.Status = AttendanceStatus.Corrected;
        entity.WorkedHours = model.CheckOut.HasValue ? (decimal)(model.CheckOut.Value - model.CheckIn!.Value).TotalHours : 0m;
        entity.UpdatedDate = DateTime.Now;
        await _db.SaveChangesAsync(cancellationToken); return Result<int>.Ok(entity.Id, "Attendance saved.");
    }

    // Login: an open shift (no logout yet, from today or an earlier day) simply continues.
    // Otherwise a new record starts: logout ends a record, so a second login on the same
    // day opens a new record (several records per day are allowed).
    public async Task<Result<int>> RecordLoginAttendanceAsync(int userId, CancellationToken cancellationToken = default)
    {
        if (!AreHrModulesEnabled())
            return Result<int>.Ok(0, "Automatic attendance is skipped because HR or Employees is disabled.");
        var employee = await ResolveAttendanceEmployeeAsync(userId, cancellationToken);
        if (employee == null) return Result<int>.Fail("لا يوجد موظف نشط مرتبط بهذا الحساب. / No active employee is linked to this user.");

        var open = await FindOpenAttendanceAsync(employee.Id, cancellationToken);
        if (open != null) return Result<int>.Ok(open.Id, "Attendance continues on the open shift.");

        var today = DateTime.Today; var now = DateTime.Now;
        var record = new AttendanceRecord { EmployeeId = employee.Id, WorkDate = today, CheckIn = now, Status = AttendanceStatus.Present, CreatedDate = now, UpdatedDate = now };
        _db.AttendanceRecords.Add(record);
        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.GetBaseException() is Microsoft.Data.SqlClient.SqlException { Number: 2601 or 2627 })
        {
            // The database still has the old UNIQUE (EmployeeId, WorkDate) index.
            _db.Entry(record).State = EntityState.Detached;
            return Result<int>.Fail("قاعدة البيانات لا تسمح بأكثر من سجل حضور باليوم. شغّل سكربت ATTENDANCE_MULTIPLE_RECORDS_PER_DAY_DATABASE_UPDATE.sql. / The database still allows one attendance record per day; run ATTENDANCE_MULTIPLE_RECORDS_PER_DAY_DATABASE_UPDATE.sql.");
        }
        return Result<int>.Ok(record.Id, "Login attendance recorded.");
    }

    // Logout ends the shift: it closes the latest open check-in, whatever day it started on.
    public async Task<Result<int>> RecordLogoutAttendanceAsync(int userId, CancellationToken cancellationToken = default)
    {
        if (!AreHrModulesEnabled())
            return Result<int>.Ok(0, "Automatic attendance is skipped because HR or Employees is disabled.");
        var employee = await ResolveAttendanceEmployeeAsync(userId, cancellationToken);
        if (employee == null) return Result<int>.Fail("لا يوجد موظف نشط مرتبط بهذا الحساب. / No active employee is linked to this user.");

        var open = await FindOpenAttendanceAsync(employee.Id, cancellationToken);
        if (open == null) return Result<int>.Ok(0, "No open shift to close.");

        var now = DateTime.Now;
        open.CheckOut = now;
        open.WorkedHours = now > open.CheckIn!.Value ? (decimal)(now - open.CheckIn.Value).TotalHours : 0m;
        open.UpdatedDate = now;
        await _db.SaveChangesAsync(cancellationToken); return Result<int>.Ok(open.Id, "Logout attendance recorded.");
    }

    private Task<AttendanceRecord?> FindOpenAttendanceAsync(int employeeId, CancellationToken cancellationToken)
        => _db.AttendanceRecords.Where(x => x.EmployeeId == employeeId && x.CheckIn != null && x.CheckOut == null)
            .OrderByDescending(x => x.CheckIn).FirstOrDefaultAsync(cancellationToken);

    // Attendance is recorded only for a user explicitly linked to an active employee.
    private Task<Employee?> ResolveAttendanceEmployeeAsync(int userId, CancellationToken cancellationToken)
        => _db.Employees.FirstOrDefaultAsync(x => x.UserId == userId && x.Status == EmployeeStatus.Active, cancellationToken);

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
        var duplicate = await _db.LeaveTypes.AnyAsync(x => x.Id != model.Id && x.Name == model.Name.Trim(), cancellationToken); if (duplicate) return FailInt("يوجد نوع إجازة بنفس الاسم. / A leave type with this name already exists.");
        var entity = model.Id == 0 ? new LeaveType { CreatedDate = DateTime.Now } : await _db.LeaveTypes.FindAsync(new object[] { model.Id }, cancellationToken) ?? throw new InvalidOperationException("Leave type was not found.");
        if (model.DefaultAnnualBalance < 0 || model.SeniorAnnualBalance < 0 || model.SeniorAfterYears < 0 || model.MaxCarryOverDays < 0) return Result<int>.ValidationFail(new List<string> { "لا يمكن إدخال قيم سالبة. / Values cannot be negative." });
        if (model.Id == 0) _db.LeaveTypes.Add(entity); entity.Name = model.Name.Trim(); entity.IsPaid = model.IsPaid; entity.DefaultAnnualBalance = model.DefaultAnnualBalance; entity.IsActive = model.IsActive; entity.DeductsBalance = model.DeductsBalance; entity.SeniorAnnualBalance = model.SeniorAnnualBalance; entity.SeniorAfterYears = model.SeniorAfterYears; entity.MaxCarryOverDays = model.MaxCarryOverDays; entity.CountHolidays = model.CountHolidays; entity.CountRestDays = model.CountRestDays; entity.AllowHalfDay = model.AllowHalfDay; entity.UpdatedDate = DateTime.Now; await _db.SaveChangesAsync(cancellationToken); return Result<int>.Ok(entity.Id, "Leave type saved.");
    }
    public async Task<Result<int>> SaveLeaveAsync(LeaveRequestEditDto model, CancellationToken cancellationToken = default)
    {
        RequireEnabled(); Require(PermissionLevel.Manage);
        var start = model.StartDate.Date; var end = model.EndDate.Date;
        if (end < start) return FailInt("تاريخ النهاية قبل تاريخ البداية. / Leave end date cannot be before start date.");
        if (start.Year != end.Year) return FailInt("الإجازة لازم تكون ضمن نفس السنة، قسّمها لطلبين. / A leave must be within one year; split it into two requests.");
        var type = await _db.LeaveTypes.AsNoTracking().SingleOrDefaultAsync(x => x.Id == model.LeaveTypeId, cancellationToken);
        if (type == null) return FailInt("نوع الإجازة غير موجود. / Leave type was not found.");
        LeaveRequest? entity = null;
        if (model.Id != 0)
        {
            entity = await _db.LeaveRequests.FindAsync(new object[] { model.Id }, cancellationToken);
            if (entity == null) return FailInt("طلب الإجازة غير موجود. / Leave request was not found.");
            if (entity.Status != LeaveRequestStatus.Pending) return FailInt("يمكن تعديل الطلبات قيد الانتظار فقط. ألغِ الإجازة المقبولة واعمل طلب جديد. / Only pending requests can be edited; cancel an approved leave and create a new request.");
        }
        var overlap = await _db.LeaveRequests.AnyAsync(x => x.EmployeeId == model.EmployeeId && x.Id != model.Id && (x.Status == LeaveRequestStatus.Approved || x.Status == LeaveRequestStatus.Pending) && x.StartDate <= end && x.EndDate >= start, cancellationToken);
        if (overlap) return FailInt("الفترة متداخلة مع إجازة مقبولة أو قيد الانتظار. / The period overlaps an approved or pending leave.");
        var calc = new LeaveBalanceCalculator(_db);
        decimal days = await calc.CountWorkingDaysAsync(model.EmployeeId, start, end, type, cancellationToken);
        if (model.IsHalfDay)
        {
            if (!type.AllowHalfDay) return FailInt("هذا النوع لا يسمح بنص يوم. / This leave type does not allow half days.");
            if (start != end) return FailInt("نص اليوم لازم يكون يوم واحد. / A half day must be a single date.");
            if (days > 0) days = 0.5m;
        }
        if (days == 0) return FailInt("كل أيام الفترة عطل أو أيام راحة. / Every day in this period is a holiday or a rest day.");
        if (type.DeductsBalance)
        {
            var balance = await calc.GetBalanceAsync(model.EmployeeId, type, start.Year, model.Id == 0 ? null : model.Id, cancellationToken);
            if (days > balance.RemainingDays) return FailInt($"الرصيد المتبقي {balance.RemainingDays:0.#} يوم والطلب {days} يوم. / Remaining balance is {balance.RemainingDays:0.#} days; the request needs {days}.");
        }
        if (entity == null) { entity = new LeaveRequest { CreatedDate = DateTime.Now }; _db.LeaveRequests.Add(entity); }
        entity.EmployeeId = model.EmployeeId; entity.LeaveTypeId = model.LeaveTypeId; entity.StartDate = start; entity.EndDate = end; entity.Days = days; entity.IsHalfDay = model.IsHalfDay && days == 0.5m; entity.Reason = model.Reason; entity.Status = LeaveRequestStatus.Pending; entity.UpdatedDate = DateTime.Now;
        await _db.SaveChangesAsync(cancellationToken);
        return Result<int>.Ok(entity.Id, "Leave request saved.");
    }
    public async Task<Result> DecideLeaveAsync(int id, bool approve, string? reason, CancellationToken cancellationToken = default)
    {
        RequireEnabled(); Require(PermissionLevel.Admin);
        var entity = await _db.LeaveRequests.FindAsync(new object[] { id }, cancellationToken);
        if (entity == null) return Fail("طلب الإجازة غير موجود. / Leave request was not found.");
        if (entity.Status != LeaveRequestStatus.Pending) return Fail("الطلب ليس قيد الانتظار. / The request is not pending.");
        var type = await _db.LeaveTypes.AsNoTracking().SingleAsync(x => x.Id == entity.LeaveTypeId, cancellationToken);
        var calc = new LeaveBalanceCalculator(_db);
        if (approve)
        {
            if (await _db.LeaveRequests.AnyAsync(x => x.Id != id && x.EmployeeId == entity.EmployeeId && x.Status == LeaveRequestStatus.Approved && x.StartDate <= entity.EndDate && x.EndDate >= entity.StartDate, cancellationToken))
                return Fail("الفترة متداخلة مع إجازة مقبولة. / Approved leave overlaps an existing leave.");
            // Recount: a holiday or roster change may have happened since the request was made.
            decimal days = await calc.CountWorkingDaysAsync(entity.EmployeeId, entity.StartDate, entity.EndDate, type, cancellationToken);
            if (entity.IsHalfDay && days > 0) days = 0.5m;
            if (days == 0) return Fail("كل أيام الفترة عطل أو أيام راحة. / Every day in this period is a holiday or a rest day.");
            if (type.DeductsBalance)
            {
                var balance = await calc.GetBalanceAsync(entity.EmployeeId, type, entity.StartDate.Year, id, cancellationToken);
                if (days > balance.RemainingDays) return Fail($"الرصيد المتبقي {balance.RemainingDays:0.#} يوم والطلب {days} يوم. / Remaining balance is {balance.RemainingDays:0.#} days; the request needs {days}.");
            }
            entity.Days = days;
        }
        entity.Status = approve ? LeaveRequestStatus.Approved : LeaveRequestStatus.Rejected; entity.DecisionReason = reason; entity.UpdatedDate = DateTime.Now;
        await _db.SaveChangesAsync(cancellationToken);
        await calc.SyncBalanceRowAsync(entity.EmployeeId, type, entity.StartDate.Year, cancellationToken);
        return Result.Ok("Leave decision saved.");
    }
    public async Task<Result> CancelLeaveAsync(int id, string? reason, CancellationToken cancellationToken = default)
    {
        RequireEnabled(); Require(PermissionLevel.Admin);
        var entity = await _db.LeaveRequests.FindAsync(new object[] { id }, cancellationToken);
        if (entity == null) return Fail("طلب الإجازة غير موجود. / Leave request was not found.");
        if (entity.Status != LeaveRequestStatus.Pending && entity.Status != LeaveRequestStatus.Approved) return Fail("يمكن إلغاء الطلبات قيد الانتظار أو المقبولة فقط. / Only pending or approved requests can be cancelled.");
        if (entity.Status == LeaveRequestStatus.Approved && string.IsNullOrWhiteSpace(reason)) return Fail("سبب الإلغاء مطلوب للإجازة المقبولة. / A reason is required to cancel an approved leave.");
        entity.Status = LeaveRequestStatus.Cancelled; entity.DecisionReason = string.IsNullOrWhiteSpace(reason) ? entity.DecisionReason : reason.Trim(); entity.UpdatedDate = DateTime.Now;
        await _db.SaveChangesAsync(cancellationToken);
        var type = await _db.LeaveTypes.AsNoTracking().SingleAsync(x => x.Id == entity.LeaveTypeId, cancellationToken);
        await new LeaveBalanceCalculator(_db).SyncBalanceRowAsync(entity.EmployeeId, type, entity.StartDate.Year, cancellationToken);
        return Result.Ok("Leave cancelled.");
    }
    public async Task<IReadOnlyList<LeaveBalanceDto>> GetLeaveBalancesAsync(int employeeId, int year, CancellationToken cancellationToken = default)
    {
        RequireEnabled();
        var types = await _db.LeaveTypes.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.Name).ToListAsync(cancellationToken);
        var calc = new LeaveBalanceCalculator(_db);
        var result = new List<LeaveBalanceDto>();
        foreach (var type in types) result.Add(await calc.GetBalanceAsync(employeeId, type, year, null, cancellationToken));
        return result;
    }
    public async Task<Result> SetLeaveEntitlementAsync(int employeeId, int leaveTypeId, int year, decimal? days, CancellationToken cancellationToken = default)
    {
        RequireEnabled(); Require(PermissionLevel.Manage);
        if (days < 0) return Fail("لا يمكن إدخال قيمة سالبة. / The value cannot be negative.");
        var type = await _db.LeaveTypes.AsNoTracking().SingleOrDefaultAsync(x => x.Id == leaveTypeId, cancellationToken);
        if (type == null) return Fail("نوع الإجازة غير موجود. / Leave type was not found.");
        if (!type.DeductsBalance) return Fail("هذا النوع بدون رصيد. / This leave type has no balance.");
        if (!await _db.Employees.AnyAsync(x => x.Id == employeeId, cancellationToken)) return Fail("الموظف غير موجود. / Employee was not found.");
        var row = await _db.LeaveBalances.SingleOrDefaultAsync(b => b.EmployeeId == employeeId && b.LeaveTypeId == leaveTypeId && b.Year == year, cancellationToken);
        if (row == null)
        {
            row = new LeaveBalance { EmployeeId = employeeId, LeaveTypeId = leaveTypeId, Year = year, CreatedDate = DateTime.Now };
            _db.LeaveBalances.Add(row);
        }
        row.IsManualEntitlement = days.HasValue;
        if (days.HasValue) row.EntitledDays = days.Value;
        row.UpdatedDate = DateTime.Now;
        await _db.SaveChangesAsync(cancellationToken);
        // Refreshes the stored figures (and the automatic entitlement when the manual one was removed).
        await new LeaveBalanceCalculator(_db).SyncBalanceRowAsync(employeeId, type, year, cancellationToken);
        return Result.Ok("Leave entitlement saved.");
    }
    public async Task<IReadOnlyList<EmployeeLeaveBalanceDto>> GetTypeBalancesAsync(int leaveTypeId, int year, CancellationToken cancellationToken = default)
    {
        RequireEnabled();
        var result = new List<EmployeeLeaveBalanceDto>();
        var type = await _db.LeaveTypes.AsNoTracking().SingleOrDefaultAsync(x => x.Id == leaveTypeId, cancellationToken);
        if (type == null) return result;
        var employees = await _db.Employees.AsNoTracking()
            .Where(e => e.Status == EmployeeStatus.Active)
            .OrderBy(e => e.FullName)
            .Select(e => new { e.Id, e.FullName, e.EmploymentDate, e.ContractStartDate })
            .ToListAsync(cancellationToken);
        var calc = new LeaveBalanceCalculator(_db);
        var today = DateTime.Today;
        foreach (var employee in employees)
        {
            var start = (employee.EmploymentDate ?? employee.ContractStartDate).Date;
            var serviceYears = 0;
            if (start.Year >= 1950 && start <= today)
            {
                serviceYears = today.Year - start.Year;
                if (start.AddYears(serviceYears) > today) serviceYears--;
            }
            result.Add(new EmployeeLeaveBalanceDto(employee.Id, employee.FullName, serviceYears, await calc.GetBalanceAsync(employee.Id, type, year, null, cancellationToken)));
        }
        return result;
    }
    public async Task<Result<LeaveDayPreviewDto>> PreviewLeaveAsync(LeaveRequestEditDto model, CancellationToken cancellationToken = default)
    {
        RequireEnabled();
        if (model.EndDate.Date < model.StartDate.Date) return Result<LeaveDayPreviewDto>.Fail("End before start", new List<string> { "تاريخ النهاية قبل تاريخ البداية. / Leave end date cannot be before start date." })!;
        var type = await _db.LeaveTypes.AsNoTracking().SingleOrDefaultAsync(x => x.Id == model.LeaveTypeId, cancellationToken);
        var calc = new LeaveBalanceCalculator(_db);
        decimal days = type == null ? 0 : await calc.CountWorkingDaysAsync(model.EmployeeId, model.StartDate, model.EndDate, type, cancellationToken);
        if (model.IsHalfDay && type?.AllowHalfDay == true && model.StartDate.Date == model.EndDate.Date && days > 0) days = 0.5m;
        LeaveBalanceDto? balance = type == null ? null : await calc.GetBalanceAsync(model.EmployeeId, type, model.StartDate.Year, model.Id == 0 ? null : model.Id, cancellationToken);
        return Result<LeaveDayPreviewDto>.Ok(new LeaveDayPreviewDto(days, balance));
    }
    // Leave windows show Errors, so the message is put there too.
    private static Result Fail(string message) => Result.Fail(message, new List<string> { message });
    private static Result<int> FailInt(string message) => Result<int>.Fail(message, new List<string> { message });

    public async Task<IReadOnlyList<PayrollAttendanceSummaryDto>> GetPayrollAttendanceSummaryAsync(DateTime periodMonth, CancellationToken cancellationToken = default)
    {
        RequireEnabled(); Require(PermissionLevel.View);
        return await new PayrollAttendanceCalculator(_db, new AttendanceDayService(_db)).ComputeAsync(periodMonth, cancellationToken);
    }
    public async Task<IReadOnlyList<PayrollAttendanceReviewRowDto>> GetPayrollAttendanceReviewAsync(DateTime periodMonth, CancellationToken cancellationToken = default)
    {
        RequireEnabled(); Require(PermissionLevel.View);
        var month = new DateTime(periodMonth.Year, periodMonth.Month, 1);
        var dayService = new AttendanceDayService(_db);
        var rules = await dayService.GetPayrollRulesAsync(cancellationToken);
        var summaries = await new PayrollAttendanceCalculator(_db, dayService).ComputeAsync(month, cancellationToken);
        var stored = await _db.PayrollAttendanceReviews.AsNoTracking().Where(x => x.PeriodMonth == month).ToListAsync(cancellationToken);
        var locked = await IsPayrollLockedAsync(month, cancellationToken);
        return summaries.Select(summary =>
        {
            var review = stored.FirstOrDefault(x => x.EmployeeId == summary.EmployeeId);
            var (normalRate, holidayRate) = OvertimeMinuteRates(summary, rules);
            var approved = review?.OvertimeApproved == true;
            // Open month: amounts follow the attendance as it is now. Locked month: what was saved.
            var overtimeAmount = !approved ? 0m
                : locked ? review!.OvertimeAmount
                : PayrollAttendanceReviewRowDto.OvertimeAmountFor(review!.ApprovedOvertimeMinutes, summary.OvertimeMinutes, summary.OvertimeAmount, normalRate)
                    + PayrollAttendanceReviewRowDto.OvertimeAmountFor(review.ApprovedHolidayOvertimeMinutes, summary.HolidayOvertimeMinutes, summary.HolidayOvertimeAmount, holidayRate);
            var lateAmount = review?.LateDecision != PayrollAttendanceReviewRowDto.LateConfirmed ? 0m
                : locked ? review.LateDeductionAmount
                : summary.LateDeductionAmount;
            return new PayrollAttendanceReviewRowDto(summary, review?.ApprovedOvertimeMinutes ?? 0, review?.ApprovedHolidayOvertimeMinutes ?? 0, approved,
                review?.LateDecision ?? PayrollAttendanceReviewRowDto.LateWaiting, overtimeAmount, lateAmount, review?.Note, locked, normalRate, holidayRate);
        }).ToList();
    }
    // Money per overtime minute when the manager enters overtime that attendance did not propose.
    private static (decimal Normal, decimal Holiday) OvertimeMinuteRates(PayrollAttendanceSummaryDto summary, HrPayrollRules rules)
    {
        var perMinute = summary.DailyRate / rules.FallbackDailyHours / 60m;
        return (perMinute * rules.OvertimeRate, perMinute * rules.HolidayOvertimeRate);
    }
    // Approved or paid payroll freezes that month's attendance review.
    private Task<bool> IsPayrollLockedAsync(DateTime month, CancellationToken cancellationToken)
        => _db.PayrollPeriods.AsNoTracking().AnyAsync(x => x.PeriodMonth == month && x.Status != PayrollStatus.Draft, cancellationToken);
    public async Task<Result> SavePayrollAttendanceReviewAsync(DateTime periodMonth, IReadOnlyList<PayrollAttendanceReviewEditDto> rows, int? reviewedBy, CancellationToken cancellationToken = default)
    {
        RequireEnabled(); Require(PermissionLevel.Manage);
        var month = new DateTime(periodMonth.Year, periodMonth.Month, 1);
        if (await IsPayrollLockedAsync(month, cancellationToken))
            return Fail("\u0643\u0634\u0641 \u0631\u0648\u0627\u062a\u0628 \u0647\u0630\u0627 \u0627\u0644\u0634\u0647\u0631 \u0645\u0639\u062a\u0645\u062f \u0623\u0648 \u0645\u062f\u0641\u0648\u0639\u060c \u0644\u0627 \u064a\u0645\u0643\u0646 \u062a\u0639\u062f\u064a\u0644 \u0627\u0644\u0645\u0631\u0627\u062c\u0639\u0629. / This month's payroll is approved or paid; the review cannot be changed.");
        const int maxMinutes = 31 * 24 * 60;
        if (rows.Any(x => x.ApprovedOvertimeMinutes < 0 || x.ApprovedOvertimeMinutes > maxMinutes || x.ApprovedHolidayOvertimeMinutes < 0 || x.ApprovedHolidayOvertimeMinutes > maxMinutes || x.LateDecision < 0 || x.LateDecision > 2))
            return Fail("\u0642\u064a\u0645 \u0627\u0644\u0645\u0631\u0627\u062c\u0639\u0629 \u063a\u064a\u0631 \u0635\u062d\u064a\u062d\u0629. / The review values are not valid.");

        var dayService = new AttendanceDayService(_db);
        var rules = await dayService.GetPayrollRulesAsync(cancellationToken);
        var summaries = (await new PayrollAttendanceCalculator(_db, dayService).ComputeAsync(month, cancellationToken)).ToDictionary(x => x.EmployeeId);
        var stored = await _db.PayrollAttendanceReviews.Where(x => x.PeriodMonth == month).ToListAsync(cancellationToken);
        var now = DateTime.Now;
        foreach (var row in rows)
        {
            if (!summaries.TryGetValue(row.EmployeeId, out var summary))
                continue; // no longer an active employee
            var review = stored.FirstOrDefault(x => x.EmployeeId == row.EmployeeId);
            if (review == null)
            {
                review = new PayrollAttendanceReview { EmployeeId = row.EmployeeId, PeriodMonth = month, CreatedDate = now };
                _db.PayrollAttendanceReviews.Add(review);
                stored.Add(review);
            }
            var (normalRate, holidayRate) = OvertimeMinuteRates(summary, rules);
            review.ApprovedOvertimeMinutes = row.ApprovedOvertimeMinutes;
            review.ApprovedHolidayOvertimeMinutes = row.ApprovedHolidayOvertimeMinutes;
            review.OvertimeApproved = row.OvertimeApproved;
            review.LateDecision = row.LateDecision;
            review.OvertimeAmount = !row.OvertimeApproved ? 0m
                : PayrollAttendanceReviewRowDto.OvertimeAmountFor(row.ApprovedOvertimeMinutes, summary.OvertimeMinutes, summary.OvertimeAmount, normalRate)
                    + PayrollAttendanceReviewRowDto.OvertimeAmountFor(row.ApprovedHolidayOvertimeMinutes, summary.HolidayOvertimeMinutes, summary.HolidayOvertimeAmount, holidayRate);
            review.LateDeductionAmount = row.LateDecision == PayrollAttendanceReviewRowDto.LateConfirmed ? summary.LateDeductionAmount : 0m;
            review.Note = string.IsNullOrWhiteSpace(row.Note) ? null : row.Note.Trim();
            review.ReviewedBy = reviewedBy;
            review.ReviewedAt = now;
            review.UpdatedDate = now;
        }
        await _db.SaveChangesAsync(cancellationToken);
        return Result.Ok("Attendance review saved.");
    }
    public async Task<Result<int>> GeneratePayrollAsync(DateTime periodMonth, bool replaceDraft = false, CancellationToken cancellationToken = default)
    {
        RequireEnabled(); Require(PermissionLevel.Manage);
        var month = new DateTime(periodMonth.Year, periodMonth.Month, 1);

        var period = await _db.PayrollPeriods
            .Include(x => x.Payrolls)
            .SingleOrDefaultAsync(x => x.PeriodMonth == month, cancellationToken);

        if (period != null && period.Status != PayrollStatus.Draft)
            return Result<int>.Fail("كشف هذا الشهر معتمد أو مدفوع ولا يمكن إعادة إنشائه. / This month's payroll is approved or paid and cannot be regenerated.");
        if (period != null && period.Payrolls.Count > 0 && !replaceDraft)
            return Result<int>.Fail("Payroll already exists for this period.");

        // Attendance money per employee (active, or contract ended this month) and the manager's saved decisions.
        var dayService = new AttendanceDayService(_db);
        var rules = await dayService.GetPayrollRulesAsync(cancellationToken);
        var summaries = await new PayrollAttendanceCalculator(_db, dayService).ComputeAsync(month, cancellationToken);
        if (summaries.Count == 0)
            return Result<int>.Fail("لا يوجد موظفون نشطون لإنشاء كشف رواتب. / No active employees are available to generate payroll.");

        var reviews = (await _db.PayrollAttendanceReviews.AsNoTracking().Where(x => x.PeriodMonth == month).ToListAsync(cancellationToken))
            .GroupBy(x => x.EmployeeId).ToDictionary(g => g.Key, g => g.First());
        var allAdjustments = await _db.HrAdjustments.AsNoTracking().Where(x => x.Approved && x.PeriodMonth == month).ToListAsync(cancellationToken);
        var rule = await _db.SocialSecurityRules.AsNoTracking().Where(x => x.IsActive && x.EffectiveFrom <= month && (x.EffectiveTo == null || x.EffectiveTo >= month)).OrderByDescending(x => x.EffectiveFrom).FirstOrDefaultAsync(cancellationToken);

        var now = DateTime.Now;
        var waiting = 0;
        var rows = new List<EmployeePayroll>(summaries.Count);
        foreach (var summary in summaries)
        {
            var adjustments = allAdjustments.Where(x => x.EmployeeId == summary.EmployeeId).ToList();
            var allowances = adjustments.Where(x => x.Type == HrAdjustmentType.Allowance).Sum(x => x.Amount);
            var bonuses = adjustments.Where(x => x.Type == HrAdjustmentType.Bonus).Sum(x => x.Amount);
            var manualOvertime = adjustments.Where(x => x.Type == HrAdjustmentType.Overtime).Sum(x => x.Amount);
            var deductions = adjustments.Where(x => x.Type == HrAdjustmentType.Deduction).Sum(x => x.Amount);

            reviews.TryGetValue(summary.EmployeeId, out var review);
            var overtimeApproved = review?.OvertimeApproved == true;
            var lateConfirmed = review?.LateDecision == PayrollAttendanceReviewRowDto.LateConfirmed;
            var hasProposedOvertime = summary.OvertimeMinutes > 0 || summary.HolidayOvertimeMinutes > 0;
            var lateWaiting = summary.LateDeductionAmount > 0m && (review?.LateDecision ?? PayrollAttendanceReviewRowDto.LateWaiting) == PayrollAttendanceReviewRowDto.LateWaiting;
            if ((hasProposedOvertime && !overtimeApproved) || lateWaiting)
                waiting++;

            // Approved overtime is priced exactly as the review screen prices it.
            var (normalRate, holidayRate) = OvertimeMinuteRates(summary, rules);
            var normalOvertime = overtimeApproved ? PayrollAttendanceReviewRowDto.OvertimeAmountFor(review!.ApprovedOvertimeMinutes, summary.OvertimeMinutes, summary.OvertimeAmount, normalRate) : 0m;
            var holidayOvertime = overtimeApproved ? PayrollAttendanceReviewRowDto.OvertimeAmountFor(review!.ApprovedHolidayOvertimeMinutes, summary.HolidayOvertimeMinutes, summary.HolidayOvertimeAmount, holidayRate) : 0m;
            var overtime = manualOvertime + normalOvertime + holidayOvertime;

            var basic = PayrollMoney(summary.MonthlySalary * summary.ProrationFactor);
            var late = lateConfirmed ? summary.LateDeductionAmount : 0m;
            // Attendance deductions never take more than the basic salary of the month.
            var attendanceRaw = summary.AbsenceAmount + summary.UnpaidLeaveAmount + late;
            var attendanceDeduction = Math.Min(attendanceRaw, basic);
            late = Math.Min(late, attendanceDeduction);

            var gross = basic + allowances + bonuses + overtime;
            var baseAmount = Math.Clamp(gross, rule?.MinimumBase ?? 0, rule?.MaximumBase ?? decimal.MaxValue);
            var employeeSs = baseAmount * (rule?.EmployeeRate ?? 0) / 100;
            var employerSs = baseAmount * (rule?.EmployerRate ?? 0) / 100;
            var net = gross - attendanceDeduction - deductions - employeeSs;

            var payroll = new EmployeePayroll
            {
                EmployeeId = summary.EmployeeId, EmployeeNameSnapshot = summary.EmployeeName,
                BasicSalary = basic, Allowances = allowances, Bonuses = bonuses, Overtime = overtime,
                UnpaidAbsence = attendanceDeduction, LateDeduction = late, Deductions = deductions,
                EmployeeSocialSecurity = employeeSs, EmployerSocialSecurity = employerSs, GrossAmount = gross, NetAmount = net,
                CalculationSnapshotJson = JsonSerializer.Serialize(new
                {
                    summary.MonthlySalary, summary.ProrationFactor, basic, allowances, bonuses, manualOvertime, normalOvertime, holidayOvertime,
                    summary.AbsentDays, summary.AbsenceAmount, summary.UnpaidLeaveDays, summary.UnpaidLeaveAmount, summary.LateMinutes, late,
                    attendanceDeduction, deductions, employeeSs, employerSs, rule?.EmployeeRate, rule?.EmployerRate
                }),
                CreatedDate = now, UpdatedDate = now
            };

            // Where every figure came from ("Arabic | English"; deductions negative, notes zero).
            void Line(string arabic, string english, decimal amount)
                => payroll.Lines.Add(new EmployeePayrollLine { Description = arabic + " | " + english, Amount = amount, CreatedDate = now, UpdatedDate = now });
            var percent = (summary.ProrationFactor * 100m).ToString("0.#", CultureInfo.InvariantCulture);
            if (summary.ProrationFactor < 1m)
                Line($"الراتب الأساسي — نسبي {percent}% من {summary.MonthlySalary:0.000}", $"Basic salary — prorated {percent}% of {summary.MonthlySalary:0.000}", basic);
            else
                Line("الراتب الأساسي", "Basic salary", basic);
            if (allowances != 0m) Line("البدلات", "Allowances", allowances);
            if (bonuses != 0m) Line("المكافآت", "Bonuses", bonuses);
            if (overtimeApproved && review!.ApprovedOvertimeMinutes > 0)
                Line($"إضافي عادي معتمد {PayrollHours(review.ApprovedOvertimeMinutes)} ساعة", $"Approved normal overtime {PayrollHours(review.ApprovedOvertimeMinutes)} h", normalOvertime);
            if (overtimeApproved && review!.ApprovedHolidayOvertimeMinutes > 0)
                Line($"إضافي عطل معتمد {PayrollHours(review.ApprovedHolidayOvertimeMinutes)} ساعة", $"Approved holiday overtime {PayrollHours(review.ApprovedHolidayOvertimeMinutes)} h", holidayOvertime);
            if (hasProposedOvertime && !overtimeApproved)
                Line($"إضافي غير معتمد (لم يُحتسب) {PayrollHours(summary.OvertimeMinutes + summary.HolidayOvertimeMinutes)} ساعة", $"Overtime not approved (not paid) {PayrollHours(summary.OvertimeMinutes + summary.HolidayOvertimeMinutes)} h", 0m);
            if (manualOvertime != 0m) Line("إضافي يدوي (تعديلات معتمدة)", "Manual overtime (approved adjustments)", manualOvertime);
            if (summary.AbsenceAmount > 0m)
                Line($"غياب {summary.AbsentDays} يوم", $"Absence {summary.AbsentDays} day(s)", -summary.AbsenceAmount);
            if (summary.UnpaidLeaveAmount > 0m)
                Line($"إجازة بدون راتب {summary.UnpaidLeaveDays:0.#} يوم", $"Unpaid leave {summary.UnpaidLeaveDays:0.#} day(s)", -summary.UnpaidLeaveAmount);
            if (lateConfirmed && summary.LateDeductionAmount > 0m)
                Line($"تأخير ومغادرة مبكرة {summary.LateMinutes} دقيقة", $"Late and early leave {summary.LateMinutes} min", -summary.LateDeductionAmount);
            else if (lateWaiting)
                Line($"تأخير بانتظار القرار (لم يُخصم) {summary.LateMinutes} دقيقة", $"Late waiting for a decision (not deducted) {summary.LateMinutes} min", 0m);
            if (attendanceRaw > attendanceDeduction)
                Line("تعديل: خصم الدوام لا يتجاوز الراتب الأساسي", "Adjustment: attendance deduction is capped at the basic salary", attendanceRaw - attendanceDeduction);
            if (deductions != 0m) Line("خصومات (تعديلات معتمدة)", "Deductions (approved adjustments)", -deductions);
            if (employeeSs != 0m) Line("ضمان اجتماعي — حصة الموظف", "Social security — employee share", -employeeSs);

            rows.Add(payroll);
        }

        if (period == null)
        {
            period = new PayrollPeriod { PeriodMonth = month, CreatedDate = now };
            _db.PayrollPeriods.Add(period);
        }
        else if (period.Payrolls.Count > 0)
        {
            // Rebuild: the old draft rows (and their lines, by cascade) go first.
            _db.EmployeePayrolls.RemoveRange(period.Payrolls.ToList());
            await _db.SaveChangesAsync(cancellationToken);
        }
        foreach (var row in rows)
            period.Payrolls.Add(row);
        period.UpdatedDate = now;
        await _db.SaveChangesAsync(cancellationToken);
        return Result<int>.Ok(period.Id, waiting > 0
            ? $"تم إنشاء المسودة. {waiting} موظف ما زال بانتظار قرار في مراجعة الدوام ولم يُحتسب إضافيّه أو تأخيره. / Draft generated. {waiting} employee(s) still wait for an attendance-review decision; their overtime or late deduction is not included."
            : "Payroll draft generated.");
    }
    // Jordanian dinar has three decimals.
    private static decimal PayrollMoney(decimal value) => Math.Round(value, 3, MidpointRounding.AwayFromZero);
    private static string PayrollHours(int minutes) => (minutes / 60).ToString(CultureInfo.InvariantCulture) + ":" + (minutes % 60).ToString("00", CultureInfo.InvariantCulture);
    public async Task<IReadOnlyList<PayrollSummaryDto>> GetPayrollAsync(DateTime periodMonth, CancellationToken cancellationToken = default) { RequireEnabled(); var month = new DateTime(periodMonth.Year, periodMonth.Month, 1); return await _db.EmployeePayrolls.AsNoTracking().Include(x => x.PayrollPeriod).Where(x => x.PayrollPeriod!.PeriodMonth == month).OrderBy(x => x.EmployeeNameSnapshot).Select(x => new PayrollSummaryDto(x.Id, x.EmployeeId, x.EmployeeNameSnapshot, x.PayrollPeriod!.PeriodMonth, x.PayrollPeriod.Status, x.GrossAmount, x.NetAmount)).ToListAsync(cancellationToken); }
    public async Task<IReadOnlyList<PayrollDetailDto>> GetPayrollDetailsAsync(DateTime periodMonth, CancellationToken cancellationToken = default)
    {
        RequireEnabled();
        var month = new DateTime(periodMonth.Year, periodMonth.Month, 1);
        return await _db.EmployeePayrolls.AsNoTracking().Include(x => x.PayrollPeriod)
            .Where(x => x.PayrollPeriod!.PeriodMonth == month)
            .OrderBy(x => x.EmployeeNameSnapshot)
            .Select(x => new PayrollDetailDto(x.Id, x.PayrollPeriodId, x.EmployeeId, x.EmployeeNameSnapshot, x.PayrollPeriod!.PeriodMonth, x.PayrollPeriod.Status, x.BasicSalary, x.Allowances, x.Bonuses, x.Overtime, x.UnpaidAbsence, x.Deductions, x.EmployeeSocialSecurity, x.EmployerSocialSecurity, x.GrossAmount, x.NetAmount, x.LateDeduction, x.Lines.OrderBy(l => l.Id).Select(l => new PayrollLineDto(l.Description, l.Amount)).ToList()))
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
        // The late part can never be more than the attendance deduction it sits in.
        payroll.LateDeduction = Math.Min(payroll.LateDeduction, payroll.UnpaidAbsence);
        const string manualEditLine = "عُدّل الراتب يدوياً بعد الإنشاء — البنود أعلاه قد لا تطابق | Edited by hand after generation — the lines above may no longer match";
        if (!await _db.EmployeePayrollLines.AnyAsync(x => x.EmployeePayrollId == payroll.Id && x.Description == manualEditLine, cancellationToken))
            _db.EmployeePayrollLines.Add(new EmployeePayrollLine { EmployeePayrollId = payroll.Id, Description = manualEditLine, Amount = 0m, CreatedDate = DateTime.Now, UpdatedDate = DateTime.Now });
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
