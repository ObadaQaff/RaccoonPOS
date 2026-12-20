using RaccoonWarehouse.Domain.Enums;

namespace RaccoonWarehouse.Application.Service.Users;

/// <summary>Shell selection only. Feature authorization remains in permission services.</summary>
public static class WorkspaceAccessPolicy
{
    public static bool UsesManagementWorkspace(UserRole? role) =>
        role is UserRole.Admin or UserRole.Manager or UserRole.HR;
}
