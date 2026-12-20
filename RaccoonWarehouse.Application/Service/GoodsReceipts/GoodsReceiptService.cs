using AutoMapper;
using Microsoft.EntityFrameworkCore;
using RaccoonWarehouse.Application.Service.Permissions;
using RaccoonWarehouse.Core.Permissions;
using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Core.Common;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.GoodsReceipts;
using RaccoonWarehouse.Domain.GoodsReceipts.DTOs;
using RaccoonWarehouse.Domain.Products;
using RaccoonWarehouse.Domain.ProductUnits;
using RaccoonWarehouse.Domain.PurchaseOrders;
using RaccoonWarehouse.Domain.Users;

namespace RaccoonWarehouse.Application.Service.GoodsReceipts;

public interface IGoodsReceiptService
{
    Task<Result<GoodsReceiptWriteDto>> CreateAsync(GoodsReceiptWriteDto dto);
    Task<Result<List<GoodsReceiptReadDto>>> GetAllAsync();
    Task<Result<GoodsReceiptWriteDto>> ConfirmAsync(int id);
    Task<Result<List<ReceivablePurchaseOrderDto>>> GetReceivablePurchaseOrdersAsync();
    Task<Result<List<GoodsReceiptEntryLineDto>>> GetEntryLinesAsync(int purchaseOrderId);
    Task<Result<List<GoodsReceiptListDto>>> GetListAsync();
}

// Goods receipts are documentation only: they never post stock movements.
// Stock and accounting are entered only by the purchase invoice.
public sealed class GoodsReceiptService : IGoodsReceiptService
{
    private readonly ApplicationDbContext _db;
    private readonly IMapper _mapper;
    private readonly IUserSession _userSession;

    private readonly IPermissionService? _permissions;

    public GoodsReceiptService(ApplicationDbContext db, IMapper mapper, IUserSession userSession, IPermissionService? permissions = null)
    {
        _permissions = permissions;
        _db = db;
        _mapper = mapper;
        _userSession = userSession;
    }

    // Receipts that still count against the purchase order (not rejected / reversed).
    private IQueryable<GoodsReceiptLine> CountedReceiptLines() =>
        _db.GoodsReceiptLines.AsNoTracking().Where(x =>
            x.GoodsReceipt.Status != GoodsReceiptStatus.Rejected &&
            x.GoodsReceipt.Status != GoodsReceiptStatus.Reversed);

    public async Task<Result<GoodsReceiptWriteDto>> CreateAsync(GoodsReceiptWriteDto dto)
    {
        if (!PermissionGuard.Allows(_permissions, "Purchasing.PurchaseRequests", PermissionOperation.Create)) return Result<GoodsReceiptWriteDto>.Fail(PermissionGuard.DeniedMessage);
        if (dto.Lines == null || dto.Lines.Count == 0)
            return Result<GoodsReceiptWriteDto>.Fail("A goods receipt must contain at least one line.");
        if (dto.Lines.Any(x => x.PurchaseOrderLineId <= 0 || x.QuantityReceived <= 0 || x.QuantityRejected < 0 || x.QuantityDamaged < 0 || x.FreeQuantity < 0))
            return Result<GoodsReceiptWriteDto>.Fail("Every receipt line must have a positive received quantity and no negative quantities.");
        if (dto.Lines.Any(x => x.QuantityRejected + x.QuantityDamaged > x.QuantityReceived))
            return Result<GoodsReceiptWriteDto>.Fail("Rejected and damaged quantities cannot exceed the received quantity.");
        if (dto.Lines.Any(x => x.QuantityRejected + x.QuantityDamaged > 0 && string.IsNullOrWhiteSpace(x.RejectionReason)))
            return Result<GoodsReceiptWriteDto>.Fail("Enter a reason for every rejected or damaged quantity.");
        if (dto.Lines.Select(x => x.PurchaseOrderLineId).Distinct().Count() != dto.Lines.Count)
            return Result<GoodsReceiptWriteDto>.Fail("A purchase-order line can appear only once in a receipt.");

        await using var transaction = await _db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var order = await _db.PurchaseOrders.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == dto.PurchaseOrderId);
        if (order == null || order.Status is not PurchaseOrderStatus.Approved and not PurchaseOrderStatus.Converted)
            return Result<GoodsReceiptWriteDto>.Fail("Goods receipts can only be created for an approved purchase order.");
        var orderLines = order.Lines.ToDictionary(x => x.Id);
        if (dto.Lines.Any(x => !orderLines.ContainsKey(x.PurchaseOrderLineId)))
            return Result<GoodsReceiptWriteDto>.Fail("Every receipt line must belong to the selected purchase order.");

        var prior = await GetAcceptedByLineAsync(orderLines.Keys.ToList());

        var now = DateTime.Now;
        var lines = new List<GoodsReceiptLine>();
        foreach (var line in dto.Lines)
        {
            var orderLine = orderLines[line.PurchaseOrderLineId];
            var accepted = line.QuantityReceived - line.QuantityRejected - line.QuantityDamaged;
            prior.TryGetValue(orderLine.Id, out var alreadyAccepted);
            if (alreadyAccepted + accepted > orderLine.Quantity)
                return Result<GoodsReceiptWriteDto>.Fail($"Accepted quantity exceeds the remaining quantity for purchase-order line {orderLine.Id}.");
            if (accepted > 0 && !line.ExpiryDate.HasValue)
                return Result<GoodsReceiptWriteDto>.Fail("Expiry date is required for accepted quantities.");

            lines.Add(new GoodsReceiptLine
            {
                PurchaseOrderLineId = orderLine.Id,
                ProductId = orderLine.ProductId,          // from the PO, not the client
                ProductUnitId = orderLine.ProductUnitId,
                QuantityShipped = line.QuantityShipped,
                QuantityReceived = line.QuantityReceived,
                QuantityAccepted = accepted,
                QuantityRejected = line.QuantityRejected,
                QuantityDamaged = line.QuantityDamaged,
                FreeQuantity = line.FreeQuantity,
                BatchNumber = line.BatchNumber?.Trim(),
                ExpiryDate = line.ExpiryDate,
                StorageLocation = line.StorageLocation?.Trim(),
                RejectionReason = line.RejectionReason?.Trim(),
                CreatedDate = now,
                UpdatedDate = now
            });
        }

        // Documentation only: saved as Accepted directly; no stock movement.
        var receipt = new GoodsReceipt
        {
            ReceiptNumber = $"GRN-TEMP-{Guid.NewGuid():N}",
            PurchaseOrderId = order.Id,
            SupplierId = order.SupplierId,
            WarehouseId = order.WarehouseId,
            ReceivedBy = _userSession.CurrentUser?.Id,
            ReceiptDate = dto.ReceiptDate == default ? now : dto.ReceiptDate,
            Status = GoodsReceiptStatus.Accepted,
            ConfirmedDate = now,
            Notes = dto.Notes?.Trim(),
            CreatedDate = now,
            UpdatedDate = now,
            Lines = lines
        };
        await _db.GoodsReceipts.AddAsync(receipt);
        await _db.SaveChangesAsync();
        receipt.ReceiptNumber = $"GRN-{receipt.Id:D4}";
        await _db.SaveChangesAsync();
        await transaction.CommitAsync();

        return Result<GoodsReceiptWriteDto>.Ok(_mapper.Map<GoodsReceiptWriteDto>(receipt),
            $"Goods receipt {receipt.ReceiptNumber} saved. No stock movement was posted.");
    }

    public async Task<Result<List<GoodsReceiptReadDto>>> GetAllAsync()
    {
var receipts = await _db.GoodsReceipts.AsNoTracking().Include(x => x.Lines).OrderByDescending(x => x.ReceiptDate).ToListAsync();
        return Result<List<GoodsReceiptReadDto>>.Ok(_mapper.Map<List<GoodsReceiptReadDto>>(receipts));
    }

    public async Task<Result<GoodsReceiptWriteDto>> ConfirmAsync(int id)
    {
        if (!PermissionGuard.Allows(_permissions, "Purchasing.PurchaseRequests", PermissionOperation.Post)) return Result<GoodsReceiptWriteDto>.Fail(PermissionGuard.DeniedMessage);
var receipt = await _db.GoodsReceipts.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id);
        if (receipt == null) return Result<GoodsReceiptWriteDto>.Fail("Goods receipt was not found.");
        if (receipt.Status == GoodsReceiptStatus.Accepted)
            return Result<GoodsReceiptWriteDto>.Ok(_mapper.Map<GoodsReceiptWriteDto>(receipt), "Goods receipt was already confirmed.");
        if (receipt.Status != GoodsReceiptStatus.QualityCheck)
            return Result<GoodsReceiptWriteDto>.Fail("Only receipts waiting for quality confirmation can be confirmed.");
        if (receipt.Lines.Any(x => x.QuantityAccepted > 0 && !x.ExpiryDate.HasValue))
            return Result<GoodsReceiptWriteDto>.Fail("Expiry date is required for accepted purchase stock.");

        var lineIds = receipt.Lines.Select(x => x.PurchaseOrderLineId).Distinct().ToList();
        var orderLines = await _db.PurchaseOrderLines.Where(x => lineIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id);
        var priorAccepted = await _db.GoodsReceiptLines
            .Where(x => lineIds.Contains(x.PurchaseOrderLineId) && x.GoodsReceipt.Status == GoodsReceiptStatus.Accepted && x.GoodsReceiptId != receipt.Id)
            .GroupBy(x => x.PurchaseOrderLineId)
            .Select(x => new { Id = x.Key, Quantity = x.Sum(y => y.QuantityAccepted + y.FreeQuantity) })
            .ToDictionaryAsync(x => x.Id, x => x.Quantity);

        foreach (var line in receipt.Lines)
        {
            var orderLine = orderLines[line.PurchaseOrderLineId];
            priorAccepted.TryGetValue(line.PurchaseOrderLineId, out var alreadyAccepted);
            var requested = line.QuantityAccepted + line.FreeQuantity;
            if (alreadyAccepted + requested > orderLine.Quantity)
                return Result<GoodsReceiptWriteDto>.Fail($"Receipt quantity exceeds the remaining quantity for purchase-order line {line.PurchaseOrderLineId}.");
        }

        // Documentation only: the purchase invoice is the single source of stock movements.
        receipt.Status = GoodsReceiptStatus.Accepted;
        receipt.ConfirmedDate = DateTime.Now;
        receipt.UpdatedDate = DateTime.Now;
        await _db.SaveChangesAsync();
        return Result<GoodsReceiptWriteDto>.Ok(_mapper.Map<GoodsReceiptWriteDto>(receipt), "Goods receipt confirmed. No stock movement was posted.");
    }

    public async Task<Result<List<ReceivablePurchaseOrderDto>>> GetReceivablePurchaseOrdersAsync()
    {
        var orders = await _db.PurchaseOrders.AsNoTracking()
            .Include(x => x.Supplier).Include(x => x.Lines)
            .Where(x => x.Status == PurchaseOrderStatus.Approved || x.Status == PurchaseOrderStatus.Converted)
            .OrderByDescending(x => x.DocumentDate ?? x.CreatedDate)
            .ToListAsync();
        var lineIds = orders.SelectMany(x => x.Lines).Select(x => x.Id).ToList();
        var received = await GetAcceptedByLineAsync(lineIds);

        var result = orders
            .Select(order => new ReceivablePurchaseOrderDto
            {
                Id = order.Id,
                OrderNumber = order.OrderNumber,
                SupplierId = order.SupplierId,
                SupplierName = order.Supplier?.Name,
                DocumentDate = order.DocumentDate,
                ReceiptProgress = GetProgress(order.Lines, received)
            })
            .Where(x => x.ReceiptProgress != PurchaseOrderReceiptProgress.Full)
            .ToList();
        return Result<List<ReceivablePurchaseOrderDto>>.Ok(result);
    }

    public async Task<Result<List<GoodsReceiptEntryLineDto>>> GetEntryLinesAsync(int purchaseOrderId)
    {
        var order = await _db.PurchaseOrders.AsNoTracking().Include(x => x.Lines)
            .FirstOrDefaultAsync(x => x.Id == purchaseOrderId);
        if (order == null) return Result<List<GoodsReceiptEntryLineDto>>.Fail("Purchase order was not found.");

        var lineIds = order.Lines.Select(x => x.Id).ToList();
        var received = await GetAcceptedByLineAsync(lineIds);
        var productIds = order.Lines.Select(x => x.ProductId).Distinct().ToList();
        var unitIds = order.Lines.Select(x => x.ProductUnitId).Distinct().ToList();
        var products = await _db.Set<Product>().IgnoreQueryFilters().AsNoTracking()
            .Where(x => productIds.Contains(x.Id))
            .Select(x => new { x.Id, x.Name, x.ITEMCODE })
            .ToDictionaryAsync(x => x.Id);
        var units = await _db.Set<ProductUnit>().AsNoTracking().Include(x => x.Unit)
            .Where(x => unitIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.Unit != null ? x.Unit.Name : null);

        var rows = order.Lines.OrderBy(x => x.Id).Select(line =>
        {
            products.TryGetValue(line.ProductId, out var product);
            units.TryGetValue(line.ProductUnitId, out var unitName);
            received.TryGetValue(line.Id, out var already);
            return new GoodsReceiptEntryLineDto
            {
                PurchaseOrderLineId = line.Id,
                ProductId = line.ProductId,
                ProductUnitId = line.ProductUnitId,
                ProductName = product?.Name,
                Barcode = product?.ITEMCODE?.ToString(System.Globalization.CultureInfo.InvariantCulture),
                UnitName = unitName,
                OrderedQuantity = line.Quantity,
                PreviouslyReceived = already,
                ExpiryDate = line.ExpiryDate
            };
        }).ToList();
        return Result<List<GoodsReceiptEntryLineDto>>.Ok(rows);
    }

    public async Task<Result<List<GoodsReceiptListDto>>> GetListAsync()
    {
        var receipts = await _db.GoodsReceipts.AsNoTracking().Include(x => x.Lines)
            .OrderByDescending(x => x.ReceiptDate).ToListAsync();
        var orderIds = receipts.Select(x => x.PurchaseOrderId).Distinct().ToList();
        var orderNumbers = await _db.PurchaseOrders.AsNoTracking()
            .Where(x => orderIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.OrderNumber);
        var userIds = receipts.Select(x => x.SupplierId).Concat(receipts.Select(x => x.ReceivedBy))
            .Where(x => x.HasValue).Select(x => x!.Value).Distinct().ToList();
        var userNames = await _db.Set<User>().IgnoreQueryFilters().AsNoTracking()
            .Where(x => userIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.Name);
        var productIds = receipts.SelectMany(x => x.Lines).Select(x => x.ProductId).Distinct().ToList();
        var unitIds = receipts.SelectMany(x => x.Lines).Select(x => x.ProductUnitId).Distinct().ToList();
        var products = await _db.Set<Product>().IgnoreQueryFilters().AsNoTracking()
            .Where(x => productIds.Contains(x.Id))
            .Select(x => new { x.Id, x.Name, x.ITEMCODE })
            .ToDictionaryAsync(x => x.Id);
        var units = await _db.Set<ProductUnit>().AsNoTracking().Include(x => x.Unit)
            .Where(x => unitIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.Unit != null ? x.Unit.Name : null);

        string? UserName(int? id) => id.HasValue && userNames.TryGetValue(id.Value, out var name) ? name : null;

        var rows = receipts.Select(receipt => new GoodsReceiptListDto
        {
            Id = receipt.Id,
            ReceiptNumber = receipt.ReceiptNumber,
            PurchaseOrderId = receipt.PurchaseOrderId,
            OrderNumber = orderNumbers.TryGetValue(receipt.PurchaseOrderId, out var number) ? number : null,
            SupplierName = UserName(receipt.SupplierId),
            ReceivedByName = UserName(receipt.ReceivedBy),
            ReceiptDate = receipt.ReceiptDate,
            Status = receipt.Status,
            Notes = receipt.Notes,
            Lines = receipt.Lines.OrderBy(x => x.Id).Select(line =>
            {
                products.TryGetValue(line.ProductId, out var product);
                units.TryGetValue(line.ProductUnitId, out var unitName);
                return new GoodsReceiptLineViewDto
                {
                    ProductName = product?.Name,
                    Barcode = product?.ITEMCODE?.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    UnitName = unitName,
                    QuantityReceived = line.QuantityReceived,
                    QuantityAccepted = line.QuantityAccepted,
                    QuantityRejected = line.QuantityRejected,
                    QuantityDamaged = line.QuantityDamaged,
                    FreeQuantity = line.FreeQuantity,
                    BatchNumber = line.BatchNumber,
                    ExpiryDate = line.ExpiryDate,
                    RejectionReason = line.RejectionReason
                };
            }).ToList()
        }).ToList();
        return Result<List<GoodsReceiptListDto>>.Ok(rows);
    }

    private async Task<Dictionary<int, decimal>> GetAcceptedByLineAsync(List<int> purchaseOrderLineIds)
    {
        if (purchaseOrderLineIds.Count == 0) return new Dictionary<int, decimal>();
        return await CountedReceiptLines()
            .Where(x => purchaseOrderLineIds.Contains(x.PurchaseOrderLineId))
            .GroupBy(x => x.PurchaseOrderLineId)
            .Select(g => new { g.Key, Quantity = g.Sum(y => y.QuantityAccepted) })
            .ToDictionaryAsync(x => x.Key, x => x.Quantity);
    }

    public static PurchaseOrderReceiptProgress GetProgress(IEnumerable<PurchaseOrderLine> lines, IReadOnlyDictionary<int, decimal> acceptedByLine)
    {
        var list = lines.ToList();
        if (list.Count == 0 || !list.Any(l => acceptedByLine.TryGetValue(l.Id, out var q) && q > 0))
            return PurchaseOrderReceiptProgress.NotReceived;
        return list.All(l => acceptedByLine.TryGetValue(l.Id, out var q) && q >= l.Quantity)
            ? PurchaseOrderReceiptProgress.Full
            : PurchaseOrderReceiptProgress.Partial;
    }
}
