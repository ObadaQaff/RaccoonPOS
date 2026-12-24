using Microsoft.EntityFrameworkCore;
using RaccoonWarehouse.Application.Service.Accounting;
using RaccoonWarehouse.Application.Service.Sales;
using RaccoonWarehouse.Application.Service.Settings;
using RaccoonWarehouse.Application.Service.Stocks;
using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Application.Service.Vouchers;
using RaccoonWarehouse.Core.Common;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Domain.Checks.DTOs;
using RaccoonWarehouse.Domain.Delegates;
using RaccoonWarehouse.Domain.Delegates.DTOs;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.InvoiceLines.DTOs;
using RaccoonWarehouse.Domain.Invoices;
using RaccoonWarehouse.Domain.Invoices.DTOs;
using RaccoonWarehouse.Domain.ProductUnits;
using RaccoonWarehouse.Domain.Users;
using RaccoonWarehouse.Domain.Vouchers;
using RaccoonWarehouse.Domain.Vouchers.DTOs;
using DelegateEntity = RaccoonWarehouse.Domain.Delegates.Delegate;

namespace RaccoonWarehouse.Application.Service.Delegates
{
    // ---------- Read models for the POS screens ----------
    public sealed class DelegateOrderRow
    {
        public int Id { get; set; }
        public DateTime CreatedDate { get; set; }
        public int DelegateId { get; set; }
        public string DelegateName { get; set; } = string.Empty;
        public int CustomerId { get; set; }
        public string CustomerName { get; set; } = string.Empty;
        public DelegateOrderMode Mode { get; set; }
        public DelegateOrderStatus Status { get; set; }
        public bool IsCash { get; set; }
        public decimal DiscountPercent { get; set; }
        public decimal EstimatedTotal { get; set; }
        public string? Notes { get; set; }
        public DateTime? RequestedDate { get; set; }
        public int? AssignedDistributorId { get; set; }
        public string? DistributorName { get; set; }
        public int? InvoiceId { get; set; }
        public string? InvoiceNumber { get; set; }
        public string? DecisionNote { get; set; }
        public string? DeliveryNote { get; set; }
        public string ModeText => Mode == DelegateOrderMode.VanSale ? "بيع سيارة" : "طلبية مسبقة";
        public string StatusText => DelegateOperationsText.OrderStatus(Status);
        public string PaymentText => IsCash ? "نقدي" : "آجل";
    }

    public sealed class DelegateDocumentLineRow
    {
        public int ProductId { get; set; }
        public int ProductUnitId { get; set; }
        public string ProductName { get; set; } = string.Empty;
        public string? UnitName { get; set; }
        public decimal Quantity { get; set; }
        public decimal UnitPrice { get; set; }
        public decimal Total => Quantity * UnitPrice;
    }

    public sealed class DelegateCollectionRow
    {
        public int Id { get; set; }
        public DateTime CreatedDate { get; set; }
        public int DelegateId { get; set; }
        public string DelegateName { get; set; } = string.Empty;
        public string CustomerName { get; set; } = string.Empty;
        public decimal Amount { get; set; }
        public DelegateCollectionMethod Method { get; set; }
        public string? CheckNumber { get; set; }
        public string? CheckBank { get; set; }
        public DateTime? CheckDueDate { get; set; }
        public DelegateCollectionStatus Status { get; set; }
        public int? OrderId { get; set; }
        public int? SettlementId { get; set; }
        public string? VoucherNumber { get; set; }
        public string? Notes { get; set; }
        public string MethodText => Method == DelegateCollectionMethod.Check ? $"شيك {CheckNumber}" : "نقدي";
        public string StatusText => Status switch
        {
            DelegateCollectionStatus.Submitted => "بعهدة المندوب",
            DelegateCollectionStatus.Posted => "مرحّل",
            _ => "مرفوض"
        };
    }

    public sealed class DelegateCustodySummary
    {
        public int DelegateId { get; set; }
        public decimal Cash { get; set; }
        public decimal Checks { get; set; }
        public int Count { get; set; }
        public decimal? Limit { get; set; }
        public bool OverLimit => Limit is > 0 && Cash > Limit;
        public string? RepNote { get; set; }
        public DateTime? RepSubmittedAt { get; set; }
    }

    public sealed class DelegateReturnRow
    {
        public int Id { get; set; }
        public DateTime CreatedDate { get; set; }
        public string DelegateName { get; set; } = string.Empty;
        public string CustomerName { get; set; } = string.Empty;
        public string Reason { get; set; } = string.Empty;
        public bool ToVan { get; set; }
        public DelegateReturnStatus Status { get; set; }
        public decimal Total { get; set; }
        public string? ReturnInvoiceNumber { get; set; }
        public string? DecisionNote { get; set; }
        public string StatusText => Status switch
        {
            DelegateReturnStatus.Submitted => "بانتظار القرار",
            DelegateReturnStatus.Approved => "معتمد",
            _ => "مرفوض"
        };
        public string DestinationText => ToVan ? "إلى السيارة" : "إلى المستودع";
    }

    public sealed class DelegateVanStockRow
    {
        public int ProductId { get; set; }
        public int ProductUnitId { get; set; }
        public string ProductName { get; set; } = string.Empty;
        public string? UnitName { get; set; }
        public decimal QuantityPerUnit { get; set; } = 1m;
        public decimal BaseQuantity { get; set; }
        public decimal Quantity => QuantityPerUnit > 0 ? BaseQuantity / QuantityPerUnit : BaseQuantity;
    }

    public sealed class DelegateVanLoadLine
    {
        public int ProductUnitId { get; set; }
        public decimal Quantity { get; set; }   // in the chosen unit; sign is set by the movement type
    }

    public sealed class DelegateBoardRow
    {
        public int DelegateId { get; set; }
        public string DelegateName { get; set; } = string.Empty;
        public string CapabilitiesText { get; set; } = string.Empty;
        public int PlannedVisits { get; set; }
        public int Visits { get; set; }
        public int Orders { get; set; }
        public decimal OrdersTotal { get; set; }
        public decimal Collected { get; set; }
        public decimal CustodyCash { get; set; }
        public decimal? CustodyLimit { get; set; }
        public int PendingDeliveries { get; set; }
        public DateTime? LastActivity { get; set; }
        public string LastActivityText => LastActivity?.ToString("hh:mm tt") ?? "—";
        public bool OverLimit => CustodyLimit is > 0 && CustodyCash > CustodyLimit;
    }

    public static class DelegateOperationsText
    {
        public static string OrderStatus(DelegateOrderStatus status) => status switch
        {
            DelegateOrderStatus.Submitted => "جديدة",
            DelegateOrderStatus.Approved => "معتمدة",
            DelegateOrderStatus.Invoiced => "مفوترة",
            DelegateOrderStatus.Delivered => "تم التسليم",
            DelegateOrderStatus.DeliveryFailed => "تعذر التسليم",
            DelegateOrderStatus.Rejected => "مرفوضة",
            _ => "ملغاة"
        };
    }

    public interface IDelegateOperationsService
    {
        Task<List<DelegateOrderRow>> GetOrdersAsync(DelegateOrderStatus? status, int? delegateId, DateTime? from, DateTime? to);
        Task<List<DelegateDocumentLineRow>> GetOrderLinesAsync(int orderId);
        Task<DelegateOrderRow?> GetOrderAsync(int orderId);
        Task<Result<bool>> ApproveOrderAsync(int orderId, int? distributorId, string? note);
        Task<Result<bool>> RejectOrderAsync(int orderId, string note);
        Task<Result<bool>> AssignDistributorAsync(int orderId, int? distributorId);
        Task<Result<string>> InvoiceOrderAsync(int orderId);
        Task<Result<bool>> SetDeliveryAsync(int orderId, bool delivered, string? note);
        Task<Result<string>> ReverseFailedDeliveryAsync(int orderId);
        Task<int> ProcessAutomaticApprovalsAsync();

        Task<List<DelegateCollectionRow>> GetCollectionsAsync(DelegateCollectionStatus? status, int? delegateId, DateTime? from, DateTime? to);
        Task<DelegateCustodySummary> GetCustodyAsync(int delegateId);
        Task<Result<string>> PostCollectionAsync(int collectionId);
        Task<Result<bool>> RejectCollectionAsync(int collectionId, string note);
        Task<Result<string>> CloseSettlementAsync(int delegateId, decimal countedCash, string? note);

        Task<List<DelegateReturnRow>> GetReturnsAsync(DelegateReturnStatus? status, int? delegateId);
        Task<List<DelegateDocumentLineRow>> GetReturnLinesAsync(int returnId);
        Task<Result<string>> ApproveReturnAsync(int returnId, string? note);
        Task<Result<bool>> RejectReturnAsync(int returnId, string note);

        Task<List<DelegateVanStockRow>> GetVanStockAsync(int vanWarehouseId);
        Task<Result<int>> AddVanMovementAsync(int vanWarehouseId, int? delegateId, DelegateVanMovementType type, IReadOnlyCollection<DelegateVanLoadLine> lines, string? note);

        Task<List<DelegateBoardRow>> GetBoardAsync(DateTime day);
        Task<List<DelegateProductUnitOption>> SearchProductUnitsAsync(string? text);
        Task<List<DelegateVisitReportRow>> GetVisitsReportAsync(int? delegateId, DateTime from, DateTime to);
        Task<List<DelegateSalesReportRow>> GetSalesReportAsync(int? delegateId, DateTime from, DateTime to);
    }

    public sealed class DelegateVisitReportRow
    {
        public DateTime VisitedAt { get; set; }
        public string DelegateName { get; set; } = string.Empty;
        public string CustomerName { get; set; } = string.Empty;
        public DelegateVisitOutcome Outcome { get; set; }
        public string? Notes { get; set; }
        public decimal? Latitude { get; set; }
        public decimal? Longitude { get; set; }
        public string OutcomeText => Outcome switch
        {
            DelegateVisitOutcome.Order => "طلبية",
            DelegateVisitOutcome.Collection => "تحصيل",
            DelegateVisitOutcome.NoOrder => "بدون طلب",
            DelegateVisitOutcome.Closed => "المحل مغلق",
            _ => "أخرى"
        };
        public string LocationText => Latitude.HasValue && Longitude.HasValue ? $"{Latitude:0.#####}, {Longitude:0.#####}" : "—";
    }

    public sealed class DelegateSalesReportRow
    {
        public int InvoiceId { get; set; }
        public DateTime CreatedDate { get; set; }
        public string InvoiceNumber { get; set; } = string.Empty;
        public string DelegateName { get; set; } = string.Empty;
        public string CustomerName { get; set; } = string.Empty;
        public bool IsReturn { get; set; }
        public PaymentType? PaymentType { get; set; }
        public decimal Total { get; set; }
        public string TypeText => IsReturn ? "مرتجع" : "بيع";
        public string PaymentText => PaymentType switch
        {
            RaccoonWarehouse.Domain.Enums.PaymentType.Cash => "نقدي",
            RaccoonWarehouse.Domain.Enums.PaymentType.Credit => "آجل",
            RaccoonWarehouse.Domain.Enums.PaymentType.Check => "شيك",
            null => "—",
            _ => "أخرى"
        };
    }

    public sealed class DelegateProductUnitOption
    {
        public int ProductUnitId { get; set; }
        public string Display { get; set; } = string.Empty;
        public override string ToString() => Display;
    }

    /// <summary>
    /// POS side of the field workflow. Phone requests arrive as Submitted rows; only this service turns them
    /// into invoices (always on account), receipt vouchers, stock movements and van ledger entries.
    /// </summary>
    public sealed class DelegateOperationsService : IDelegateOperationsService
    {
        private static readonly SemaphoreSlim Gate = new(1, 1);
        private readonly ApplicationDbContext _db;
        private readonly ISaleCheckoutService _checkout;
        private readonly IStockService _stock;
        private readonly IVoucherService _vouchers;
        private readonly IDelegateFeatureService _features;
        private readonly IUserSession _session;
        private readonly IUserStatementService _statements;

        public DelegateOperationsService(ApplicationDbContext db, ISaleCheckoutService checkout, IStockService stock,
            IVoucherService vouchers, IDelegateFeatureService features, IUserSession session, IUserStatementService statements)
        {
            _db = db;
            _checkout = checkout;
            _stock = stock;
            _vouchers = vouchers;
            _features = features;
            _session = session;
            _statements = statements;
        }

        private int? UserId => _session.CurrentUserId;

        // =================== Orders ===================
        public async Task<List<DelegateOrderRow>> GetOrdersAsync(DelegateOrderStatus? status, int? delegateId, DateTime? from, DateTime? to)
        {
            var q = _db.DelegateOrders.AsNoTracking().AsQueryable();
            if (status.HasValue) q = q.Where(x => x.Status == status);
            if (delegateId.HasValue) q = q.Where(x => x.DelegateId == delegateId || x.AssignedDistributorId == delegateId);
            if (from.HasValue) q = q.Where(x => x.CreatedDate >= from.Value.Date);
            if (to.HasValue) q = q.Where(x => x.CreatedDate < to.Value.Date.AddDays(1));
            return await OrderRows(q.OrderByDescending(x => x.Id).Take(1000)).ToListAsync();
        }

        public Task<DelegateOrderRow?> GetOrderAsync(int orderId) =>
            OrderRows(_db.DelegateOrders.AsNoTracking().Where(x => x.Id == orderId)).FirstOrDefaultAsync();

        private IQueryable<DelegateOrderRow> OrderRows(IQueryable<DelegateOrder> q) =>
            q.Select(x => new DelegateOrderRow
            {
                Id = x.Id,
                CreatedDate = x.CreatedDate,
                DelegateId = x.DelegateId,
                DelegateName = x.Delegate!.FullName,
                CustomerId = x.CustomerId,
                CustomerName = x.Customer!.Name,
                Mode = x.Mode,
                Status = x.Status,
                IsCash = x.IsCash,
                DiscountPercent = x.DiscountPercent,
                EstimatedTotal = x.EstimatedTotal,
                Notes = x.Notes,
                RequestedDate = x.RequestedDate,
                AssignedDistributorId = x.AssignedDistributorId,
                DistributorName = x.AssignedDistributor != null ? x.AssignedDistributor.FullName : null,
                InvoiceId = x.InvoiceId,
                InvoiceNumber = _db.Set<Invoice>().Where(i => i.Id == x.InvoiceId).Select(i => i.InvoiceNumber).FirstOrDefault(),
                DecisionNote = x.DecisionNote,
                DeliveryNote = x.DeliveryNote
            });

        public Task<List<DelegateDocumentLineRow>> GetOrderLinesAsync(int orderId) =>
            _db.DelegateOrderLines.AsNoTracking().Where(x => x.OrderId == orderId).OrderBy(x => x.Id)
                .Select(x => new DelegateDocumentLineRow
                {
                    ProductId = x.ProductId,
                    ProductUnitId = x.ProductUnitId,
                    ProductName = _db.Set<ProductUnit>().Where(u => u.Id == x.ProductUnitId).Select(u => u.Product!.Name).FirstOrDefault() ?? "",
                    UnitName = _db.Set<ProductUnit>().Where(u => u.Id == x.ProductUnitId).Select(u => u.Unit!.Name).FirstOrDefault(),
                    Quantity = x.Quantity,
                    UnitPrice = x.UnitPrice
                }).ToListAsync();

        public async Task<Result<bool>> ApproveOrderAsync(int orderId, int? distributorId, string? note)
        {
            if (distributorId is int d && !await _db.Set<DelegateEntity>().AnyAsync(x => x.Id == d && x.CanDeliver && x.Status == DelegateStatus.Active))
                return Result<bool>.Fail("الموزع المختار غير نشط أو لا يملك صلاحية التوصيل.");
            var changed = await _db.DelegateOrders
                .Where(x => x.Id == orderId && x.Status == DelegateOrderStatus.Submitted)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, DelegateOrderStatus.Approved)
                    .SetProperty(x => x.AssignedDistributorId, x => distributorId ?? x.AssignedDistributorId)
                    .SetProperty(x => x.DecisionNote, note)
                    .SetProperty(x => x.DecidedByUserId, UserId)
                    .SetProperty(x => x.DecidedAt, DateTime.Now)
                    .SetProperty(x => x.UpdatedDate, DateTime.Now));
            return changed == 1 ? Result<bool>.Ok(true, "تم اعتماد الطلبية.") : Result<bool>.Fail("الطلبية ليست جديدة أو تغيّرت. حدّث القائمة.");
        }

        public async Task<Result<bool>> RejectOrderAsync(int orderId, string note)
        {
            if (string.IsNullOrWhiteSpace(note)) return Result<bool>.Fail("اكتب سبب الرفض.");
            await using var tx = await _db.Database.BeginTransactionAsync();
            var order = await _db.DelegateOrders.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == orderId);
            if (order == null || order.Status is not (DelegateOrderStatus.Submitted or DelegateOrderStatus.Approved))
                return Result<bool>.Fail("لا يمكن رفض طلبية مفوترة أو مغلقة.");
            order.Status = DelegateOrderStatus.Rejected;
            order.DecisionNote = note.Trim();
            order.DecidedByUserId = UserId;
            order.DecidedAt = order.UpdatedDate = DateTime.Now;
            await ReverseVanSaleAsync(order);
            await _db.SaveChangesAsync();
            await tx.CommitAsync();
            return Result<bool>.Ok(true, "تم رفض الطلبية.");
        }

        public async Task<Result<bool>> AssignDistributorAsync(int orderId, int? distributorId)
        {
            if (distributorId is int d && !await _db.Set<DelegateEntity>().AnyAsync(x => x.Id == d && x.CanDeliver && x.Status == DelegateStatus.Active))
                return Result<bool>.Fail("الموزع المختار غير نشط أو لا يملك صلاحية التوصيل.");
            var changed = await _db.DelegateOrders
                .Where(x => x.Id == orderId && x.Status != DelegateOrderStatus.Delivered && x.Status != DelegateOrderStatus.Rejected && x.Status != DelegateOrderStatus.Cancelled)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.AssignedDistributorId, distributorId).SetProperty(x => x.UpdatedDate, DateTime.Now));
            return changed == 1 ? Result<bool>.Ok(true, "تم تعيين الموزع.") : Result<bool>.Fail("لا يمكن تعديل هذه الطلبية.");
        }

        public async Task<Result<string>> InvoiceOrderAsync(int orderId)
        {
            await Gate.WaitAsync();
            try
            {
                // Claim the order first so a second POS computer cannot invoice it twice.
                var claimed = await _db.DelegateOrders
                    .Where(x => x.Id == orderId && x.Status == DelegateOrderStatus.Approved && x.InvoiceId == null)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, DelegateOrderStatus.Invoiced).SetProperty(x => x.UpdatedDate, DateTime.Now));
                if (claimed != 1) return Result<string>.Fail("يجب اعتماد الطلبية قبل إصدار الفاتورة، أو أنها فُوترت مسبقاً.");

                var result = await CreateOrderInvoiceAsync(orderId);
                if (!result.Success)
                    await _db.DelegateOrders.Where(x => x.Id == orderId && x.InvoiceId == null)
                        .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, DelegateOrderStatus.Approved).SetProperty(x => x.UpdatedDate, DateTime.Now));
                return result;
            }
            finally
            {
                Gate.Release();
            }
        }

        private async Task<Result<string>> CreateOrderInvoiceAsync(int orderId)
        {
            _db.ChangeTracker.Clear();
            var order = await _db.DelegateOrders.AsNoTracking().Include(x => x.Lines).FirstAsync(x => x.Id == orderId);
            var delegateEntity = await _db.Set<DelegateEntity>().AsNoTracking().FirstAsync(x => x.Id == order.DelegateId);
            var built = await BuildLinesAsync(order.Lines.Select(l => (l.ProductUnitId, l.Quantity, l.UnitPrice)), isReturn: false);
            if (!built.Success || built.Data == null) return Result<string>.Fail(built.Message);
            var lines = built.Data;

            var gross = lines.Sum(l => l.Quantity * l.UnitPrice);
            var discount = Math.Round(gross * order.DiscountPercent / 100m, 3);
            var number = await NextInvoiceNumberAsync();
            var invoice = new InvoiceWriteDto
            {
                InvoiceNumber = number,
                InvoiceType = InvoiceType.Sale,
                PaymentType = PaymentType.Credit,          // always on account; cash is received through a collection
                CustomerId = order.CustomerId,
                DelegateId = order.DelegateId,
                WarehouseId = order.Mode == DelegateOrderMode.VanSale ? delegateEntity.VanWarehouseId : null,
                Status = InvoiceStatus.Completed,
                IsPOS = false,
                OpenedAt = order.CreatedDate,
                ClosedAt = DateTime.Now,
                DiscountAmount = discount,
                Notes = $"طلبية مندوب رقم {order.Id} — {delegateEntity.FullName}" + (string.IsNullOrWhiteSpace(order.Notes) ? "" : $" | {order.Notes}"),
                InvoiceLines = lines,
                CreatedBy = UserId,
                CreatedDate = DateTime.Now,
                UpdatedDate = DateTime.Now
            };

            var checkout = await _checkout.CompleteAsync(new SaleCheckoutRequest
            {
                Invoice = invoice,
                StockMovementsFactory = invoiceId => lines.Select(l => new StockMovementPostDto
                {
                    ProductId = l.ProductId,
                    ProductUnitId = l.ProductUnitId,
                    Quantity = -l.Quantity,
                    QuantityPerUnitSnapshot = l.QuantityPerUnitSnapshot,
                    BaseQuantity = -l.BaseQuantity,
                    UnitPrice = l.UnitPrice,
                    PurchasePrice = l.UnitCost,
                    SalePrice = l.UnitPrice,
                    ExpiryDate = l.ExpiryDate,
                    TransactionType = TransactionType.Sale,
                    InvoiceId = invoiceId,
                    CustomerId = order.CustomerId,
                    TransactionDate = DateTime.Now,
                    Notes = $"Delegate order #{order.Id}",
                    ReferenceNumber = $"DLG-ORDER-{order.Id}"
                })
            });
            if (!checkout.Success || checkout.Data == null)
                return Result<string>.Fail(checkout.Message ?? "تعذر إنشاء الفاتورة.");

            var invoiceId = checkout.Data.SavedInvoice.Id;
            var total = Math.Abs(checkout.Data.SavedInvoice.TotalAmount);
            _db.ChangeTracker.Clear();
            await _db.DelegateOrders.Where(x => x.Id == orderId).ExecuteUpdateAsync(s => s
                .SetProperty(x => x.InvoiceId, invoiceId)
                .SetProperty(x => x.EstimatedTotal, total)
                .SetProperty(x => x.Status, x => x.Mode == DelegateOrderMode.VanSale ? DelegateOrderStatus.Delivered : DelegateOrderStatus.Invoiced)
                .SetProperty(x => x.DeliveredAt, x => x.Mode == DelegateOrderMode.VanSale ? (DateTime?)DateTime.Now : x.DeliveredAt)
                .SetProperty(x => x.UpdatedDate, DateTime.Now));

            // A cash van sale: the money is already with the delegate, so it enters his custody now.
            if (order.Mode == DelegateOrderMode.VanSale && order.IsCash &&
                !await _db.DelegateCollections.AnyAsync(x => x.OrderId == order.Id))
            {
                _db.DelegateCollections.Add(new DelegateCollection
                {
                    EventId = Guid.NewGuid(),
                    DelegateId = order.DelegateId,
                    CustomerId = order.CustomerId,
                    Amount = total,
                    Method = DelegateCollectionMethod.Cash,
                    OrderId = order.Id,
                    Notes = $"نقدي فاتورة {number}",
                    Status = DelegateCollectionStatus.Submitted,
                    CreatedDate = DateTime.Now,
                    UpdatedDate = DateTime.Now
                });
                await _db.SaveChangesAsync();
            }

            return Result<string>.Ok(number, $"تم إصدار الفاتورة رقم {number}.");
        }

        public async Task<Result<bool>> SetDeliveryAsync(int orderId, bool delivered, string? note)
        {
            if (!delivered && string.IsNullOrWhiteSpace(note)) return Result<bool>.Fail("اكتب سبب تعذر التسليم.");
            var target = delivered ? DelegateOrderStatus.Delivered : DelegateOrderStatus.DeliveryFailed;
            var changed = await _db.DelegateOrders
                .Where(x => x.Id == orderId && (x.Status == DelegateOrderStatus.Invoiced || x.Status == DelegateOrderStatus.Approved || x.Status == DelegateOrderStatus.DeliveryFailed))
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, target)
                    .SetProperty(x => x.DeliveryNote, note)
                    .SetProperty(x => x.DeliveredAt, DateTime.Now)
                    .SetProperty(x => x.UpdatedDate, DateTime.Now));
            return changed == 1 ? Result<bool>.Ok(true, "تم تحديث حالة التسليم.") : Result<bool>.Fail("لا يمكن تحديث تسليم هذه الطلبية.");
        }

        /// <summary>A pre-sale order that could not be delivered: a return invoice cancels the sale and brings the stock back.</summary>
        public async Task<Result<string>> ReverseFailedDeliveryAsync(int orderId)
        {
            var order = await _db.DelegateOrders.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == orderId);
            if (order == null || order.Status != DelegateOrderStatus.DeliveryFailed || order.InvoiceId == null)
                return Result<string>.Fail("العكس متاح فقط لطلبية مفوترة تعذر تسليمها.");
            var discountFactor = 1m - order.DiscountPercent / 100m;
            var result = await CreateReturnInvoiceAsync(order.DelegateId, order.CustomerId,
                order.Lines.Select(l => (l.ProductUnitId, l.Quantity, Math.Round(l.UnitPrice * discountFactor, 3))),
                $"عكس طلبية مندوب رقم {order.Id} (تعذر التسليم)", $"DLG-ORDER-REV-{order.Id}");
            if (!result.Success) return result;
            await _db.DelegateOrders.Where(x => x.Id == orderId).ExecuteUpdateAsync(s => s
                .SetProperty(x => x.Status, DelegateOrderStatus.Cancelled)
                .SetProperty(x => x.DecisionNote, $"عُكست بمرتجع {result.Data}")
                .SetProperty(x => x.UpdatedDate, DateTime.Now));
            return result;
        }

        public async Task<int> ProcessAutomaticApprovalsAsync()
        {
            var settings = await _features.GetSettingsAsync();
            if (!settings.Enabled || settings.OrderApprovalMode != DelegateOrderApprovalMode.AutoWithinLimits) return 0;

            var candidates = await _db.DelegateOrders.AsNoTracking()
                .Where(x => x.Status == DelegateOrderStatus.Submitted)
                .OrderBy(x => x.Id).Take(20)
                .Select(x => new { x.Id, x.Mode, x.IsCash, x.CustomerId, x.EstimatedTotal, x.DiscountPercent, Limit = x.Delegate!.MaxDiscountPercent })
                .ToListAsync();
            var processed = 0;
            foreach (var order in candidates)
            {
                var limit = order.Limit ?? settings.DefaultMaxDiscountPercent;
                if (order.DiscountPercent > limit) continue;           // outside limits: stays for manual review

                // Credit limit: the customer's ledger debt plus what is already approved for him but not invoiced yet.
                // A cash van sale is already paid to the delegate, so it adds no debt.
                if (!(order.Mode == DelegateOrderMode.VanSale && order.IsCash))
                {
                    var pending = await _db.DelegateOrders.AsNoTracking()
                        .Where(x => x.CustomerId == order.CustomerId && x.Id != order.Id && x.Status == DelegateOrderStatus.Approved && x.InvoiceId == null)
                        .SumAsync(x => (decimal?)x.EstimatedTotal) ?? 0m;
                    if (!(await _statements.ValidateCreditLimitAsync(order.CustomerId, order.EstimatedTotal + pending)).Success) continue;
                }
                if (!(await ApproveOrderAsync(order.Id, null, "اعتماد تلقائي ضمن الحدود")).Success) continue;
                if (order.Mode == DelegateOrderMode.VanSale) await InvoiceOrderAsync(order.Id);
                processed++;
            }
            return processed;
        }

        // =================== Collections and custody ===================
        public async Task<List<DelegateCollectionRow>> GetCollectionsAsync(DelegateCollectionStatus? status, int? delegateId, DateTime? from, DateTime? to)
        {
            var q = _db.DelegateCollections.AsNoTracking().AsQueryable();
            if (status.HasValue) q = q.Where(x => x.Status == status);
            if (delegateId.HasValue) q = q.Where(x => x.DelegateId == delegateId);
            if (from.HasValue) q = q.Where(x => x.CreatedDate >= from.Value.Date);
            if (to.HasValue) q = q.Where(x => x.CreatedDate < to.Value.Date.AddDays(1));
            return await q.OrderByDescending(x => x.Id).Take(1000).Select(x => new DelegateCollectionRow
            {
                Id = x.Id,
                CreatedDate = x.CreatedDate,
                DelegateId = x.DelegateId,
                DelegateName = x.Delegate!.FullName,
                CustomerName = x.Customer!.Name,
                Amount = x.Amount,
                Method = x.Method,
                CheckNumber = x.CheckNumber,
                CheckBank = x.CheckBank,
                CheckDueDate = x.CheckDueDate,
                Status = x.Status,
                OrderId = x.OrderId,
                SettlementId = x.SettlementId,
                VoucherNumber = _db.Set<Voucher>().Where(v => v.Id == x.VoucherId).Select(v => v.VoucherNumber).FirstOrDefault(),
                Notes = x.Notes
            }).ToListAsync();
        }

        public async Task<DelegateCustodySummary> GetCustodyAsync(int delegateId)
        {
            var open = _db.DelegateCollections.AsNoTracking().Where(x => x.DelegateId == delegateId && x.Status == DelegateCollectionStatus.Submitted);
            var settings = await _features.GetSettingsAsync();
            var limit = await _db.Set<DelegateEntity>().Where(x => x.Id == delegateId).Select(x => x.CashCustodyLimit).FirstOrDefaultAsync();
            var rep = await _db.DelegateSettlements.AsNoTracking()
                .Where(x => x.DelegateId == delegateId && x.Status == DelegateSettlementStatus.Submitted)
                .OrderByDescending(x => x.Id).Select(x => new { x.RepNote, x.CreatedDate }).FirstOrDefaultAsync();
            return new DelegateCustodySummary
            {
                DelegateId = delegateId,
                Cash = await open.Where(x => x.Method == DelegateCollectionMethod.Cash).SumAsync(x => (decimal?)x.Amount) ?? 0m,
                Checks = await open.Where(x => x.Method == DelegateCollectionMethod.Check).SumAsync(x => (decimal?)x.Amount) ?? 0m,
                Count = await open.CountAsync(),
                Limit = limit ?? (settings.DefaultCashCustodyLimit > 0 ? settings.DefaultCashCustodyLimit : null),
                RepNote = rep?.RepNote,
                RepSubmittedAt = rep?.CreatedDate
            };
        }

        public async Task<Result<string>> PostCollectionAsync(int collectionId)
        {
            var collection = await _db.DelegateCollections.AsNoTracking().FirstOrDefaultAsync(x => x.Id == collectionId);
            if (collection == null || collection.Status != DelegateCollectionStatus.Submitted)
                return Result<string>.Fail("التحصيل ليس بعهدة المندوب أو تم ترحيله مسبقاً.");
            return await PostCollectionCoreAsync(collection, null);
        }

        private async Task<Result<string>> PostCollectionCoreAsync(DelegateCollection collection, int? settlementId)
        {
            var delegateName = await _db.Set<DelegateEntity>().Where(x => x.Id == collection.DelegateId).Select(x => x.FullName).FirstOrDefaultAsync();
            var number = await NextVoucherNumberAsync();
            var dto = new VoucherWriteDto
            {
                VoucherNumber = number,
                VoucherType = VoucherType.Receipt,
                Amount = collection.Amount,
                PaymentType = collection.Method == DelegateCollectionMethod.Check ? PaymentType.Check : PaymentType.Cash,
                CustomerId = collection.CustomerId,
                CasherId = UserId,
                Notes = $"تحصيل المندوب {delegateName} رقم {collection.Id}" + (string.IsNullOrWhiteSpace(collection.Notes) ? "" : $" | {collection.Notes}")
            };
            if (collection.Method == DelegateCollectionMethod.Check)
                dto.Checks = new List<CheckWriteDto>
                {
                    new()
                    {
                        CheckNumber = collection.CheckNumber ?? "",
                        BankName = collection.CheckBank ?? "",
                        DueDate = collection.CheckDueDate ?? DateTime.Today,
                        Amount = collection.Amount,
                        Notes = dto.Notes
                    }
                };

            var created = await _vouchers.CreateAsync(dto);
            if (!created.Success || created.Data == null)
                return Result<string>.Fail(created.Message ?? "تعذر إنشاء سند القبض.");

            _db.ChangeTracker.Clear();
            await _db.DelegateCollections.Where(x => x.Id == collection.Id).ExecuteUpdateAsync(s => s
                .SetProperty(x => x.Status, DelegateCollectionStatus.Posted)
                .SetProperty(x => x.VoucherId, created.Data.Id)
                .SetProperty(x => x.SettlementId, x => settlementId ?? x.SettlementId)
                .SetProperty(x => x.DecidedByUserId, UserId)
                .SetProperty(x => x.DecidedAt, DateTime.Now)
                .SetProperty(x => x.UpdatedDate, DateTime.Now));
            return Result<string>.Ok(number, $"تم إنشاء سند القبض رقم {number}.");
        }

        public async Task<Result<bool>> RejectCollectionAsync(int collectionId, string note)
        {
            if (string.IsNullOrWhiteSpace(note)) return Result<bool>.Fail("اكتب سبب الرفض.");
            var changed = await _db.DelegateCollections
                .Where(x => x.Id == collectionId && x.Status == DelegateCollectionStatus.Submitted)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, DelegateCollectionStatus.Rejected)
                    .SetProperty(x => x.DecisionNote, note.Trim())
                    .SetProperty(x => x.DecidedByUserId, UserId)
                    .SetProperty(x => x.DecidedAt, DateTime.Now)
                    .SetProperty(x => x.UpdatedDate, DateTime.Now));
            return changed == 1 ? Result<bool>.Ok(true, "تم رفض التحصيل.") : Result<bool>.Fail("التحصيل لم يعد بعهدة المندوب.");
        }

        /// <summary>End-of-day: every collection still in the delegate's custody becomes a receipt voucher.</summary>
        public async Task<Result<string>> CloseSettlementAsync(int delegateId, decimal countedCash, string? note)
        {
            if (countedCash < 0) return Result<string>.Fail("المبلغ المستلم لا يمكن أن يكون سالباً.");
            var open = await _db.DelegateCollections.AsNoTracking()
                .Where(x => x.DelegateId == delegateId && x.Status == DelegateCollectionStatus.Submitted)
                .OrderBy(x => x.Id).ToListAsync();
            if (open.Count == 0) return Result<string>.Fail("لا توجد تحصيلات بعهدة المندوب.");

            var expectedCash = open.Where(x => x.Method == DelegateCollectionMethod.Cash).Sum(x => x.Amount);
            var settlement = await _db.DelegateSettlements
                .Where(x => x.DelegateId == delegateId && x.Status == DelegateSettlementStatus.Submitted)
                .OrderByDescending(x => x.Id).FirstOrDefaultAsync();
            if (settlement == null)
            {
                settlement = new DelegateSettlement { DelegateId = delegateId, SettlementDate = DateTime.Today, CreatedDate = DateTime.Now };
                _db.DelegateSettlements.Add(settlement);
            }
            settlement.Status = DelegateSettlementStatus.Closed;
            settlement.ExpectedCash = expectedCash;
            settlement.ExpectedChecks = open.Where(x => x.Method == DelegateCollectionMethod.Check).Sum(x => x.Amount);
            settlement.CountedCash = countedCash;
            settlement.Difference = countedCash - expectedCash;
            settlement.OfficeNote = note;
            settlement.ClosedByUserId = UserId;
            settlement.ClosedAt = settlement.UpdatedDate = DateTime.Now;
            await _db.SaveChangesAsync();
            var settlementId = settlement.Id;

            var posted = 0;
            foreach (var collection in open)
            {
                var r = await PostCollectionCoreAsync(collection, settlementId);
                if (!r.Success)
                    return Result<string>.Fail($"تم ترحيل {posted} من {open.Count} ثم توقف: {r.Message}. أعد الإقفال لإكمال الباقي.");
                posted++;
            }

            var diff = countedCash - expectedCash;
            var diffText = diff == 0 ? "مطابق" : diff > 0 ? $"زيادة {diff:0.###}" : $"عجز {Math.Abs(diff):0.###}";
            return Result<string>.Ok(settlementId.ToString(), $"تم إقفال العهدة وترحيل {posted} تحصيل. النقد: {diffText}.");
        }

        // =================== Returns ===================
        public async Task<List<DelegateReturnRow>> GetReturnsAsync(DelegateReturnStatus? status, int? delegateId)
        {
            var q = _db.DelegateReturns.AsNoTracking().AsQueryable();
            if (status.HasValue) q = q.Where(x => x.Status == status);
            if (delegateId.HasValue) q = q.Where(x => x.DelegateId == delegateId);
            return await q.OrderByDescending(x => x.Id).Take(1000).Select(x => new DelegateReturnRow
            {
                Id = x.Id,
                CreatedDate = x.CreatedDate,
                DelegateName = x.Delegate!.FullName,
                CustomerName = x.Customer!.Name,
                Reason = x.Reason,
                ToVan = x.ToVan,
                Status = x.Status,
                Total = x.Lines.Sum(l => l.Quantity * l.UnitPrice),
                ReturnInvoiceNumber = _db.Set<Invoice>().Where(i => i.Id == x.ReturnInvoiceId).Select(i => i.InvoiceNumber).FirstOrDefault(),
                DecisionNote = x.DecisionNote
            }).ToListAsync();
        }

        public Task<List<DelegateDocumentLineRow>> GetReturnLinesAsync(int returnId) =>
            _db.DelegateReturnLines.AsNoTracking().Where(x => x.ReturnId == returnId).OrderBy(x => x.Id)
                .Select(x => new DelegateDocumentLineRow
                {
                    ProductId = x.ProductId,
                    ProductUnitId = x.ProductUnitId,
                    ProductName = _db.Set<ProductUnit>().Where(u => u.Id == x.ProductUnitId).Select(u => u.Product!.Name).FirstOrDefault() ?? "",
                    UnitName = _db.Set<ProductUnit>().Where(u => u.Id == x.ProductUnitId).Select(u => u.Unit!.Name).FirstOrDefault(),
                    Quantity = x.Quantity,
                    UnitPrice = x.UnitPrice
                }).ToListAsync();

        public async Task<Result<string>> ApproveReturnAsync(int returnId, string? note)
        {
            await Gate.WaitAsync();
            try
            {
                var claimed = await _db.DelegateReturns
                    .Where(x => x.Id == returnId && x.Status == DelegateReturnStatus.Submitted)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, DelegateReturnStatus.Approved).SetProperty(x => x.UpdatedDate, DateTime.Now));
                if (claimed != 1) return Result<string>.Fail("المرتجع ليس بانتظار القرار.");

                _db.ChangeTracker.Clear();
                var request = await _db.DelegateReturns.AsNoTracking().Include(x => x.Lines).FirstAsync(x => x.Id == returnId);
                var result = await CreateReturnInvoiceAsync(request.DelegateId, request.CustomerId,
                    request.Lines.Select(l => (l.ProductUnitId, l.Quantity, l.UnitPrice)),
                    $"مرتجع مندوب رقم {request.Id}: {request.Reason}", $"DLG-RETURN-{request.Id}");
                if (!result.Success)
                {
                    await _db.DelegateReturns.Where(x => x.Id == returnId)
                        .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, DelegateReturnStatus.Submitted).SetProperty(x => x.UpdatedDate, DateTime.Now));
                    return result;
                }

                var invoiceId = await _db.Set<Invoice>().Where(i => i.InvoiceNumber == result.Data).Select(i => (int?)i.Id).FirstOrDefaultAsync();
                await _db.DelegateReturns.Where(x => x.Id == returnId).ExecuteUpdateAsync(s => s
                    .SetProperty(x => x.ReturnInvoiceId, invoiceId)
                    .SetProperty(x => x.DecisionNote, note)
                    .SetProperty(x => x.DecidedByUserId, UserId)
                    .SetProperty(x => x.DecidedAt, DateTime.Now));

                // Goods kept by a van delegate go back into the van custody (and were added to the main stock by the return invoice).
                var van = await _db.Set<DelegateEntity>().Where(x => x.Id == request.DelegateId).Select(x => x.VanWarehouseId).FirstOrDefaultAsync();
                if (request.ToVan && van is int vanId)
                {
                    var units = await UnitFactorsAsync(request.Lines.Select(l => l.ProductUnitId));
                    foreach (var line in request.Lines)
                        _db.DelegateVanMovements.Add(NewVanMovement(vanId, request.DelegateId, line.ProductId, line.ProductUnitId,
                            line.Quantity * units[line.ProductUnitId], DelegateVanMovementType.Return, request.Id, $"مرتجع رقم {request.Id}"));
                    await _db.SaveChangesAsync();
                }
                return result;
            }
            finally
            {
                Gate.Release();
            }
        }

        public async Task<Result<bool>> RejectReturnAsync(int returnId, string note)
        {
            if (string.IsNullOrWhiteSpace(note)) return Result<bool>.Fail("اكتب سبب الرفض.");
            var changed = await _db.DelegateReturns
                .Where(x => x.Id == returnId && x.Status == DelegateReturnStatus.Submitted)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, DelegateReturnStatus.Rejected)
                    .SetProperty(x => x.DecisionNote, note.Trim())
                    .SetProperty(x => x.DecidedByUserId, UserId)
                    .SetProperty(x => x.DecidedAt, DateTime.Now)
                    .SetProperty(x => x.UpdatedDate, DateTime.Now));
            return changed == 1 ? Result<bool>.Ok(true, "تم رفض المرتجع.") : Result<bool>.Fail("المرتجع ليس بانتظار القرار.");
        }

        private async Task<Result<string>> CreateReturnInvoiceAsync(int delegateId, int customerId,
            IEnumerable<(int ProductUnitId, decimal Quantity, decimal UnitPrice)> source, string notes, string reference)
        {
            var built = await BuildLinesAsync(source, isReturn: true);
            if (!built.Success || built.Data == null) return Result<string>.Fail(built.Message);
            var lines = built.Data;
            var number = await NextInvoiceNumberAsync();
            var invoice = new InvoiceWriteDto
            {
                InvoiceNumber = number,
                InvoiceType = InvoiceType.Return,
                PaymentType = PaymentType.Credit,     // reduces the customer's balance
                CustomerId = customerId,
                DelegateId = delegateId,
                Status = InvoiceStatus.Completed,
                IsPOS = false,
                OpenedAt = DateTime.Now,
                ClosedAt = DateTime.Now,
                Notes = notes,
                InvoiceLines = lines,
                CreatedBy = UserId,
                CreatedDate = DateTime.Now,
                UpdatedDate = DateTime.Now
            };
            var checkout = await _checkout.CompleteAsync(new SaleCheckoutRequest
            {
                Invoice = invoice,
                StockMovementsFactory = invoiceId => lines.Select(l => new StockMovementPostDto
                {
                    ProductId = l.ProductId,
                    ProductUnitId = l.ProductUnitId,
                    Quantity = -l.Quantity,              // return lines are negative, so stock goes up
                    QuantityPerUnitSnapshot = l.QuantityPerUnitSnapshot,
                    BaseQuantity = -l.BaseQuantity,
                    UnitPrice = l.UnitPrice,
                    PurchasePrice = l.UnitCost,
                    SalePrice = l.UnitPrice,
                    TransactionType = TransactionType.Return,
                    InvoiceId = invoiceId,
                    CustomerId = customerId,
                    TransactionDate = DateTime.Now,
                    Notes = notes,
                    ReferenceNumber = reference
                })
            });
            return checkout.Success && checkout.Data != null
                ? Result<string>.Ok(number, $"تم إنشاء فاتورة المرتجع رقم {number}.")
                : Result<string>.Fail(checkout.Message ?? "تعذر إنشاء فاتورة المرتجع.");
        }

        // =================== Van stock ===================
        public async Task<List<DelegateVanStockRow>> GetVanStockAsync(int vanWarehouseId)
        {
            var rows = await _db.DelegateVanMovements.AsNoTracking()
                .Where(x => x.VanWarehouseId == vanWarehouseId)
                .GroupBy(x => new { x.ProductId, x.ProductUnitId })
                .Select(g => new { g.Key.ProductId, g.Key.ProductUnitId, Base = g.Sum(x => x.BaseQuantity) })
                .Where(x => x.Base != 0)
                .ToListAsync();
            var unitIds = rows.Select(x => x.ProductUnitId).ToList();
            var units = await _db.Set<ProductUnit>().AsNoTracking().Where(u => unitIds.Contains(u.Id))
                .Select(u => new { u.Id, ProductName = u.Product!.Name, UnitName = u.Unit!.Name, u.QuantityPerUnit })
                .ToDictionaryAsync(u => u.Id);
            return rows.Select(x => new DelegateVanStockRow
            {
                ProductId = x.ProductId,
                ProductUnitId = x.ProductUnitId,
                ProductName = units.TryGetValue(x.ProductUnitId, out var u) ? u.ProductName ?? "" : "",
                UnitName = units.TryGetValue(x.ProductUnitId, out var u2) ? u2.UnitName : null,
                QuantityPerUnit = units.TryGetValue(x.ProductUnitId, out var u3) && u3.QuantityPerUnit > 0 ? u3.QuantityPerUnit : 1m,
                BaseQuantity = x.Base
            }).OrderBy(x => x.ProductName).ToList();
        }

        public async Task<Result<int>> AddVanMovementAsync(int vanWarehouseId, int? delegateId, DelegateVanMovementType type,
            IReadOnlyCollection<DelegateVanLoadLine> lines, string? note)
        {
            if (type is not (DelegateVanMovementType.Load or DelegateVanMovementType.Unload or DelegateVanMovementType.Adjustment))
                return Result<int>.Fail("نوع الحركة غير مسموح من هذه الشاشة.");
            var valid = lines.Where(l => l.ProductUnitId > 0 && l.Quantity != 0).ToList();
            if (valid.Count == 0) return Result<int>.Fail("أضف صنفاً واحداً على الأقل بكمية.");
            if (type != DelegateVanMovementType.Adjustment && valid.Any(l => l.Quantity < 0))
                return Result<int>.Fail("الكميات يجب أن تكون موجبة.");

            var units = await _db.Set<ProductUnit>().AsNoTracking().Where(u => valid.Select(l => l.ProductUnitId).Contains(u.Id))
                .Select(u => new { u.Id, u.ProductId, u.QuantityPerUnit }).ToDictionaryAsync(u => u.Id);
            if (units.Count != valid.Select(l => l.ProductUnitId).Distinct().Count()) return Result<int>.Fail("صنف غير موجود.");

            if (type == DelegateVanMovementType.Unload)
            {
                var balance = (await GetVanStockAsync(vanWarehouseId)).GroupBy(x => x.ProductId).ToDictionary(g => g.Key, g => g.Sum(x => x.BaseQuantity));
                foreach (var g in valid.GroupBy(l => units[l.ProductUnitId].ProductId))
                {
                    var needed = g.Sum(l => l.Quantity * Factor(units[l.ProductUnitId].QuantityPerUnit));
                    if (needed > balance.GetValueOrDefault(g.Key)) return Result<int>.Fail("كمية التنزيل أكبر من رصيد السيارة.");
                }
            }

            var sign = type == DelegateVanMovementType.Unload ? -1m : 1m;
            foreach (var l in valid)
            {
                var u = units[l.ProductUnitId];
                _db.DelegateVanMovements.Add(NewVanMovement(vanWarehouseId, delegateId, u.ProductId, l.ProductUnitId,
                    sign * l.Quantity * Factor(u.QuantityPerUnit), type, null, note));
            }
            await _db.SaveChangesAsync();
            return Result<int>.Ok(valid.Count, type switch
            {
                DelegateVanMovementType.Load => "تم تحميل الأصناف على السيارة.",
                DelegateVanMovementType.Unload => "تم تنزيل الأصناف من السيارة.",
                _ => "تم تسجيل التسوية."
            });
        }

        private async Task ReverseVanSaleAsync(DelegateOrder order)
        {
            if (order.Mode != DelegateOrderMode.VanSale) return;
            var sold = await _db.DelegateVanMovements.AsNoTracking()
                .Where(x => x.ReferenceId == order.Id && (x.MovementType == DelegateVanMovementType.Sale || x.MovementType == DelegateVanMovementType.SaleReversal))
                .ToListAsync();
            foreach (var g in sold.GroupBy(x => new { x.VanWarehouseId, x.ProductId, x.ProductUnitId }))
            {
                var net = g.Sum(x => x.BaseQuantity);
                if (net < 0)
                    _db.DelegateVanMovements.Add(NewVanMovement(g.Key.VanWarehouseId, order.DelegateId, g.Key.ProductId, g.Key.ProductUnitId,
                        -net, DelegateVanMovementType.SaleReversal, order.Id, $"إلغاء بيع طلبية {order.Id}"));
            }
        }

        private DelegateVanMovement NewVanMovement(int van, int? delegateId, int productId, int unitId, decimal baseQty,
            DelegateVanMovementType type, int? reference, string? note) => new()
        {
            VanWarehouseId = van,
            DelegateId = delegateId,
            ProductId = productId,
            ProductUnitId = unitId,
            BaseQuantity = baseQty,
            MovementType = type,
            ReferenceId = reference,
            Notes = note,
            CreatedByUserId = UserId,
            CreatedDate = DateTime.Now,
            UpdatedDate = DateTime.Now
        };

        // =================== Supervisor board ===================
        public async Task<List<DelegateBoardRow>> GetBoardAsync(DateTime day)
        {
            var from = day.Date;
            var to = from.AddDays(1);
            var bit = 1 << (int)from.DayOfWeek;
            var delegates = await _db.Set<DelegateEntity>().AsNoTracking()
                .Where(x => x.Status == DelegateStatus.Active)
                .OrderBy(x => x.FullName)
                .Select(x => new
                {
                    x.Id, x.FullName, x.CashCustodyLimit,
                    x.CanPreSell, x.CanVanSell, x.CanDeliver, x.CanCollect, x.CanReturn, x.CanAddCustomers,
                    Planned = x.Customers.Count(c => (c.VisitDays & bit) != 0),
                    Visits = _db.DelegateVisits.Count(v => v.DelegateId == x.Id && v.VisitedAt >= from && v.VisitedAt < to),
                    Orders = _db.DelegateOrders.Count(o => o.DelegateId == x.Id && o.CreatedDate >= from && o.CreatedDate < to),
                    OrdersTotal = _db.DelegateOrders.Where(o => o.DelegateId == x.Id && o.CreatedDate >= from && o.CreatedDate < to && o.Status != DelegateOrderStatus.Rejected).Sum(o => (decimal?)o.EstimatedTotal) ?? 0m,
                    Collected = _db.DelegateCollections.Where(c => c.DelegateId == x.Id && c.CreatedDate >= from && c.CreatedDate < to && c.Status != DelegateCollectionStatus.Rejected).Sum(c => (decimal?)c.Amount) ?? 0m,
                    Custody = _db.DelegateCollections.Where(c => c.DelegateId == x.Id && c.Status == DelegateCollectionStatus.Submitted && c.Method == DelegateCollectionMethod.Cash).Sum(c => (decimal?)c.Amount) ?? 0m,
                    Deliveries = _db.DelegateOrders.Count(o => o.AssignedDistributorId == x.Id && (o.Status == DelegateOrderStatus.Approved || o.Status == DelegateOrderStatus.Invoiced)),
                    LastVisit = _db.DelegateVisits.Where(v => v.DelegateId == x.Id).Max(v => (DateTime?)v.VisitedAt),
                    LastOrder = _db.DelegateOrders.Where(o => o.DelegateId == x.Id).Max(o => (DateTime?)o.CreatedDate),
                    LastCollection = _db.DelegateCollections.Where(c => c.DelegateId == x.Id).Max(c => (DateTime?)c.CreatedDate)
                }).ToListAsync();
            var settings = await _features.GetSettingsAsync();
            return delegates.Select(x => new DelegateBoardRow
            {
                DelegateId = x.Id,
                DelegateName = x.FullName,
                CapabilitiesText = DelegateCapabilities.ToArabicText(new DelegateProfileDto
                {
                    CanPreSell = x.CanPreSell, CanVanSell = x.CanVanSell, CanDeliver = x.CanDeliver,
                    CanCollect = x.CanCollect, CanReturn = x.CanReturn, CanAddCustomers = x.CanAddCustomers
                }),
                PlannedVisits = x.Planned,
                Visits = x.Visits,
                Orders = x.Orders,
                OrdersTotal = x.OrdersTotal,
                Collected = x.Collected,
                CustodyCash = x.Custody,
                CustodyLimit = x.CashCustodyLimit ?? (settings.DefaultCashCustodyLimit > 0 ? settings.DefaultCashCustodyLimit : null),
                PendingDeliveries = x.Deliveries,
                LastActivity = new[] { x.LastVisit, x.LastOrder, x.LastCollection }.Max()
            }).ToList();
        }

        public async Task<List<DelegateProductUnitOption>> SearchProductUnitsAsync(string? text)
        {
            var term = text?.Trim() ?? "";
            var q = _db.Set<ProductUnit>().AsNoTracking().Where(u => !u.Product!.IsDeleted);
            if (term.Length > 0)
                q = q.Where(u => u.Product!.Name!.Contains(term) || (u.Product.ITEMCODE != null && u.Product.ITEMCODE.ToString()!.Contains(term))
                                 || (u.AlternateBarcode != null && u.AlternateBarcode.Contains(term)));
            return await q.OrderBy(u => u.Product!.Name).ThenBy(u => u.QuantityPerUnit).Take(50)
                .Select(u => new DelegateProductUnitOption { ProductUnitId = u.Id, Display = u.Product!.Name + " — " + u.Unit!.Name })
                .ToListAsync();
        }

        // =================== Reports (read only) ===================
        public async Task<List<DelegateVisitReportRow>> GetVisitsReportAsync(int? delegateId, DateTime from, DateTime to)
        {
            var start = from.Date;
            var end = to.Date.AddDays(1);
            var q = _db.DelegateVisits.AsNoTracking().Where(x => x.VisitedAt >= start && x.VisitedAt < end);
            if (delegateId.HasValue) q = q.Where(x => x.DelegateId == delegateId);
            return await q.OrderByDescending(x => x.VisitedAt).Take(5000).Select(x => new DelegateVisitReportRow
            {
                VisitedAt = x.VisitedAt,
                DelegateName = x.Delegate!.FullName,
                CustomerName = x.Customer!.Name,
                Outcome = x.Outcome,
                Notes = x.Notes,
                Latitude = x.Latitude,
                Longitude = x.Longitude
            }).ToListAsync();
        }

        /// <summary>Same rule as the performance report: sale and return invoices carrying a delegate, drafts and cancelled excluded.</summary>
        public async Task<List<DelegateSalesReportRow>> GetSalesReportAsync(int? delegateId, DateTime from, DateTime to)
        {
            var start = from.Date;
            var end = to.Date.AddDays(1);
            var q = _db.Set<Invoice>().AsNoTracking()
                .Where(i => i.DelegateId != null && i.CreatedDate >= start && i.CreatedDate < end
                            && (i.InvoiceType == InvoiceType.Sale || i.InvoiceType == InvoiceType.Return)
                            && i.Status != InvoiceStatus.Cancelled && i.Status != InvoiceStatus.Draft && i.Status != InvoiceStatus.OnHold);
            if (delegateId.HasValue) q = q.Where(i => i.DelegateId == delegateId);
            return await q.OrderByDescending(i => i.CreatedDate).Take(5000).Select(i => new DelegateSalesReportRow
            {
                InvoiceId = i.Id,
                CreatedDate = i.CreatedDate,
                InvoiceNumber = i.InvoiceNumber,
                DelegateName = i.Delegate!.FullName,
                CustomerName = _db.Set<User>().Where(u => u.Id == i.CustomerId).Select(u => u.Name).FirstOrDefault() ?? "",
                IsReturn = i.InvoiceType == InvoiceType.Return,
                PaymentType = i.PaymentType,
                Total = i.TotalAmount
            }).ToListAsync();
        }

        // =================== Helpers ===================
        private static decimal Factor(decimal quantityPerUnit) => quantityPerUnit > 0 ? quantityPerUnit : 1m;

        private async Task<Dictionary<int, decimal>> UnitFactorsAsync(IEnumerable<int> unitIds)
        {
            var ids = unitIds.Distinct().ToList();
            return await _db.Set<ProductUnit>().AsNoTracking().Where(u => ids.Contains(u.Id))
                .ToDictionaryAsync(u => u.Id, u => Factor(u.QuantityPerUnit));
        }

        /// <summary>Invoice lines with current tax data; sales get FIFO cost from the stock lots, returns the unit cost.</summary>
        private async Task<Result<List<InvoiceLineWriteDto>>> BuildLinesAsync(
            IEnumerable<(int ProductUnitId, decimal Quantity, decimal UnitPrice)> source, bool isReturn)
        {
            var items = source.Where(x => x.Quantity > 0).ToList();
            if (items.Count == 0) return Result<List<InvoiceLineWriteDto>>.Fail("لا توجد أصناف بكميات.");
            var ids = items.Select(x => x.ProductUnitId).Distinct().ToList();
            var units = await _db.Set<ProductUnit>().AsNoTracking().Include(u => u.Product).Include(u => u.Unit)
                .Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id);
            if (units.Count != ids.Count) return Result<List<InvoiceLineWriteDto>>.Fail("أحد الأصناف لم يعد موجوداً.");

            var lines = items.Select(x =>
            {
                var unit = units[x.ProductUnitId];
                var factor = Factor(unit.QuantityPerUnit);
                var qty = isReturn ? -x.Quantity : x.Quantity;
                return new InvoiceLineWriteDto
                {
                    ProductId = unit.ProductId,
                    ProductUnitId = unit.Id,
                    ProductName = unit.Product?.Name,
                    UnitName = unit.Unit?.Name,
                    Quantity = qty,
                    QuantityPerUnitSnapshot = factor,
                    BaseQuantity = qty * factor,
                    UnitPrice = x.UnitPrice,
                    UnitCost = unit.PurchasePrice,
                    TaxExempt = unit.Product?.TaxExempt ?? false,
                    TaxRate = unit.Product?.TaxRate ?? 0m,
                    ExpiryDate = DateTime.Today.AddYears(10),
                    CreatedDate = DateTime.Now,
                    UpdatedDate = DateTime.Now
                };
            }).ToList();

            if (isReturn) return Result<List<InvoiceLineWriteDto>>.Ok(lines);

            var allocation = await _stock.AllocateOutgoingAsync(lines.Select((l, i) => new StockAllocationRequestDto
            {
                RequestIndex = i,
                ProductId = l.ProductId,
                ProductUnitId = l.ProductUnitId,
                Quantity = l.Quantity
            }));
            if (!allocation.Success || allocation.Data == null)
                return Result<List<InvoiceLineWriteDto>>.Fail(allocation.Message ?? "الكمية غير متوفرة في المخزون.");
            foreach (var group in allocation.Data.GroupBy(a => a.RequestIndex))
            {
                var qty = group.Sum(a => a.Quantity);
                if (qty > 0) lines[group.Key].UnitCost = Math.Round(group.Sum(a => a.Quantity * a.PurchasePrice) / qty, 3);
            }
            return Result<List<InvoiceLineWriteDto>>.Ok(lines);
        }

        private async Task<string> NextInvoiceNumberAsync()
        {
            for (var attempt = 0; attempt < 50; attempt++)
            {
                var candidate = Random.Shared.Next(10000, 100000).ToString();
                if (!await _db.Set<Invoice>().AnyAsync(i => i.InvoiceNumber == candidate)) return candidate;
            }
            throw new InvalidOperationException("تعذر توليد رقم فاتورة فريد.");
        }

        private async Task<string> NextVoucherNumberAsync()
        {
            for (var attempt = 0; attempt < 50; attempt++)
            {
                var candidate = Random.Shared.Next(10000, 100000).ToString();
                if (!await _db.Set<Voucher>().AnyAsync(v => v.VoucherNumber == candidate)) return candidate;
            }
            throw new InvalidOperationException("تعذر توليد رقم سند فريد.");
        }
    }
}
