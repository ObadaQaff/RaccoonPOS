namespace RaccoonWarehouse.Domain.Settings
{
    /// <summary>
    /// Warehouse mode of this database and the warehouse this computer works from.
    /// Loaded once after login. With nothing saved: one warehouse, the warehouse fields are hidden,
    /// and new documents take the first active warehouse.
    /// </summary>
    public static class WarehouseProfile
    {
        public const string MultiWarehouseKey = "Inventory.MultiWarehouse";

        /// <summary>True when the business works with more than one warehouse.</summary>
        public static bool MultiWarehouse { get; private set; }

        /// <summary>The warehouse of new documents on this computer; null until loaded or when no active warehouse exists.</summary>
        public static int? CurrentWarehouseId { get; private set; }

        public static string CurrentWarehouseName { get; private set; } = string.Empty;

        public static void Load(bool multiWarehouse, int? currentWarehouseId, string? currentWarehouseName)
        {
            MultiWarehouse = multiWarehouse;
            CurrentWarehouseId = currentWarehouseId;
            CurrentWarehouseName = currentWarehouseName ?? string.Empty;
        }
    }
}
