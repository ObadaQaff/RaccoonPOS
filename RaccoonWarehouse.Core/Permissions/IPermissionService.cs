using RaccoonWarehouse.Domain.Enums;

namespace RaccoonWarehouse.Core.Permissions;

public interface IPermissionService
{
    bool HasPermission(string areaKey, PermissionLevel minimumLevel);
    PermissionLevel GetLevel(string areaKey);
    bool Can(string areaKey, PermissionOperation operation);
    /// <summary>A numeric limit for the current user (e.g. report period in days); null means no limit.</summary>
    int? GetLimit(string areaKey, string limitKey) => null;
    Task LoadForUserAsync(int userId, CancellationToken cancellationToken = default);
    void Clear();
}
