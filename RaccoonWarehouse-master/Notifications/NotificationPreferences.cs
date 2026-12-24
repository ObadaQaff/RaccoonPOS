using System.IO;
using System.Text.Json;

namespace RaccoonWarehouse.Notifications
{
    /// <summary>Notification sound and display settings of this computer, kept in a local JSON file (no database change).</summary>
    public sealed record NotificationPreferences
    {
        public const string WindowsSound = "windows";

        private static readonly string FilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RaccoonWarehouse", "notification-settings.json");

        public bool SoundOn { get; init; } = true;

        /// <summary>A file name in Assets/Sounds without its extension, or <see cref="WindowsSound"/>.</summary>
        public string Sound { get; init; } = "notification";

        /// <summary>Percent of the full sound level.</summary>
        public int Volume { get; init; } = 100;

        /// <summary>How long a notification stays; 0 = until it is closed.</summary>
        public int Seconds { get; init; } = 4;

        public bool ShowOnLeft { get; init; }

        /// <summary>Pop-ups for goals and tasks. The bell shows them either way.</summary>
        public bool TaskAlerts { get; init; } = true;

        /// <summary>Pop-ups for purchasing documents and bounced checks. The bell shows them either way.</summary>
        public bool DocumentAlerts { get; init; } = true;

        /// <summary>Unread tasks and today's check reminder pop up again at every sign-in; otherwise each one pops up once.</summary>
        public bool RepeatOnSignIn { get; init; } = true;

        public static NotificationPreferences Current { get; private set; } = Load();

        /// <summary>Applies the settings now; false when they could not be written for the next start.</summary>
        public static bool Save(NotificationPreferences preferences)
        {
            Current = preferences;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                File.WriteAllText(FilePath, JsonSerializer.Serialize(preferences));
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                System.Diagnostics.Trace.TraceWarning($"Notification settings were not saved: {ex.Message}");
                return false;
            }
        }

        private static NotificationPreferences Load()
        {
            try
            {
                if (File.Exists(FilePath) && JsonSerializer.Deserialize<NotificationPreferences>(File.ReadAllText(FilePath)) is { } saved)
                    return saved;
            }
            catch (Exception)
            {
                // A damaged file starts fresh.
            }

            return new NotificationPreferences();
        }
    }
}
