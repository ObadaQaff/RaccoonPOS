using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RaccoonWarehouse.Application.Service.Modules;
using RaccoonWarehouse.Core.Audit;
using RaccoonWarehouse.Core.Common;
using RaccoonWarehouse.Core.Modules;
using RaccoonWarehouse.Core.Permissions;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.Permissions;
using RaccoonWarehouse.Domain.Users;
using RaccoonWarehouse.Application.Service.Users;

namespace RaccoonWarehouse.Application.Service.Permissions;

public sealed class PermissionService : IPermissionService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IModuleStateStore _modules;
    private readonly object _gate = new();
    private IReadOnlyDictionary<string, PermissionLevel> _snapshot = new Dictionary<string, PermissionLevel>(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyDictionary<string, bool> _operationSnapshot = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyDictionary<string, int> _limitSnapshot = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

    private sealed record LimitRow(int GroupId, string AreaKey, string LimitKey, int Value);

    public PermissionService(IServiceScopeFactory scopeFactory, IModuleStateStore modules)
    {
        _scopeFactory = scopeFactory;
        _modules = modules;
    }

    public PermissionLevel GetLevel(string areaKey)
    {
        if (!PermissionAreaRegistry.IsKnown(areaKey)) return PermissionLevel.None;
        var module = PermissionAreaRegistry.Find(areaKey);
        if (module?.ModuleBound == true && !_modules.IsEnabled(module.ModuleKey!)) return PermissionLevel.None;
        PermissionLevel level;
        var hasExplicitLevel = false;
        lock (_gate)
        {
            hasExplicitLevel = _snapshot.TryGetValue(areaKey, out var ownLevel);
            level = hasExplicitLevel ? ownLevel : PermissionLevel.None;
            // Legacy category keys remain a read-only compatibility fallback until the manual migration runs.
            if (level == PermissionLevel.None && module?.ParentKey == null && PermissionAreaRegistry.Find(areaKey)?.IsLegacy != true)
            {
                var legacyKey = LegacyCategoryKey(areaKey);
                if (legacyKey != null && _snapshot.TryGetValue(legacyKey, out var legacyLevel)) level = legacyLevel;
            }
        }

        // New child permissions inherit the parent area when no explicit row
        // exists. This keeps existing permission groups working while still
        // allowing administrators to add an explicit None/View/Manage level
        // for an individual POS feature.
        if (module?.ParentKey is string parentKey)
        {
            if (string.Equals(parentKey, "GoalsTasks", StringComparison.OrdinalIgnoreCase))
            {
                // GoalsTasks.View only opens the module. Its three child areas
                // must be granted independently; missing rows mean no access.
                if (GetLevel(parentKey) == PermissionLevel.None) return PermissionLevel.None;
            }
            else if (!hasExplicitLevel)
                level = GetLevel(parentKey);
            else if (GetLevel(parentKey) == PermissionLevel.None)
                return PermissionLevel.None;
        }

        return level;
    }

    public bool HasPermission(string areaKey, PermissionLevel minimumLevel) => GetLevel(areaKey) >= minimumLevel;

    public bool Can(string areaKey, PermissionOperation operation)
    {
        var area = PermissionAreaRegistry.Find(areaKey);
        if (area == null) return false;
        if (area.ModuleBound && !_modules.IsEnabled(area.ModuleKey!)) return false;
        lock (_gate)
        {
            if (_operationSnapshot.TryGetValue(OperationKey(areaKey, operation), out var granted)) return granted;
        }
        return PermissionOperationRegistry.IsImpliedBy(GetLevel(areaKey), operation);
    }

    private static string OperationKey(string areaKey, PermissionOperation operation) => $"{areaKey}|{(int)operation}";

    // Loaded once at login with the rest of the permissions; null means no limit.
    public int? GetLimit(string areaKey, string limitKey)
    {
        lock (_gate)
        {
            return _limitSnapshot.TryGetValue(LimitSnapshotKey(areaKey, limitKey), out var value) ? value : null;
        }
    }

    private static string LimitSnapshotKey(string areaKey, string limitKey) => $"{areaKey}|{limitKey}";

    public async Task LoadForUserAsync(int userId, CancellationToken cancellationToken = default)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var rows = await db.PermissionGroupPermissions.AsNoTracking()
            .Where(x => x.PermissionGroup != null && x.PermissionGroup.IsActive && x.PermissionGroup.Users.Any(u => u.UserId == userId))
            .Select(x => new { GroupId = x.PermissionGroup!.Id, x.AreaKey, x.Level })
            .ToListAsync(cancellationToken);

        var operationRows = await db.PermissionGroupOperations.AsNoTracking()
            .Where(x => x.PermissionGroup != null && x.PermissionGroup.IsActive && x.PermissionGroup.Users.Any(u => u.UserId == userId))
            .Select(x => new { GroupId = x.PermissionGroupId, x.AreaKey, x.Operation, x.IsGranted })
            .ToListAsync(cancellationToken);
        var explicitOperations = operationRows.Select(x => (x.AreaKey, x.Operation)).Distinct().ToList();

        // Limits are optional: a database that has not received the PermissionGroupLimits table yet simply has none.
        List<LimitRow> limitRows;
        try
        {
            limitRows = (await db.PermissionGroupLimits.AsNoTracking()
                    .Where(x => x.PermissionGroup != null && x.PermissionGroup.IsActive && x.PermissionGroup.Users.Any(u => u.UserId == userId))
                    .Select(x => new { x.PermissionGroupId, x.AreaKey, x.LimitKey, x.Value })
                    .ToListAsync(cancellationToken))
                .Select(x => new LimitRow(x.PermissionGroupId, x.AreaKey, x.LimitKey, x.Value))
                .ToList();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            limitRows = new List<LimitRow>();
        }
        // Per report: the limit of every group that opens it (null = that group does not limit it).
        var periodLimitsByArea = new Dictionary<string, List<int?>>(StringComparer.OrdinalIgnoreCase);
        var nextOperations = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        var next = rows.GroupBy(x => x.AreaKey, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(x => x.Key, x => x.Max(v => v.Level), StringComparer.OrdinalIgnoreCase);
        var rowsByGroup = rows.ToLookup(x => x.GroupId);
        foreach (var groupId in rows.Select(x => x.GroupId).Concat(operationRows.Select(x => x.GroupId)).Distinct())
        {
            var group = rowsByGroup[groupId];
            var groupLevels = group.GroupBy(x => x.AreaKey, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(x => x.Key, x => x.Last().Level, StringComparer.OrdinalIgnoreCase);
            var resolved = new Dictionary<string, PermissionLevel>(StringComparer.OrdinalIgnoreCase);

            PermissionLevel Resolve(string areaKey)
            {
                if (resolved.TryGetValue(areaKey, out var cached)) return cached;
                var area = PermissionAreaRegistry.Find(areaKey);
                var hasOwn = groupLevels.TryGetValue(areaKey, out var ownLevel);
                PermissionLevel value;
                if (hasOwn)
                {
                    value = area?.ParentKey is string ownParent && Resolve(ownParent) == PermissionLevel.None
                        ? PermissionLevel.None : ownLevel;
                }
                else if (area?.ParentKey is string parentKey)
                {
                    value = parentKey == "GoalsTasks" ? PermissionLevel.None : Resolve(parentKey);
                }
                else if (area?.IsLegacy != true && LegacyCategoryKey(areaKey) is string legacyKey
                    && groupLevels.TryGetValue(legacyKey, out var legacyLevel))
                {
                    value = legacyLevel;
                }
                else
                {
                    value = PermissionLevel.None;
                }

                resolved[areaKey] = value;
                return value;
            }

            foreach (var area in PermissionAreaRegistry.DisplayAreas)
            {
                var value = Resolve(area.Key);
                if (area.ParentKey != null || groupLevels.ContainsKey(area.Key) || value != PermissionLevel.None)
                    next[area.Key] = next.TryGetValue(area.Key, out var current) && current > value ? current : value;
            }

            // Inside one group an explicit row wins over the level; across groups any grant wins.
            var groupOperations = operationRows.Where(x => x.GroupId == groupId)
                .ToDictionary(x => OperationKey(x.AreaKey, x.Operation), x => x.IsGranted, StringComparer.OrdinalIgnoreCase);
            foreach (var (areaKey, operation) in explicitOperations)
            {
                var key = OperationKey(areaKey, operation);
                var granted = groupOperations.TryGetValue(key, out var own)
                    ? own
                    : PermissionOperationRegistry.IsImpliedBy(Resolve(areaKey), operation);
                nextOperations[key] = granted || (nextOperations.TryGetValue(key, out var existing) && existing);
            }

            foreach (var areaKey in PermissionLimitRegistry.PeriodAreas)
            {
                if (Resolve(areaKey) == PermissionLevel.None) continue;
                var own = limitRows
                    .Where(x => x.GroupId == groupId
                        && string.Equals(x.AreaKey, areaKey, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(x.LimitKey, PermissionLimitRegistry.ReportMaxDays, StringComparison.Ordinal))
                    .Select(x => (int?)x.Value)
                    .FirstOrDefault();
                if (!periodLimitsByArea.TryGetValue(areaKey, out var values))
                    periodLimitsByArea[areaKey] = values = new List<int?>();
                values.Add(own);
            }
        }

        // Across groups the widest access wins: one unlimited group removes the limit.
        var nextLimits = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var (areaKey, values) in periodLimitsByArea)
        {
            if (values.Count > 0 && values.All(x => x.HasValue))
                nextLimits[LimitSnapshotKey(areaKey, PermissionLimitRegistry.ReportMaxDays)] = values.Max(x => x!.Value);
        }
        lock (_gate) { _snapshot = next; _operationSnapshot = nextOperations; _limitSnapshot = nextLimits; }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _snapshot = new Dictionary<string, PermissionLevel>(StringComparer.OrdinalIgnoreCase);
            _operationSnapshot = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            _limitSnapshot = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private static string? LegacyCategoryKey(string areaKey) => areaKey switch
    {
        "Sales" => "POS",
        "Inventory" => "Inventory",
        "Purchasing" => "Purchasing",
        "Accounting" => "Accounting",
        "Customers" => "Customers",
        "Employees" => "Employees",
        "HR" => "HR",
        "Users" => "Users",
        "Settings" => "Settings",
        _ => null
    };
}

public sealed class PermissionManagementService : IPermissionManagementService
{
    private readonly ApplicationDbContext _db;
    private readonly IPermissionService _permissions;
    private readonly IUserSession _session;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IModuleStateStore _modules;
    private readonly IAuditLogService? _audit;

    public PermissionManagementService(ApplicationDbContext db, IPermissionService permissions, IUserSession session, IServiceScopeFactory scopeFactory, IModuleStateStore modules, IAuditLogService? audit = null)
    {
        _db = db; _permissions = permissions; _session = session; _scopeFactory = scopeFactory; _modules = modules; _audit = audit;
    }

    private void RequireAdmin()
    {
        var hasPermissionManagementAccess =
            _permissions.HasPermission("Settings.PermissionManagement", PermissionLevel.Admin)
            || _permissions.HasPermission("Permissions", PermissionLevel.Admin);

        if (!hasPermissionManagementAccess)
            throw new UnauthorizedAccessException("Permission administration requires Admin access.");
    }

    public async Task<IReadOnlyList<PermissionGroupRowDto>> GetGroupsAsync(CancellationToken cancellationToken = default)
    {
        RequireAdmin();
        return await _db.PermissionGroups.AsNoTracking().OrderBy(x => x.Name)
            .Select(x => new PermissionGroupRowDto(x.Id, x.Name, x.Description, x.IsActive, x.IsProtectedAdministrator, x.Users.Count, x.Permissions.Count))
            .ToListAsync(cancellationToken);
    }

    public async Task<PermissionGroupEditDto?> GetGroupAsync(int id, CancellationToken cancellationToken = default)
    {
        RequireAdmin();
        var group = await _db.PermissionGroups.AsNoTracking().Include(x => x.Permissions).Include(x => x.Operations).Include(x => x.Limits).Include(x => x.Users).SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        return group == null ? null : new PermissionGroupEditDto
        {
            Id = group.Id,
            Name = group.Name,
            Description = group.Description,
            IsActive = group.IsActive,
            IsProtectedAdministrator = group.IsProtectedAdministrator,
            Permissions = group.Permissions.Select(x => new PermissionValue(x.AreaKey, x.Level)).ToList(),
            Operations = group.Operations.Select(x => new PermissionOperationValue(x.AreaKey, x.Operation, x.IsGranted)).ToList(),
            Limits = group.Limits.Select(x => new PermissionLimitValue(x.AreaKey, x.LimitKey, x.Value)).ToList(),
            UserIds = group.Users.Select(x => x.UserId).ToList()
        };
    }

    public async Task<IReadOnlyList<PermissionUserDto>> GetUsersAsync(CancellationToken cancellationToken = default)
    {
        RequireAdmin();
        return await _db.Set<User>().AsNoTracking().OrderBy(x => x.Name).Select(x => new PermissionUserDto(x.Id, x.Name, x.PhoneNumber)).ToListAsync(cancellationToken);
    }

    public async Task<UserPermissionSummaryDto?> GetUserAccessAsync(int userId, CancellationToken cancellationToken = default)
    {
        RequireAdmin();
        var user = await _db.Set<User>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == userId, cancellationToken);
        if (user == null) return null;
        var rows = await _db.UserPermissionGroups.AsNoTracking().Where(x => x.UserId == userId && x.PermissionGroup != null && x.PermissionGroup.IsActive).SelectMany(x => x.PermissionGroup!.Permissions.Select(p => new { GroupName = x.PermissionGroup.Name, p.AreaKey, p.Level })).ToListAsync(cancellationToken);
        return new UserPermissionSummaryDto(user.Name, rows.Select(x => x.GroupName).Distinct().OrderBy(x => x).ToList(), rows.GroupBy(x => x.AreaKey, StringComparer.OrdinalIgnoreCase).Select(x => new PermissionValue(x.Key, x.Max(p => p.Level))).OrderBy(x => x.AreaKey).ToList());
    }

    public async Task<UserAccessPreviewDto?> GetUserAccessPreviewAsync(int userId, CancellationToken cancellationToken = default)
    {
        RequireAdmin();
        var user = await _db.Set<User>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == userId, cancellationToken);
        if (user == null) return null;
        var groupNames = await _db.UserPermissionGroups.AsNoTracking()
            .Where(x => x.UserId == userId && x.PermissionGroup != null && x.PermissionGroup.IsActive)
            .Select(x => x.PermissionGroup!.Name)
            .OrderBy(x => x)
            .ToListAsync(cancellationToken);

        // A throwaway evaluator runs the exact login logic for that user without touching the current session.
        var evaluator = new PermissionService(_scopeFactory, _modules);
        await evaluator.LoadForUserAsync(userId, cancellationToken);
        var areas = PermissionAreaRegistry.DisplayAreas
            .Select(area => new UserAccessAreaDto(
                area.Key,
                evaluator.GetLevel(area.Key),
                PermissionOperationRegistry.ApplicableTo(area.Key).Where(operation => evaluator.Can(area.Key, operation)).ToList()))
            .ToList();
        return new UserAccessPreviewDto(user.Name, groupNames, areas);
    }

    public async Task<Result<int>> SaveGroupAsync(PermissionGroupEditDto model, CancellationToken cancellationToken = default)
    {
        RequireAdmin();
        if (string.IsNullOrWhiteSpace(model.Name)) return Result<int>.ValidationFail(new List<string> { "Group name is required." });
        if (model.Permissions.Any(x => !PermissionAreaRegistry.IsKnown(x.AreaKey) || x.Level is < PermissionLevel.None or > PermissionLevel.Admin))
            return Result<int>.ValidationFail(new List<string> { "The permission matrix contains an invalid value." });
        if (model.Operations.Any(x => !PermissionAreaRegistry.IsKnown(x.AreaKey) || !Enum.IsDefined(x.Operation)))
            return Result<int>.ValidationFail(new List<string> { "The permission matrix contains an invalid value." });
        if (model.Limits.Any(x => !PermissionLimitRegistry.IsKnown(x.AreaKey, x.LimitKey) || x.Value < 0))
            return Result<int>.ValidationFail(new List<string> { "The permission matrix contains an invalid value." });
        var levels = model.Permissions
            .GroupBy(x => x.AreaKey, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(x => x.Key, x => x.Last().Level, StringComparer.OrdinalIgnoreCase);
        var missingParents = PermissionAreaRegistry.DisplayAreas
            .Where(x => x.ParentKey != null
                && levels.TryGetValue(x.Key, out var childLevel)
                && childLevel != PermissionLevel.None
                && (!levels.TryGetValue(x.ParentKey, out var parentLevel) || parentLevel == PermissionLevel.None))
            .Select(x => x.ParentKey!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (missingParents.Count > 0)
            return Result<int>.ValidationFail(new List<string> { $"Parent category permission is required: {string.Join(", ", missingParents)}." });

        var group = model.Id == 0 ? new PermissionGroup { CreatedDate = DateTime.Now } : await _db.PermissionGroups.Include(x => x.Permissions).Include(x => x.Operations).Include(x => x.Limits).Include(x => x.Users).SingleOrDefaultAsync(x => x.Id == model.Id, cancellationToken);
        if (group == null) return Result<int>.Fail("Permission group was not found.");
        if (group.IsProtectedAdministrator && !model.IsActive) return Result<int>.Fail("The protected administrator group cannot be deactivated.");
        if (model.Id == 0) _db.PermissionGroups.Add(group);
        group.Name = model.Name.Trim(); group.Description = model.Description; group.IsActive = model.IsActive; group.IsProtectedAdministrator = group.IsProtectedAdministrator || model.IsProtectedAdministrator; group.UpdatedDate = DateTime.Now;
        // The protected administrator group always keeps full access to every area.
        var permissions = group.IsProtectedAdministrator
            ? PermissionAreaRegistry.DisplayAreas.Select(x => new PermissionValue(x.Key, PermissionLevel.Admin)).ToList()
            : model.Permissions.GroupBy(x => x.AreaKey, StringComparer.OrdinalIgnoreCase).Select(x => x.Last()).ToList();
        var operations = group.IsProtectedAdministrator
            ? new List<PermissionOperationValue>()
            : model.Operations.GroupBy(x => (x.AreaKey.ToUpperInvariant(), x.Operation)).Select(x => x.Last()).ToList();
        group.Permissions.Clear();
        foreach (var permission in permissions)
            group.Permissions.Add(new PermissionGroupPermission { AreaKey = permission.AreaKey, Level = permission.Level, CreatedDate = DateTime.Now });
        group.Operations.Clear();
        foreach (var operation in operations)
            group.Operations.Add(new PermissionGroupOperation { AreaKey = operation.AreaKey, Operation = operation.Operation, IsGranted = operation.IsGranted, CreatedDate = DateTime.Now, UpdatedDate = DateTime.Now });
        // The protected administrator group is never limited.
        var limits = group.IsProtectedAdministrator
            ? new List<PermissionLimitValue>()
            : model.Limits.GroupBy(x => (x.AreaKey.ToUpperInvariant(), x.LimitKey)).Select(x => x.Last()).ToList();
        group.Limits.Clear();
        foreach (var limit in limits)
            group.Limits.Add(new PermissionGroupLimit { AreaKey = limit.AreaKey, LimitKey = limit.LimitKey, Value = limit.Value, CreatedDate = DateTime.Now, UpdatedDate = DateTime.Now });
        var previousUserIds = group.Users.Select(x => x.UserId).ToHashSet();
        group.Users.Clear();
        foreach (var userId in model.UserIds.Distinct()) group.Users.Add(new UserPermissionGroup { UserId = userId, CreatedDate = DateTime.Now });
        await _db.SaveChangesAsync(cancellationToken);
        if (_session.CurrentUserId is int currentUserId) await _permissions.LoadForUserAsync(currentUserId, cancellationToken);
        if (_audit != null)
        {
            await _audit.WriteAsync(new AuditEvent(model.Id == 0 ? "PermissionGroup.Create" : "PermissionGroup.Update", EntityType: "PermissionGroup", EntityId: group.Id));
            if (!previousUserIds.SetEquals(model.UserIds))
                await _audit.WriteAsync(new AuditEvent("PermissionGroup.MembersChanged", EntityType: "PermissionGroup", EntityId: group.Id));
        }
        return Result<int>.Ok(group.Id, "Permission group saved.");
    }

    public async Task<Result> DeactivateGroupAsync(int id, CancellationToken cancellationToken = default)
    {
        RequireAdmin();
        var group = await _db.PermissionGroups.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (group == null) return Result.Fail("Permission group was not found.");
        if (group.IsProtectedAdministrator) return Result.Fail("The protected administrator group cannot be deactivated.");
        group.IsActive = false; group.UpdatedDate = DateTime.Now;
        await _db.SaveChangesAsync(cancellationToken);
        if (_audit != null) await _audit.WriteAsync(new AuditEvent("PermissionGroup.Deactivate", EntityType: "PermissionGroup", EntityId: id));
        return Result.Ok("Permission group deactivated.");
    }
}
