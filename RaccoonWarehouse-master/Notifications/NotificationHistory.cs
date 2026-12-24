using System.IO;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RaccoonWarehouse.Data;

namespace RaccoonWarehouse.Notifications
{
    /// <summary>What this computer already showed to each user, kept in a local file for when repeating at sign-in is turned off (no database change).</summary>
    internal static class NotificationHistory
    {
        private static readonly string FilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RaccoonWarehouse", "notification-history.json");

        private static readonly Dictionary<string, string> Shown = Load();

        /// <summary>One entry per notification kind, database and user: a test database must not hide the real one's notifications.</summary>
        public static string Key(IServiceProvider services, string kind, int userId)
        {
            using var scope = services.CreateScope();
            var connection = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.GetDbConnection();
            return $"{kind}|{connection.DataSource}|{connection.Database}|{userId}";
        }

        public static string? Get(string key) => Shown.GetValueOrDefault(key);

        public static void Set(string key, string value)
        {
            Shown[key] = value;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                File.WriteAllText(FilePath, JsonSerializer.Serialize(Shown));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                System.Diagnostics.Trace.TraceWarning($"Notification history was not saved: {ex.Message}");
            }
        }

        private static Dictionary<string, string> Load()
        {
            try
            {
                if (File.Exists(FilePath) && JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(FilePath)) is { } saved)
                    return saved;
            }
            catch (Exception)
            {
                // A damaged file starts fresh.
            }

            return new Dictionary<string, string>();
        }
    }
}
