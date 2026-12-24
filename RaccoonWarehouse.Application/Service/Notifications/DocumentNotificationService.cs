using System.Diagnostics;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Core.Permissions;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Domain.Checks;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.Notifications;

namespace RaccoonWarehouse.Application.Service.Notifications
{
    /// <summary>
    /// Stores the current user's purchasing and bounced check notifications. They are found from the documents themselves,
    /// so an approval made on the dashboard counts exactly like one made here.
    /// </summary>
    public interface IDocumentNotificationService
    {
        /// <summary>Never throws; the next call tries again.</summary>
        Task SyncAsync(bool includeChecks, CancellationToken cancellationToken = default);
    }

    public sealed class DocumentNotificationService(IServiceScopeFactory scopes, IUserSession session, IPermissionService permissions) : IDocumentNotificationService
    {
        // Older events stay silent, so they do not all arrive on the first day.
        public const int Days = 7;
        public const string RequestSubmitted = "PurchaseRequestSubmitted";
        public const string OrderSubmitted = "PurchaseOrderSubmitted";
        private const string RequestsArea = "Purchasing.PurchaseRequests";
        private const string OrdersArea = "Purchasing.PurchaseOrders";
        private const string ChecksArea = "Accounting.FinancialTransactions";

        private sealed record Notice(string Category, string Message, int EntityId, string Title, string Key);

        public static string BouncedKey(int checkId) => $"check:{checkId}:bounced";
        public static string BouncedTitle(string? number, string? bank, decimal amount)
            => $"{number} · {bank} · {amount.ToString("N3", CultureInfo.InvariantCulture)}";

        // The dashboard server writes the same keys for approvals, rejections and receipts (PosReminderStore): change both.
        private static string Stamp(DateTime? date) => (date ?? default).ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);

        public async Task SyncAsync(bool includeChecks, CancellationToken cancellationToken = default)
        {
            var requests = permissions.HasPermission(RequestsArea, PermissionLevel.View);
            var orders = permissions.HasPermission(OrdersArea, PermissionLevel.View);
            var checks = includeChecks && permissions.HasPermission(ChecksArea, PermissionLevel.View);
            if (session.CurrentUserId is not int userId || !(requests || orders || checks))
                return;

            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var since = DateTime.Today.AddDays(-Days);
                var notices = new List<Notice>();
                var pending = new HashSet<string>();
                if (requests) await AddRequestsAsync(db, userId, since, notices, pending, cancellationToken);
                if (orders)
                {
                    await AddOrdersAsync(db, userId, since, notices, pending, cancellationToken);
                    await AddReceiptsAsync(db, userId, since, notices, cancellationToken);
                }
                if (checks) await AddBouncedChecksAsync(db, since, notices, cancellationToken);
                await StoreAsync(db, userId, notices, pending, cancellationToken);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                // Includes the unique index: another program stored the same notification a moment earlier.
                Trace.TraceWarning($"Document notifications failed: {ex.Message}");
            }
        }

        // Whoever may approve a document and see everybody's documents is told that it waits; not its own sender.
        private bool Approves(string area) => permissions.Can(area, PermissionOperation.Post) && permissions.Can(area, PermissionOperation.ViewAll);

        private async Task AddRequestsAsync(ApplicationDbContext db, int userId, DateTime since, List<Notice> notices, HashSet<string> pending, CancellationToken ct)
        {
            const string category = NotificationCategories.PurchaseRequests;
            if (Approves(RequestsArea))
            {
                var waiting = await db.PurchaseRequests.AsNoTracking()
                    .Where(x => x.Status == PurchaseRequestStatus.Submitted && x.SubmittedBy != userId)
                    .Select(x => new { x.Id, x.RequestNumber, x.RequesterName, Date = x.SubmittedDate ?? x.UpdatedDate }).ToListAsync(ct);
                foreach (var x in waiting)
                {
                    var key = $"pr:{x.Id}:submitted:{Stamp(x.Date)}";
                    pending.Add(key);
                    if (x.Date >= since) notices.Add(new(category, RequestSubmitted, x.Id, Join(x.RequestNumber, x.RequesterName), key));
                }
            }

            var results = await db.PurchaseRequests.AsNoTracking()
                .Where(x => (x.RequesterId == userId || x.SubmittedBy == userId)
                    && ((x.Status == PurchaseRequestStatus.Approved && x.ApprovedDate >= since && x.ApprovedBy != userId)
                        || (x.Status == PurchaseRequestStatus.Rejected && x.RejectedDate >= since && x.RejectedBy != userId)))
                .Select(x => new { x.Id, x.RequestNumber, x.Status, x.ApprovedDate, x.RejectedDate }).ToListAsync(ct);
            foreach (var x in results)
                notices.Add(x.Status == PurchaseRequestStatus.Approved
                    ? new(category, "PurchaseRequestApproved", x.Id, x.RequestNumber, $"pr:{x.Id}:approved:{Stamp(x.ApprovedDate)}")
                    : new(category, "PurchaseRequestRejected", x.Id, x.RequestNumber, $"pr:{x.Id}:rejected:{Stamp(x.RejectedDate)}"));
        }

        private async Task AddOrdersAsync(ApplicationDbContext db, int userId, DateTime since, List<Notice> notices, HashSet<string> pending, CancellationToken ct)
        {
            const string category = NotificationCategories.PurchaseOrders;
            if (Approves(OrdersArea))
            {
                // An order edited while it waits is a new one to look at; its earlier notification is closed.
                var waiting = await db.PurchaseOrders.AsNoTracking()
                    .Where(x => x.Status == PurchaseOrderStatus.Submitted && x.SubmittedBy != userId)
                    .Select(x => new { x.Id, x.OrderNumber, Supplier = x.Supplier != null ? x.Supplier.Name : null, x.UpdatedDate }).ToListAsync(ct);
                foreach (var x in waiting)
                {
                    var key = $"po:{x.Id}:submitted:{Stamp(x.UpdatedDate)}";
                    pending.Add(key);
                    if (x.UpdatedDate >= since) notices.Add(new(category, OrderSubmitted, x.Id, Join(x.OrderNumber, x.Supplier), key));
                }
            }

            // A cancelled order keeps who and when in the Rejected columns.
            var results = await db.PurchaseOrders.AsNoTracking()
                .Where(x => (x.CreatedBy == userId || x.SubmittedBy == userId)
                    && ((x.Status == PurchaseOrderStatus.Approved && x.ApprovedDate >= since && x.ApprovedBy != userId)
                        || ((x.Status == PurchaseOrderStatus.Rejected || x.Status == PurchaseOrderStatus.Cancelled) && x.RejectedDate >= since && x.RejectedBy != userId)))
                .Select(x => new { x.Id, x.OrderNumber, x.Status, x.ApprovedDate, x.RejectedDate }).ToListAsync(ct);
            foreach (var x in results)
                notices.Add(x.Status switch
                {
                    PurchaseOrderStatus.Approved => new(category, "PurchaseOrderApproved", x.Id, x.OrderNumber, $"po:{x.Id}:approved:{Stamp(x.ApprovedDate)}"),
                    PurchaseOrderStatus.Rejected => new(category, "PurchaseOrderRejected", x.Id, x.OrderNumber, $"po:{x.Id}:rejected:{Stamp(x.RejectedDate)}"),
                    _ => new(category, "PurchaseOrderCancelled", x.Id, x.OrderNumber, $"po:{x.Id}:cancelled:{Stamp(x.RejectedDate)}")
                });
        }

        // Whoever made the order is told that its goods arrived, and when part of them was rejected or damaged.
        private static async Task AddReceiptsAsync(ApplicationDbContext db, int userId, DateTime since, List<Notice> notices, CancellationToken ct)
        {
            try
            {
                var receipts = await db.GoodsReceipts.AsNoTracking()
                    .Where(x => x.Status == GoodsReceiptStatus.Accepted && x.CreatedDate >= since && x.ReceivedBy != userId)
                    .Join(db.PurchaseOrders.Where(o => o.CreatedBy == userId || o.SubmittedBy == userId), x => x.PurchaseOrderId, o => o.Id, (x, o) => new
                    {
                        x.Id, x.ReceiptNumber, OrderId = o.Id, o.OrderNumber, Issues = x.Lines.Any(l => l.QuantityRejected > 0 || l.QuantityDamaged > 0)
                    }).ToListAsync(ct);
                foreach (var x in receipts)
                    notices.Add(new(NotificationCategories.PurchaseOrders, x.Issues ? "GoodsReceivedIssues" : "GoodsReceived", x.OrderId,
                        Join(x.ReceiptNumber, x.OrderNumber), $"grn:{x.Id}"));
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                // A database without the goods receipt tables still gets the other notifications.
                Trace.TraceWarning($"Goods receipt notifications failed: {ex.Message}");
            }
        }

        private static async Task AddBouncedChecksAsync(ApplicationDbContext db, DateTime since, List<Notice> notices, CancellationToken ct)
        {
            var bounced = await db.Set<Check>().AsNoTracking().Where(x => x.Status == CheckStatus.Bounced && x.UpdatedDate >= since)
                .Select(x => new { x.Id, x.CheckNumber, x.BankName, x.Amount }).ToListAsync(ct);
            foreach (var x in bounced)
                notices.Add(new(NotificationCategories.Checks, "CheckBounced", x.Id, BouncedTitle(x.CheckNumber, x.BankName, x.Amount), BouncedKey(x.Id)));
        }

        private static async Task StoreAsync(ApplicationDbContext db, int userId, List<Notice> notices, HashSet<string> pending, CancellationToken ct)
        {
            var keys = notices.Select(x => x.Key).ToList();
            var known = await db.Set<UserNotification>()
                .Where(x => x.RecipientUserId == userId
                    && (keys.Contains(x.EventKey) || (!x.IsRead && (x.Message == RequestSubmitted || x.Message == OrderSubmitted))))
                .ToListAsync(ct);
            var now = DateTime.UtcNow;
            // Somebody already handled the document: nothing waits for this user any more.
            foreach (var done in known.Where(x => !x.IsRead && x.Message is RequestSubmitted or OrderSubmitted && !pending.Contains(x.EventKey)))
            {
                done.IsRead = true;
                done.UpdatedDate = now;
            }
            var stored = known.Select(x => x.EventKey).ToHashSet();
            foreach (var notice in notices.Where(x => !stored.Contains(x.Key)))
                db.Set<UserNotification>().Add(new UserNotification
                {
                    RecipientUserId = userId, Category = notice.Category, Message = notice.Message, EntityId = notice.EntityId, EventKey = notice.Key,
                    Title = notice.Title.Length > 200 ? notice.Title[..200] : notice.Title, CreatedDate = now, UpdatedDate = now
                });
            await db.SaveChangesAsync(ct);
        }

        private static string Join(string first, string? second) => string.IsNullOrWhiteSpace(second) ? first : $"{first} · {second}";
    }
}
