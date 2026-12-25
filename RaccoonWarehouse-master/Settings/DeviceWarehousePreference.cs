using RaccoonWarehouse.Data;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace RaccoonWarehouse.Settings
{
    /// <summary>The warehouse this computer works from, one per database profile, kept in a local JSON file (no database change).</summary>
    public static class DeviceWarehousePreference
    {
        private static readonly string FilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RaccoonWarehouse", "device-warehouse.json");

        public static int? Get()
        {
            return Load().TryGetValue(DatabaseConnectionStringProvider.GetActiveProfile(), out var id) && id > 0
                ? id
                : null;
        }

        /// <summary>Null removes the choice. False when the file could not be written.</summary>
        public static bool Set(int? warehouseId)
        {
            var all = Load();
            var profile = DatabaseConnectionStringProvider.GetActiveProfile();
            if (warehouseId is > 0)
                all[profile] = warehouseId.Value;
            else
                all.Remove(profile);

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                File.WriteAllText(FilePath, JsonSerializer.Serialize(all));
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        private static Dictionary<string, int> Load()
        {
            try
            {
                if (File.Exists(FilePath)
                    && JsonSerializer.Deserialize<Dictionary<string, int>>(File.ReadAllText(FilePath)) is { } saved)
                    return new Dictionary<string, int>(saved, StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception)
            {
                // A damaged file starts fresh.
            }

            return new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        }
    }
}
