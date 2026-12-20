using RaccoonWarehouse.Core.Permissions;
using RaccoonWarehouse.Domain.Enums;

namespace RaccoonWarehouse
{
    // Maps an account's role to the permission area that controls creating/editing/deleting it.
    internal static class UserPartyPermissions
    {
        public const string CustomersArea = "Customers.CustomerProfiles";
        public const string SuppliersArea = "Purchasing.Suppliers";
        public const string SystemUsersArea = "Users.UserManagement";

        public static string AreaFor(UserRole role) => role switch
        {
            UserRole.Customer or UserRole.Doctor or UserRole.Pharmacy or UserRole.PharmaceuticalWarehouse => CustomersArea,
            UserRole.Supplier => SuppliersArea,
            _ => SystemUsersArea
        };

        public static bool Can(IPermissionService permissions, UserRole role, PermissionOperation operation)
        {
            var area = AreaFor(role);
            // System users stay Admin-only, like the Users.Create / Users.List dashboard actions.
            return area == SystemUsersArea
                ? permissions.HasPermission(area, PermissionLevel.Admin)
                : permissions.Can(area, operation);
        }

        public static void ShowDenied() => System.Windows.MessageBox.Show(
            RaccoonWarehouse.Helpers.Localization.UiText.T("ليس لديك صلاحية لتنفيذ هذه العملية.", "You do not have permission to perform this operation."),
            RaccoonWarehouse.Helpers.Localization.UiText.T("تنبيه", "Notice"),
            System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
    }
}
