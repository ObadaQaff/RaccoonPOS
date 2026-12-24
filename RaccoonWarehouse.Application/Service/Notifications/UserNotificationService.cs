using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Core.Permissions;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.Notifications;

namespace RaccoonWarehouse.Application.Service.Notifications
{
    /// <summary>The current user's stored notifications (dbo.UserNotifications). A system the user cannot open is left out.</summary>
    public interface IUserNotificationService
    {
        bool CanFollow { get; }

        /// <summary>The newest 100 unread ones.</summary>
        Task<IReadOnlyList<UserNotification>> GetUnreadAsync(CancellationToken cancellationToken = default);

        /// <summary>Those of one record, or all of them when <paramref name="category"/> is null.</summary>
        Task MarkReadAsync(string? category = null, int? entityId = null, CancellationToken cancellationToken = default);

        /// <summary>A notification the current user gets from this program, once per event key. It replaces the unread ones of the same record. Never throws.</summary>
        Task AddOwnAsync(string category, string message, string title, int entityId, string eventKey, bool isRead = false,
            CancellationToken cancellationToken = default);
    }

    public sealed class UserNotificationService(IServiceScopeFactory scopes, IUserSession session, IPermissionService permissions) : IUserNotificationService
    {
        // The permission area that opens the records of each system.
        private static readonly IReadOnlyDictionary<string, string> Areas = new Dictionary<string, string>
        {
            [NotificationCategories.Goals] = "GoalsTasks.Goals",
            [NotificationCategories.PurchaseRequests] = "Purchasing.PurchaseRequests",
            [NotificationCategories.PurchaseOrders] = "Purchasing.PurchaseOrders",
            [NotificationCategories.Checks] = "Accounting.FinancialTransactions"
        };

        private List<string> Followed() => session.IsLoggedIn
            ? Areas.Where(x => permissions.HasPermission(x.Value, PermissionLevel.View)).Select(x => x.Key).ToList()
            : new List<string>();

        public bool CanFollow => Followed().Count > 0;

        public async Task<IReadOnlyList<UserNotification>> GetUnreadAsync(CancellationToken cancellationToken = default)
        {
            var categories = Followed();
            if (categories.Count == 0 || session.CurrentUserId is not int userId)
                return Array.Empty<UserNotification>();

            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            return await db.Set<UserNotification>().AsNoTracking()
                .Where(x => x.RecipientUserId == userId && !x.IsRead && categories.Contains(x.Category))
                .OrderByDescending(x => x.Id).Take(100).ToListAsync(cancellationToken);
        }

        public async Task MarkReadAsync(string? category = null, int? entityId = null, CancellationToken cancellationToken = default)
        {
            if (session.CurrentUserId is not int userId)
                return;

            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var notices = await db.Set<UserNotification>()
                .Where(x => x.RecipientUserId == userId && !x.IsRead
                    && (category == null || x.Category == category) && (entityId == null || x.EntityId == entityId))
                .ToListAsync(cancellationToken);
            foreach (var notice in notices)
            {
                notice.IsRead = true;
                notice.UpdatedDate = DateTime.UtcNow;
            }
            await db.SaveChangesAsync(cancellationToken);
        }

        public async Task AddOwnAsync(string category, string message, string title, int entityId, string eventKey, bool isRead = false,
            CancellationToken cancellationToken = default)
        {
            if (session.CurrentUserId is not int userId)
                return;

            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var known = await db.Set<UserNotification>()
                    .Where(x => x.RecipientUserId == userId && (x.EventKey == eventKey || (x.Category == category && x.EntityId == entityId && !x.IsRead)))
                    .ToListAsync(cancellationToken);
                if (known.Any(x => x.EventKey == eventKey))
                    return;

                var now = DateTime.UtcNow;
                foreach (var old in known)
                {
                    old.IsRead = true;
                    old.UpdatedDate = now;
                }
                db.Set<UserNotification>().Add(new UserNotification
                {
                    RecipientUserId = userId, Category = category, Message = message, Title = title.Length > 200 ? title[..200] : title,
                    EntityId = entityId, EventKey = eventKey, IsRead = isRead, CreatedDate = now, UpdatedDate = now
                });
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                System.Diagnostics.Trace.TraceWarning($"Notification was not stored: {ex.Message}");
            }
        }
    }
}
