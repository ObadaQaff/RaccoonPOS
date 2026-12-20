using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RaccoonWarehouse.Application.Service.Modules;
using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Core.Modules;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Domain.Employees;
using RaccoonWarehouse.Domain.Employees.DTOs;
using RaccoonWarehouse.Domain.Enums;

namespace RaccoonWarehouse.Application.Service.Employees;

public interface IEmployeeWorkspaceService
{
    Task<string?> GetMyBranchAsync(bool english, CancellationToken ct = default);
    Task<EmployeeShiftDto?> GetMyShiftAsync(DateTime localNow, CancellationToken cancellationToken = default);
}

/// <summary>Read-only self-service data, scoped to the authenticated account.</summary>
public sealed class EmployeeWorkspaceService(IServiceScopeFactory scopes, IUserSession session,
    IModuleStateStore modules) : IEmployeeWorkspaceService
{
    public async Task<string?> GetMyBranchAsync(bool english, CancellationToken ct = default)
    {
        if (!session.IsLoggedIn || session.CurrentUserId is not int userId
            || !modules.IsEnabled(ModuleStateStore.EmployeesModuleKey)) return null;

        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.Employees.AsNoTracking()
            .Where(x => x.UserId == userId && x.Status == EmployeeStatus.Active && x.PrimaryBranch != null)
            .Select(x => (english ? x.PrimaryBranch!.EnglishName : x.PrimaryBranch!.ArabicName) ?? x.PrimaryBranch.Name)
            .FirstOrDefaultAsync(ct);
    }

    public async Task<EmployeeShiftDto?> GetMyShiftAsync(DateTime localNow, CancellationToken cancellationToken = default)
    {
        if (!session.IsLoggedIn || session.CurrentUserId is not int userId
            || !modules.IsEnabled(ModuleStateStore.EmployeesModuleKey))
            return null;

        var today = localNow.Date;
        var yesterday = today.AddDays(-1);
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var assignments = await db.Set<EmployeeShiftAssignment>().AsNoTracking()
            .Include(x => x.ShiftTemplate)
            .Where(x => x.Employee != null && x.Employee.UserId == userId
                && x.Employee.Status == EmployeeStatus.Active && x.IsActive
                && x.ShiftTemplate != null && x.ShiftTemplate.IsActive
                && x.StartDate <= today && (x.EndDate == null || x.EndDate >= yesterday)
                && (x.DayOfWeek == today.DayOfWeek || x.DayOfWeek == yesterday.DayOfWeek))
            .ToListAsync(cancellationToken);

        var candidates = assignments.Select(x =>
        {
            var template = x.ShiftTemplate!;
            var date = x.DayOfWeek == today.DayOfWeek ? today : yesterday;
            var start = date + template.StartTime;
            var overnight = template.IsOvernight || template.EndTime <= template.StartTime;
            var end = date.AddDays(overnight ? 1 : 0) + template.EndTime;
            return new { Assignment = x, Date = date, Start = start, End = end, Overnight = overnight,
                Active = localNow >= start && localNow < end };
        })
        .Where(x => x.Assignment.StartDate.Date <= x.Date
            && (x.Assignment.EndDate == null || x.Assignment.EndDate.Value.Date >= x.Date)
            && (x.Date == today || x.Active))
        .OrderByDescending(x => x.Active)
        .ThenBy(x => x.Start)
        .ThenBy(x => x.Assignment.Id)
        .FirstOrDefault();

        if (candidates == null) return null;
        var a = candidates.Assignment;
        var t = a.ShiftTemplate!;
        return new EmployeeShiftDto(a.Id, a.ShiftTemplateId, t.Name, a.DayOfWeek,
            t.StartTime, t.EndTime, candidates.Overnight, a.StartDate, a.EndDate, a.IsActive);
    }
}
