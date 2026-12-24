using RaccoonWarehouse.Domain.Base;

namespace RaccoonWarehouse.Domain.Notifications
{
    /// <summary>One stored notification of one user, from any system except tasks. Dates are UTC.</summary>
    public sealed class UserNotification : BaseEntity
    {
        public int RecipientUserId { get; set; }

        /// <summary>The system that sent it, see <see cref="NotificationCategories"/>.</summary>
        public string Category { get; set; } = "";

        /// <summary>A key the application translates.</summary>
        public string Message { get; set; } = "";
        public string Title { get; set; } = "";
        public int EntityId { get; set; }

        /// <summary>The same event is never stored twice for the same user.</summary>
        public string EventKey { get; set; } = "";
        public bool IsRead { get; set; }
    }

    public static class NotificationCategories
    {
        public const string Goals = "Goals";
        public const string PurchaseRequests = "PurchaseRequests";
        public const string PurchaseOrders = "PurchaseOrders";
        public const string Checks = "Checks";
    }
}
