using Microsoft.EntityFrameworkCore;
using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Application.Service.PurchaseRequests;
using RaccoonWarehouse.Domain.PurchaseRequests.DTOs;
using RaccoonWarehouse.Application.Service.Permissions;
using RaccoonWarehouse.Core.Common;
using RaccoonWarehouse.Core.Permissions;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Domain.LostCustomers;

namespace RaccoonWarehouse.Application.Service.LostCustomers;

public interface ILostCustomerService
{
    Task<Result<LostCustomerDto>> CreateAsync(LostCustomerWriteDto dto);
    Task<Result<List<LostCustomerDto>>> GetAllAsync();
    Task<Result<LostCustomerDto>> UpdateAsync(int id, LostCustomerWriteDto dto);
    Task<Result<bool>> DeleteAsync(int id);
    /// <summary>Moves a record along its follow-up: new, ordered, customer notified, closed.</summary>
    Task<Result<LostCustomerDto>> SetStatusAsync(int id, LostCustomerStatus status);
    /// <summary>
    /// Creates one purchase request from the given records that are still new and have a catalog product,
    /// then marks them as ordered. Returns how many records were ordered.
    /// </summary>
    Task<Result<int>> CreatePurchaseRequestAsync(IReadOnlyCollection<int> ids);
}

public sealed class LostCustomerService : ILostCustomerService
{
    private readonly ApplicationDbContext _db;
    private readonly IUserSession _session;

    private readonly IPermissionService? _permissions;
    private readonly IPurchaseRequestService? _purchaseRequests;
    private const string LostCustomersArea = "Customers.LostCustomers";

    public LostCustomerService(ApplicationDbContext db, IUserSession session, IPermissionService? permissions = null, IPurchaseRequestService? purchaseRequests = null)
    { _db = db; _session = session; _permissions = permissions; _purchaseRequests = purchaseRequests; }

    public async Task<Result<LostCustomerDto>> CreateAsync(LostCustomerWriteDto dto)
    {
        var validation = Validate(dto);
        if (validation != null) return Result<LostCustomerDto>.Fail(validation);
        var now = DateTime.Now;
        var entity = new LostCustomer
        {
            Type = dto.Type, Reason = dto.Reason, ProductId = dto.ProductId, ProductUnitId = dto.ProductUnitId,
            ProductName = dto.ProductName?.Trim() ?? string.Empty, Quantity = dto.Type == LostCustomerType.MissingProduct ? dto.Quantity : null,
            Message = dto.Message?.Trim(), Notes = dto.Notes?.Trim(), CreatedBy = _session.CurrentUserId,
            CustomerName = Clean(dto.CustomerName), CustomerPhone = Clean(dto.CustomerPhone),
            UnitPrice = dto.Type == LostCustomerType.MissingProduct && dto.UnitPrice > 0 ? dto.UnitPrice : null,
            Status = LostCustomerStatus.New,
            CreatedByName = _session.CurrentUser?.Name ?? string.Empty, CreatedDate = now, UpdatedDate = now
        };
        _db.LostCustomers.Add(entity);
        await _db.SaveChangesAsync();
        return Result<LostCustomerDto>.Ok(ToDto(entity));
    }

    public async Task<Result<List<LostCustomerDto>>> GetAllAsync()
    {
        var rows = await _db.LostCustomers.AsNoTracking().OrderByDescending(x => x.CreatedDate).ToListAsync();
        return Result<List<LostCustomerDto>>.Ok(rows.Select(ToDto).ToList());
    }

    public async Task<Result<LostCustomerDto>> UpdateAsync(int id, LostCustomerWriteDto dto)
    {
        if (!PermissionGuard.Allows(_permissions, LostCustomersArea, PermissionOperation.Edit)) return Result<LostCustomerDto>.Fail(PermissionGuard.DeniedMessage);
        var validation = Validate(dto);
        if (validation != null) return Result<LostCustomerDto>.Fail(validation);
        var entity = await _db.LostCustomers.FirstOrDefaultAsync(x => x.Id == id);
        if (entity == null) return Result<LostCustomerDto>.Fail("سجل العميل المفقود غير موجود.");
        entity.Type = dto.Type; entity.Reason = dto.Reason; entity.ProductId = dto.ProductId; entity.ProductUnitId = dto.ProductUnitId;
        entity.ProductName = dto.ProductName?.Trim() ?? string.Empty; entity.Quantity = dto.Type == LostCustomerType.MissingProduct ? dto.Quantity : null;
        entity.Message = dto.Message?.Trim(); entity.Notes = dto.Notes?.Trim(); entity.UpdatedDate = DateTime.Now;
        entity.CustomerName = Clean(dto.CustomerName); entity.CustomerPhone = Clean(dto.CustomerPhone);
        // Keep the recorded price unless the edit screen sends a new one.
        if (dto.Type != LostCustomerType.MissingProduct) entity.UnitPrice = null;
        else if (dto.UnitPrice > 0) entity.UnitPrice = dto.UnitPrice;
        await _db.SaveChangesAsync();
        return Result<LostCustomerDto>.Ok(ToDto(entity));
    }

    public async Task<Result<bool>> DeleteAsync(int id)
    {
        if (!PermissionGuard.Allows(_permissions, LostCustomersArea, PermissionOperation.Delete)) return Result<bool>.Fail(PermissionGuard.DeniedMessage);
        var entity = await _db.LostCustomers.FirstOrDefaultAsync(x => x.Id == id);
        if (entity == null) return Result<bool>.Fail("سجل العميل المفقود غير موجود.");
        _db.LostCustomers.Remove(entity); await _db.SaveChangesAsync(); return Result<bool>.Ok(true);
    }

    public async Task<Result<LostCustomerDto>> SetStatusAsync(int id, LostCustomerStatus status)
    {
        if (!PermissionGuard.Allows(_permissions, LostCustomersArea, PermissionOperation.Edit)) return Result<LostCustomerDto>.Fail(PermissionGuard.DeniedMessage);
        if (!Enum.IsDefined(typeof(LostCustomerStatus), status)) return Result<LostCustomerDto>.Fail("حالة المتابعة غير صحيحة.");
        var entity = await _db.LostCustomers.FirstOrDefaultAsync(x => x.Id == id);
        if (entity == null) return Result<LostCustomerDto>.Fail("سجل العميل المفقود غير موجود.");
        MarkStatus(entity, status, DateTime.Now);
        await _db.SaveChangesAsync();
        return Result<LostCustomerDto>.Ok(ToDto(entity));
    }

    public async Task<Result<int>> CreatePurchaseRequestAsync(IReadOnlyCollection<int> ids)
    {
        if (!PermissionGuard.Allows(_permissions, LostCustomersArea, PermissionOperation.Edit)
            || !PermissionGuard.Allows(_permissions, "Purchasing.PurchaseRequests", PermissionOperation.Create))
            return Result<int>.Fail(PermissionGuard.DeniedMessage);
        if (_purchaseRequests == null) return Result<int>.Fail("خدمة طلبات الشراء غير متاحة.");

        var idList = ids.Distinct().ToList();
        var rows = await _db.LostCustomers
            .Where(x => idList.Contains(x.Id) && x.Status == LostCustomerStatus.New && x.Type == LostCustomerType.MissingProduct
                        && x.ProductId != null && x.ProductUnitId != null && x.ProductUnitId > 0 && x.Quantity > 0)
            .ToListAsync();
        if (rows.Count == 0) return Result<int>.Fail("لا توجد سجلات جديدة بأصناف مسجلة لإنشاء طلب شراء.");

        // One line per product and unit; the purchase price comes from the product (price left at 0).
        var dto = new PurchaseRequestWriteDto
        {
            Category = RaccoonWarehouse.Domain.Enums.PurchaseRequestCategory.Drugs,
            RequestDate = DateTime.Now,
            Notes = "طلب شراء من سجلات العملاء المفقودين",
            Lines = rows.GroupBy(x => new { x.ProductId, x.ProductUnitId })
                .Select(g => new PurchaseRequestLineWriteDto { ProductId = g.Key.ProductId, ProductUnitId = g.Key.ProductUnitId, ItemName = g.First().ProductName, RequestedQuantity = g.Sum(x => x.Quantity ?? 0m), UnitPrice = 0m })
                .ToList()
        };
        var result = await _purchaseRequests.CreateAsync(dto);
        if (!result.Success || result.Data == null) return Result<int>.Fail(string.IsNullOrWhiteSpace(result.Message) ? "تعذر إنشاء طلب الشراء." : result.Message);

        var now = DateTime.Now;
        foreach (var row in rows)
        {
            row.PurchaseRequestId = result.Data.Id;
            MarkStatus(row, LostCustomerStatus.Ordered, now);
        }
        await _db.SaveChangesAsync();
        return Result<int>.Ok(rows.Count);
    }

    private void MarkStatus(LostCustomer entity, LostCustomerStatus status, DateTime now)
    {
        entity.Status = status;
        entity.StatusUpdatedDate = now;
        entity.StatusUpdatedByName = _session.CurrentUser?.Name;
        entity.UpdatedDate = now;
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? Validate(LostCustomerWriteDto dto)
    {
        if (dto.Type == LostCustomerType.MissingProduct)
        {
            if (string.IsNullOrWhiteSpace(dto.ProductName)) return "أدخل اسم المنتج أو اختر منتجاً.";
            if (!dto.Quantity.HasValue || dto.Quantity <= 0) return "أدخل كمية صحيحة.";
            if (dto.Reason != LostCustomerReason.OutOfStock && dto.Reason != LostCustomerReason.ProductNotRegistered) return "اختر سبب عدم توفر المنتج.";
        }
        else
        {
            if (dto.Reason == LostCustomerReason.OutOfStock || dto.Reason == LostCustomerReason.ProductNotRegistered) return "اختر سبب فقدان العميل.";
            // The free text is required only when no listed reason fits.
            if (dto.Reason == LostCustomerReason.Other && string.IsNullOrWhiteSpace(dto.Message)) return "أدخل سبب فقدان العميل.";
        }
        if (dto.CustomerName?.Trim().Length > 200) return "اسم العميل طويل جداً.";
        if (dto.CustomerPhone?.Trim().Length > 50) return "رقم الهاتف طويل جداً.";
        return null;
    }

    private static LostCustomerDto ToDto(LostCustomer x) => new()
    {
        Id = x.Id, Type = x.Type, Reason = x.Reason, ProductId = x.ProductId, ProductUnitId = x.ProductUnitId,
        ProductName = x.ProductName, Quantity = x.Quantity, Message = x.Message, Notes = x.Notes,
        CreatedBy = x.CreatedBy, CreatedByName = x.CreatedByName, CreatedDate = x.CreatedDate,
        CustomerName = x.CustomerName, CustomerPhone = x.CustomerPhone, UnitPrice = x.UnitPrice,
        Status = x.Status, PurchaseRequestId = x.PurchaseRequestId,
        StatusUpdatedDate = x.StatusUpdatedDate, StatusUpdatedByName = x.StatusUpdatedByName
    };
}
