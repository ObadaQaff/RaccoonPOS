using RaccoonWarehouse.Domain.Enums;

namespace RaccoonWarehouse.Domain.Notifications
{
    public class AppNotificationDto
    {
        public string Title { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
        public string? Category { get; set; }
        public NotificationSeverity Severity { get; set; } = NotificationSeverity.Info;
        public int? RecipientUserId { get; set; }
        public UserRole? RecipientRole { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.Now;

        /// <summary>When set, the notification stays until the user clicks it (runs this) or closes it.</summary>
        public Action? OnClick { get; set; }

        /// <summary>Closes after the chosen time even with <see cref="OnClick"/>, because it can still be found elsewhere.</summary>
        public bool AutoClose { get; set; }
    }
}
