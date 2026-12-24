using Microsoft.EntityFrameworkCore;
using RaccoonWarehouse.Core.Common;
using RaccoonWarehouse.Core.Modules;
using RaccoonWarehouse.Core.Permissions;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Domain.Employees;
using RaccoonWarehouse.Domain.Employees.DTOs;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Application.Service.Modules;

namespace RaccoonWarehouse.Application.Service.Employees;

public interface IShiftService
{
    Task<IReadOnlyList<ShiftTemplateListItemDto>> GetTemplatesAsync(CancellationToken cancellationToken = default);
    Task<Result<int>> SaveTemplateAsync(ShiftTemplateEditDto model, CancellationToken cancellationToken = default);
    Task<Result> DeactivateTemplateAsync(int id, CancellationToken cancellationToken = default);
    Task<Result<int>> SaveAssignmentAsync(EmployeeShiftAssignmentEditDto model, CancellationToken cancellationToken = default);
    Task<Result> DeactivateAssignmentAsync(int id, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<RosterRowDto>> GetRosterAsync(DateTime weekStart, CancellationToken cancellationToken = default);
    Task<Result> SetRosterCellAsync(int employeeId, DateTime date, int? shiftTemplateId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ShiftEmployeeDto>> GetTemplateEmployeesAsync(int shiftTemplateId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<EmployeeLookupDto>> GetActiveEmployeesAsync(CancellationToken cancellationToken = default);
    Task<Result> SetEmployeeTemplateDaysAsync(int employeeId, int shiftTemplateId, IReadOnlyCollection<DayOfWeek> days, DateTime fromDate, CancellationToken cancellationToken = default);
}

public sealed class ShiftService : IShiftService
{
    private readonly ApplicationDbContext _db;
    private readonly IModuleStateStore _modules;
    private readonly IPermissionService? _permissions;
    public ShiftService(ApplicationDbContext db, IModuleStateStore modules, IPermissionService? permissions = null) { _db = db; _modules = modules; _permissions = permissions; }
    private void RequireEnabled() { if (!_modules.IsEnabled(ModuleStateStore.EmployeesModuleKey)) throw new InvalidOperationException("Employees module is disabled."); }
    private void Require(PermissionLevel level)
    {
        if (_permissions != null
            && !_permissions.HasPermission("Employees.ShiftManagement", level)
            && !_permissions.HasPermission("Shifts", level))
            throw new UnauthorizedAccessException("Shift permission denied.");
    }

    public async Task<IReadOnlyList<ShiftTemplateListItemDto>> GetTemplatesAsync(CancellationToken cancellationToken = default)
    {
        RequireEnabled();
        Require(PermissionLevel.View);
        var today = DateTime.Today;
        return await _db.ShiftTemplates.AsNoTracking().Include(x => x.WorkingDays).OrderBy(x => x.Name)
            .Select(x => new ShiftTemplateListItemDto(x.Id, x.Name, x.StartTime, x.EndTime, x.IsOvernight, x.IsActive, x.WorkingDays.OrderBy(d => d.DayOfWeek).Select(d => d.DayOfWeek).ToList(),
                x.Assignments.Count(a => a.IsActive && (a.EndDate == null || a.EndDate >= today))))
            .ToListAsync(cancellationToken);
    }

    public async Task<Result<int>> SaveTemplateAsync(ShiftTemplateEditDto model, CancellationToken cancellationToken = default)
    {
        RequireEnabled();
        Require(PermissionLevel.Admin);
        if (string.IsNullOrWhiteSpace(model.Name)) return Result<int>.ValidationFail(new List<string> { "Shift name is required." });
        if (!model.IsOvernight && model.EndTime <= model.StartTime) return Result<int>.ValidationFail(new List<string> { "End time must be after start time." });
        var entity = model.Id == 0 ? new ShiftTemplate { CreatedDate = DateTime.Now } : await _db.ShiftTemplates.Include(x => x.WorkingDays).FirstOrDefaultAsync(x => x.Id == model.Id, cancellationToken) ?? throw new InvalidOperationException("Shift was not found.");
        if (model.Id == 0) _db.ShiftTemplates.Add(entity);
        entity.Name = model.Name.Trim(); entity.StartTime = model.StartTime; entity.EndTime = model.EndTime; entity.IsOvernight = model.IsOvernight; entity.IsActive = model.IsActive; entity.UpdatedDate = DateTime.Now;
        if (model.Id != 0) _db.ShiftTemplateWorkingDays.RemoveRange(entity.WorkingDays);
        entity.WorkingDays = model.WorkingDays.Distinct().Select(day => new ShiftTemplateWorkingDay { DayOfWeek = day, CreatedDate = DateTime.Now }).ToList();
        await _db.SaveChangesAsync(cancellationToken); return Result<int>.Ok(entity.Id, "Shift saved.");
    }

    public async Task<Result> DeactivateTemplateAsync(int id, CancellationToken cancellationToken = default) { RequireEnabled(); var entity = await _db.ShiftTemplates.FindAsync(new object[] { id }, cancellationToken); if (entity == null) return Result.Fail("Shift was not found."); entity.IsActive = false; entity.UpdatedDate = DateTime.Now; await _db.SaveChangesAsync(cancellationToken); return Result.Ok("Shift deactivated."); }
    public async Task<Result<int>> SaveAssignmentAsync(EmployeeShiftAssignmentEditDto model, CancellationToken cancellationToken = default) { RequireEnabled(); Require(PermissionLevel.Manage); if (model.EndDate.HasValue && model.EndDate < model.StartDate) return Result<int>.ValidationFail(new List<string> { "Assignment end date cannot be before its start date." }); var e = model.Id == 0 ? new EmployeeShiftAssignment { CreatedDate = DateTime.Now } : await _db.EmployeeShiftAssignments.FindAsync(new object[] { model.Id }, cancellationToken) ?? throw new InvalidOperationException("Assignment was not found."); if (model.Id == 0) _db.EmployeeShiftAssignments.Add(e); e.EmployeeId = model.EmployeeId; e.ShiftTemplateId = model.ShiftTemplateId; e.DayOfWeek = model.DayOfWeek; e.StartDate = model.StartDate; e.EndDate = model.EndDate; e.IsActive = model.IsActive; e.UpdatedDate = DateTime.Now; await _db.SaveChangesAsync(cancellationToken); return Result<int>.Ok(e.Id, "Assignment saved."); }
    public async Task<Result> DeactivateAssignmentAsync(int id, CancellationToken cancellationToken = default) { RequireEnabled(); Require(PermissionLevel.Manage); var e = await _db.EmployeeShiftAssignments.FindAsync(new object[] { id }, cancellationToken); if (e == null) return Result.Fail("Assignment was not found."); e.IsActive = false; e.UpdatedDate = DateTime.Now; await _db.SaveChangesAsync(cancellationToken); return Result.Ok("Assignment deactivated."); }

    // Weekly roster: active employees x 7 days starting at weekStart. Assignments repeat every week,
    // so a cell shows every active assignment for that weekday whose date range covers the date.
    public async Task<IReadOnlyList<RosterRowDto>> GetRosterAsync(DateTime weekStart, CancellationToken cancellationToken = default)
    {
        RequireEnabled();
        Require(PermissionLevel.View);
        var from = weekStart.Date;
        var to = from.AddDays(6);

        var employees = await _db.Employees.AsNoTracking()
            .Where(e => e.Status == EmployeeStatus.Active)
            .OrderBy(e => e.FullName)
            .Select(e => new { e.Id, e.FullName })
            .ToListAsync(cancellationToken);

        var assignments = await _db.EmployeeShiftAssignments.AsNoTracking()
            .Where(a => a.IsActive && a.ShiftTemplate!.IsActive
                && a.StartDate.Date <= to
                && (a.EndDate == null || a.EndDate.Value.Date >= from))
            .Select(a => new
            {
                a.EmployeeId,
                Shift = new EmployeeShiftDto(a.Id, a.ShiftTemplateId, a.ShiftTemplate!.Name, a.DayOfWeek,
                    a.ShiftTemplate.StartTime, a.ShiftTemplate.EndTime, a.ShiftTemplate.IsOvernight, a.StartDate, a.EndDate, a.IsActive)
            })
            .ToListAsync(cancellationToken);

        var holidays = await _db.PublicHolidays.AsNoTracking()
            .Where(h => h.IsActive && h.StartDate.Date <= to && h.EndDate.Date >= from)
            .Select(h => new { h.Name, Start = h.StartDate.Date, End = h.EndDate.Date })
            .ToListAsync(cancellationToken);

        return employees.Select(e => new RosterRowDto(e.Id, e.FullName,
            Enumerable.Range(0, 7).Select(offset =>
            {
                var date = from.AddDays(offset);
                var shifts = assignments
                    .Where(a => a.EmployeeId == e.Id
                        && a.Shift.DayOfWeek == date.DayOfWeek
                        && a.Shift.StartDate.Date <= date
                        && (a.Shift.EndDate == null || a.Shift.EndDate.Value.Date >= date))
                    .Select(a => a.Shift)
                    .OrderBy(a => a.StartTime)
                    .ToList();
                var holiday = holidays.FirstOrDefault(h => h.Start <= date && h.End >= date)?.Name;
                return new RosterCellDto(date, shifts, holiday);
            }).ToList())).ToList();
    }

    // Changes the employee's weekly pattern for that weekday FROM this date onward; past weeks keep their shift.
    // shiftTemplateId null = rest day.
    public async Task<Result> SetRosterCellAsync(int employeeId, DateTime date, int? shiftTemplateId, CancellationToken cancellationToken = default)
    {
        RequireEnabled();
        Require(PermissionLevel.Manage);
        var day = date.Date;
        var now = DateTime.Now;

        if (shiftTemplateId is int templateId
            && !await _db.ShiftTemplates.AnyAsync(t => t.Id == templateId && t.IsActive, cancellationToken))
            return Result.Fail("Shift was not found or is inactive.");

        var current = await _db.EmployeeShiftAssignments
            .Where(a => a.EmployeeId == employeeId && a.IsActive && a.DayOfWeek == day.DayOfWeek
                && (a.EndDate == null || a.EndDate.Value.Date >= day))
            .ToListAsync(cancellationToken);
        foreach (var assignment in current)
        {
            if (assignment.StartDate.Date >= day)
                assignment.IsActive = false;          // never applied before this date: drop it
            else
                assignment.EndDate = day.AddDays(-1); // keep the history up to the day before
            assignment.UpdatedDate = now;
        }

        if (shiftTemplateId is int newTemplateId)
        {
            _db.EmployeeShiftAssignments.Add(new EmployeeShiftAssignment
            {
                EmployeeId = employeeId,
                ShiftTemplateId = newTemplateId,
                DayOfWeek = day.DayOfWeek,
                StartDate = day,
                EndDate = null,
                IsActive = true,
                CreatedDate = now,
                UpdatedDate = now
            });
        }

        await _db.SaveChangesAsync(cancellationToken);
        return Result.Ok("Roster updated.");
    }

    // Employees who work this shift now or from a later date, with their weekdays.
    public async Task<IReadOnlyList<ShiftEmployeeDto>> GetTemplateEmployeesAsync(int shiftTemplateId, CancellationToken cancellationToken = default)
    {
        RequireEnabled();
        Require(PermissionLevel.View);
        var today = DateTime.Today;
        var rows = await _db.EmployeeShiftAssignments.AsNoTracking()
            .Where(a => a.IsActive && a.ShiftTemplateId == shiftTemplateId
                && (a.EndDate == null || a.EndDate.Value.Date >= today))
            .Select(a => new { a.EmployeeId, Name = a.Employee!.FullName, a.DayOfWeek })
            .ToListAsync(cancellationToken);

        return rows
            .GroupBy(r => new { r.EmployeeId, r.Name })
            .OrderBy(g => g.Key.Name)
            .Select(g => new ShiftEmployeeDto(g.Key.EmployeeId, g.Key.Name, g.Select(r => r.DayOfWeek).Distinct().ToList()))
            .ToList();
    }

    public async Task<IReadOnlyList<EmployeeLookupDto>> GetActiveEmployeesAsync(CancellationToken cancellationToken = default)
    {
        RequireEnabled();
        Require(PermissionLevel.View);
        return await _db.Employees.AsNoTracking()
            .Where(e => e.Status == EmployeeStatus.Active)
            .OrderBy(e => e.FullName)
            .Select(e => new EmployeeLookupDto(e.Id, e.FullName))
            .ToListAsync(cancellationToken);
    }

    // Sets which weekdays the employee works THIS shift, from fromDate onward (same rule as the roster):
    // a chosen day replaces whatever shift was on that weekday; a day taken off this shift becomes a rest day;
    // weekdays on other shifts that were not chosen stay as they are. An empty list removes the employee from the shift.
    public async Task<Result> SetEmployeeTemplateDaysAsync(int employeeId, int shiftTemplateId, IReadOnlyCollection<DayOfWeek> days, DateTime fromDate, CancellationToken cancellationToken = default)
    {
        RequireEnabled();
        Require(PermissionLevel.Manage);
        var from = fromDate.Date;
        var now = DateTime.Now;

        if (!await _db.ShiftTemplates.AnyAsync(t => t.Id == shiftTemplateId && t.IsActive, cancellationToken))
            return Result.Fail("\u0627\u0644\u0648\u0631\u062f\u064a\u0629 \u063a\u064a\u0631 \u0645\u0648\u062c\u0648\u062f\u0629 \u0623\u0648 \u0645\u0648\u0642\u0648\u0641\u0629. / Shift was not found or is inactive.");
        if (!await _db.Employees.AnyAsync(e => e.Id == employeeId, cancellationToken))
            return Result.Fail("\u0627\u0644\u0645\u0648\u0638\u0641 \u063a\u064a\u0631 \u0645\u0648\u062c\u0648\u062f. / Employee was not found.");

        var wanted = days.ToHashSet();
        var open = await _db.EmployeeShiftAssignments
            .Where(a => a.EmployeeId == employeeId && a.IsActive
                && (a.EndDate == null || a.EndDate.Value.Date >= from))
            .ToListAsync(cancellationToken);

        for (var offset = 0; offset < 7; offset++)
        {
            var date = from.AddDays(offset);
            var weekday = date.DayOfWeek;
            // Assignments of that weekday still running on/after its first date in the new period.
            var current = open.Where(a => a.DayOfWeek == weekday && (a.EndDate == null || a.EndDate.Value.Date >= date)).ToList();
            var onThisShift = current.Any(a => a.ShiftTemplateId == shiftTemplateId);

            if (wanted.Contains(weekday))
            {
                // Already exactly this shift, open ended and already started: nothing to do.
                if (current.Count == 1 && current[0].ShiftTemplateId == shiftTemplateId
                    && current[0].EndDate == null && current[0].StartDate.Date <= date)
                    continue;
            }
            else if (!onThisShift)
            {
                continue; // not chosen and not on this shift: leave the day alone
            }

            foreach (var assignment in current)
            {
                if (assignment.StartDate.Date >= date)
                    assignment.IsActive = false;           // never applied before this date: drop it
                else
                    assignment.EndDate = date.AddDays(-1); // keep the history up to the day before
                assignment.UpdatedDate = now;
            }

            if (wanted.Contains(weekday))
            {
                _db.EmployeeShiftAssignments.Add(new EmployeeShiftAssignment
                {
                    EmployeeId = employeeId,
                    ShiftTemplateId = shiftTemplateId,
                    DayOfWeek = weekday,
                    StartDate = date,
                    EndDate = null,
                    IsActive = true,
                    CreatedDate = now,
                    UpdatedDate = now
                });
            }
        }

        await _db.SaveChangesAsync(cancellationToken);
        return Result.Ok("Shift employees updated.");
    }
}
