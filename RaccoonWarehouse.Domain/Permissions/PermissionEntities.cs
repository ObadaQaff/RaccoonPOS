using RaccoonWarehouse.Domain.Base;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.Users;

namespace RaccoonWarehouse.Domain.Permissions;

public sealed class PermissionGroup : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsProtectedAdministrator { get; set; }
    public ICollection<PermissionGroupPermission> Permissions { get; set; } = new List<PermissionGroupPermission>();
    public ICollection<PermissionGroupOperation> Operations { get; set; } = new List<PermissionGroupOperation>();
    public ICollection<PermissionGroupLimit> Limits { get; set; } = new List<PermissionGroupLimit>();
    public ICollection<UserPermissionGroup> Users { get; set; } = new List<UserPermissionGroup>();
}

public sealed class PermissionGroupOperation : BaseEntity
{
    public int PermissionGroupId { get; set; }
    public PermissionGroup? PermissionGroup { get; set; }
    public string AreaKey { get; set; } = string.Empty;
    public PermissionOperation Operation { get; set; }
    public bool IsGranted { get; set; }
}

// A numeric limit of a group on one area (e.g. LimitKey "ReportMaxDays"). No row means no limit.
public sealed class PermissionGroupLimit : BaseEntity
{
    public int PermissionGroupId { get; set; }
    public PermissionGroup? PermissionGroup { get; set; }
    public string AreaKey { get; set; } = string.Empty;
    public string LimitKey { get; set; } = string.Empty;
    public int Value { get; set; }
}

public sealed class PermissionGroupPermission : BaseEntity
{
    public int PermissionGroupId { get; set; }
    public PermissionGroup? PermissionGroup { get; set; }
    public string AreaKey { get; set; } = string.Empty;
    public PermissionLevel Level { get; set; }
}

public sealed class UserPermissionGroup : BaseEntity
{
    public int UserId { get; set; }
    public User? User { get; set; }
    public int PermissionGroupId { get; set; }
    public PermissionGroup? PermissionGroup { get; set; }
}
