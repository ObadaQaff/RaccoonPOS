using RaccoonWarehouse.Core.Permissions;
using RaccoonWarehouse.Domain.Enums;

namespace RaccoonWarehouse.Application.Service.Permissions;

public static class PermissionGuard
{
    public const string DeniedMessage = "ليس لديك صلاحية لتنفيذ هذه العملية. / You do not have permission to perform this operation.";

    // A null service means the caller runs outside the app's permission system (unit tests, tools).
    public static bool Allows(IPermissionService? permissions, string areaKey, params PermissionOperation[] anyOf)
        => permissions == null || anyOf.Any(operation => permissions.Can(areaKey, operation));
}
