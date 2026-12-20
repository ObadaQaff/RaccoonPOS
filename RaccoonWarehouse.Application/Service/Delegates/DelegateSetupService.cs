using Microsoft.EntityFrameworkCore;
using RaccoonWarehouse.Core.Common;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Domain.Delegates;
using RaccoonWarehouse.Domain.Delegates.DTOs;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.Users;
using DelegateEntity = RaccoonWarehouse.Domain.Delegates.Delegate;

namespace RaccoonWarehouse.Application.Service.Delegates
{
    public interface IDelegateSetupService
    {
        Task<List<SalesRegionDto>> GetRegionsAsync(bool includeInactive = false);
        Task<Result<SalesRegionDto>> SaveRegionAsync(SalesRegionDto dto);
        Task<Result<bool>> DeleteRegionAsync(int id);
        Task<List<RegionDelegateDto>> GetRegionDelegatesAsync(int regionId);
        Task<List<DelegateCustomerDto>> GetRegionCustomersAsync(int regionId);
        Task<List<DelegateCustomerDto>> GetRegionAssignableCustomersAsync(int regionId);
        Task<Result<int>> SetCustomersRegionAsync(IReadOnlyCollection<int> customerIds, int? regionId);

        Task<List<DelegateProfileDto>> GetProfilesAsync(bool includeInactive = false);
        Task<Result<DelegateProfileDto>> SaveProfileAsync(DelegateProfileDto dto);
        Task<Result<bool>> DeleteProfileAsync(int id);

        Task<List<DelegateCustomerDto>> GetCustomersAsync(int delegateId);
        Task<Result<int>> AssignCustomersAsync(int delegateId, IReadOnlyCollection<int> customerIds);
        Task<Result<bool>> UnassignCustomerAsync(int delegateId, int customerId);

        Task<List<DelegateLookupDto>> GetDelegateLookupAsync();
        Task<List<DelegateCustomerDto>> GetAssignableCustomersAsync(int delegateId);
        Task<List<DelegateLookupDto>> GetCommissionPlanLookupAsync();
        Task<Result<bool>> SaveVisitPlanAsync(int delegateId, int customerId, int visitDays, int visitOrder);
    }

    public sealed class DelegateSetupService : IDelegateSetupService
    {
        private static readonly UserRole[] CustomerRoles =
            { UserRole.Customer, UserRole.Pharmacy, UserRole.PharmaceuticalWarehouse, UserRole.Doctor };

        private readonly ApplicationDbContext _db;

        public DelegateSetupService(ApplicationDbContext db)
        {
            _db = db;
        }

        // ---------- Regions ----------
        // Two levels: a zone (top level) holds regions. A delegate is linked to any number of regions or zones
        // (DelegateRegions); a zone link covers all its regions. A customer belongs to one region (User.SalesRegionId).

        /// <summary>Zones first, each followed by its regions (ready for an indented list).</summary>
        public async Task<List<SalesRegionDto>> GetRegionsAsync(bool includeInactive = false)
        {
            var all = await _db.SalesRegions.AsNoTracking()
                .Where(x => includeInactive || x.IsActive)
                .Select(x => new SalesRegionDto
                {
                    Id = x.Id,
                    Code = x.Code,
                    Name = x.Name,
                    Notes = x.Notes,
                    IsActive = x.IsActive,
                    ParentId = x.ParentId,
                    DelegateCount = _db.DelegateRegions.Count(d => d.RegionId == x.Id),
                    ChildCount = _db.SalesRegions.Count(c => c.ParentId == x.Id),
                    CustomerCount = _db.Set<User>().Count(u => u.SalesRegionId == x.Id)
                })
                .ToListAsync();

            var byId = all.ToDictionary(x => x.Id);
            var ordered = new List<SalesRegionDto>();
            // A region whose zone is hidden (inactive) is listed at the top level.
            foreach (var top in all.Where(x => x.ParentId == null || !byId.ContainsKey(x.ParentId.Value)).OrderBy(x => x.Name))
            {
                if (top.ParentId != null) top.ParentId = null;
                ordered.Add(top);
                foreach (var child in all.Where(x => x.ParentId == top.Id).OrderBy(x => x.Name))
                {
                    child.ParentName = top.Name;
                    ordered.Add(child);
                }
            }
            return ordered;
        }

        public async Task<Result<SalesRegionDto>> SaveRegionAsync(SalesRegionDto dto)
        {
            var name = dto.Name?.Trim();
            if (string.IsNullOrWhiteSpace(name))
                return Result<SalesRegionDto>.Fail("اسم المنطقة مطلوب.");
            if (await _db.SalesRegions.AnyAsync(x => x.Id != dto.Id && x.Name == name))
                return Result<SalesRegionDto>.Fail("توجد منطقة بنفس الاسم.");

            if (dto.ParentId is int parentId)
            {
                if (parentId == dto.Id)
                    return Result<SalesRegionDto>.Fail("لا يمكن أن تتبع المنطقة نفسها.");
                var parent = await _db.SalesRegions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == parentId);
                if (parent == null)
                    return Result<SalesRegionDto>.Fail("الزون غير موجود.");
                if (parent.ParentId != null)
                    return Result<SalesRegionDto>.Fail("الزون المختار منطقة تابعة لزون آخر. المستويات اثنان فقط: زون ثم مناطق.");
                if (dto.Id != 0 && await _db.SalesRegions.AnyAsync(x => x.ParentId == dto.Id))
                    return Result<SalesRegionDto>.Fail("هذه زون تتبعها مناطق، فلا يمكن جعلها تابعة لزون آخر.");
            }

            var entity = dto.Id == 0
                ? new SalesRegion { CreatedDate = DateTime.Now }
                : await _db.SalesRegions.FirstOrDefaultAsync(x => x.Id == dto.Id);
            if (entity == null)
                return Result<SalesRegionDto>.Fail("المنطقة غير موجودة.");

            entity.Code = string.IsNullOrWhiteSpace(dto.Code) ? null : dto.Code.Trim();
            entity.Name = name;
            entity.ParentId = dto.ParentId;
            entity.Notes = string.IsNullOrWhiteSpace(dto.Notes) ? null : dto.Notes.Trim();
            entity.IsActive = dto.IsActive;
            entity.UpdatedDate = DateTime.Now;
            if (entity.Id == 0)
                _db.SalesRegions.Add(entity);
            await _db.SaveChangesAsync();

            // Keep the display text (names of all regions) of the linked delegates in step with the new name.
            var delegateIds = await _db.DelegateRegions.Where(x => x.RegionId == entity.Id).Select(x => x.DelegateId).ToListAsync();
            await DelegateRegionRules.RefreshAreaNamesAsync(_db, delegateIds);

            dto.Id = entity.Id;
            dto.Name = name;
            return Result<SalesRegionDto>.Ok(dto, "تم حفظ المنطقة.");
        }

        public async Task<Result<bool>> DeleteRegionAsync(int id)
        {
            var entity = await _db.SalesRegions.FirstOrDefaultAsync(x => x.Id == id);
            if (entity == null)
                return Result<bool>.Fail("المنطقة غير موجودة.");
            if (await _db.DelegateRegions.AnyAsync(d => d.RegionId == id)
                || await _db.Set<DelegateEntity>().IgnoreQueryFilters().AnyAsync(d => d.RegionId == id))
                return Result<bool>.Fail("المنطقة مرتبطة بمندوبين، عطّلها بدلاً من حذفها.");
            if (await _db.SalesRegions.AnyAsync(x => x.ParentId == id))
                return Result<bool>.Fail("هذه زون تتبعها مناطق. انقل مناطقها أو احذفها أولاً.");
            if (await _db.Set<User>().AnyAsync(u => u.SalesRegionId == id))
                return Result<bool>.Fail("المنطقة فيها عملاء. أزل العملاء منها أولاً أو عطّلها.");

            entity.IsDeleted = true;
            entity.UpdatedDate = DateTime.Now;
            await _db.SaveChangesAsync();
            return Result<bool>.Ok(true, "تم حذف المنطقة.");
        }

        /// <summary>Delegates working on a region: linked to it, to its zone, or (for a zone) to one of its regions.</summary>
        public async Task<List<RegionDelegateDto>> GetRegionDelegatesAsync(int regionId)
        {
            var region = await _db.SalesRegions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == regionId);
            if (region == null) return new();

            var rows = await _db.DelegateRegions.AsNoTracking()
                .Where(x => x.RegionId == regionId
                         || (region.ParentId != null && x.RegionId == region.ParentId)
                         || x.Region!.ParentId == regionId)
                .Select(x => new { x.RegionId, RegionName = x.Region!.Name, Delegate = x.Delegate! })
                .ToListAsync();

            return rows
                .GroupBy(x => x.Delegate.Id)
                .Select(g =>
                {
                    var d = g.First().Delegate;
                    var direct = g.Any(x => x.RegionId == regionId);
                    var via = g.Where(x => x.RegionId != regionId).Select(x => x.RegionName).Distinct().ToList();
                    return new RegionDelegateDto
                    {
                        DelegateId = d.Id,
                        Code = d.Code,
                        FullName = d.FullName,
                        CapabilitiesText = DelegateCapabilities.ToArabicText(d),
                        SourceText = direct ? "مباشر"
                            : region.ParentId != null ? "عبر الزون: " + string.Join("، ", via)
                            : "عبر المنطقة: " + string.Join("، ", via)
                    };
                })
                .OrderBy(x => x.FullName)
                .ToList();
        }

        /// <summary>Customers of a region; for a zone, the customers of its regions too.</summary>
        public Task<List<DelegateCustomerDto>> GetRegionCustomersAsync(int regionId) =>
            RegionCustomerRows(_db.Set<User>().AsNoTracking()
                .Where(u => CustomerRoles.Contains(u.Role) && u.SalesRegionId != null
                         && (u.SalesRegionId == regionId
                             || _db.SalesRegions.Any(r => r.Id == u.SalesRegionId && r.ParentId == regionId))));

        /// <summary>Customers that are not in this region (RegionName shows where they are now).</summary>
        public Task<List<DelegateCustomerDto>> GetRegionAssignableCustomersAsync(int regionId) =>
            RegionCustomerRows(_db.Set<User>().AsNoTracking()
                .Where(u => CustomerRoles.Contains(u.Role) && (u.SalesRegionId == null || u.SalesRegionId != regionId)));

        private Task<List<DelegateCustomerDto>> RegionCustomerRows(IQueryable<User> customers) =>
            customers.OrderBy(u => u.Name)
                .Select(u => new DelegateCustomerDto
                {
                    CustomerId = u.Id,
                    CustomerName = u.Name,
                    PhoneNumber = u.PhoneNumber,
                    Role = u.Role,
                    IsManual = false,
                    RegionId = u.SalesRegionId,
                    RegionName = _db.SalesRegions.Where(r => r.Id == u.SalesRegionId).Select(r => r.Name).FirstOrDefault()
                })
                .ToListAsync();

        /// <summary>Moves customers to a region (null = no region). A customer has one region.</summary>
        public async Task<Result<int>> SetCustomersRegionAsync(IReadOnlyCollection<int> customerIds, int? regionId)
        {
            var ids = customerIds.Distinct().ToList();
            if (ids.Count == 0)
                return Result<int>.Fail("لم يتم اختيار أي عميل.");
            if (regionId is int id && !await _db.SalesRegions.AnyAsync(x => x.Id == id))
                return Result<int>.Fail("المنطقة غير موجودة.");

            var changed = await _db.Set<User>()
                .Where(u => ids.Contains(u.Id) && CustomerRoles.Contains(u.Role))
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.SalesRegionId, regionId));
            return Result<int>.Ok(changed, regionId == null ? $"تمت إزالة {changed} عميل من المنطقة." : $"تم نقل {changed} عميل إلى المنطقة.");
        }

        // ---------- Profiles (templates) ----------
        public Task<List<DelegateProfileDto>> GetProfilesAsync(bool includeInactive = false) =>
            _db.DelegateProfiles.AsNoTracking()
                .Where(x => includeInactive || x.IsActive)
                .OrderBy(x => x.Name)
                .Select(x => new DelegateProfileDto
                {
                    Id = x.Id,
                    Name = x.Name,
                    Description = x.Description,
                    CanPreSell = x.CanPreSell,
                    CanVanSell = x.CanVanSell,
                    CanDeliver = x.CanDeliver,
                    CanCollect = x.CanCollect,
                    CanReturn = x.CanReturn,
                    CanAddCustomers = x.CanAddCustomers,
                    MaxDiscountPercent = x.MaxDiscountPercent,
                    CashCustodyLimit = x.CashCustodyLimit,
                    IsActive = x.IsActive
                })
                .ToListAsync();

        public async Task<Result<DelegateProfileDto>> SaveProfileAsync(DelegateProfileDto dto)
        {
            var name = dto.Name?.Trim();
            if (string.IsNullOrWhiteSpace(name))
                return Result<DelegateProfileDto>.Fail("اسم القالب مطلوب.");
            if (!DelegateCapabilities.HasAny(dto))
                return Result<DelegateProfileDto>.Fail("اختر صلاحية واحدة على الأقل.");
            if (dto.MaxDiscountPercent is < 0 or > 100)
                return Result<DelegateProfileDto>.Fail("نسبة الخصم يجب أن تكون بين 0 و 100.");
            if (dto.CashCustodyLimit is < 0)
                return Result<DelegateProfileDto>.Fail("سقف العهدة لا يمكن أن يكون سالباً.");

            var entity = dto.Id == 0
                ? new DelegateProfile { CreatedDate = DateTime.Now }
                : await _db.DelegateProfiles.FirstOrDefaultAsync(x => x.Id == dto.Id);
            if (entity == null)
                return Result<DelegateProfileDto>.Fail("القالب غير موجود.");

            entity.Name = name;
            entity.Description = string.IsNullOrWhiteSpace(dto.Description) ? null : dto.Description.Trim();
            DelegateCapabilities.Copy(dto, entity);
            entity.MaxDiscountPercent = dto.MaxDiscountPercent;
            entity.CashCustodyLimit = dto.CashCustodyLimit;
            entity.IsActive = dto.IsActive;
            entity.UpdatedDate = DateTime.Now;
            if (entity.Id == 0)
                _db.DelegateProfiles.Add(entity);
            await _db.SaveChangesAsync();

            dto.Id = entity.Id;
            dto.Name = name;
            return Result<DelegateProfileDto>.Ok(dto, "تم حفظ القالب.");
        }

        public async Task<Result<bool>> DeleteProfileAsync(int id)
        {
            var entity = await _db.DelegateProfiles.FirstOrDefaultAsync(x => x.Id == id);
            if (entity == null)
                return Result<bool>.Fail("القالب غير موجود.");

            // Delegates keep their copied capabilities; only the reference is cleared.
            await _db.Set<DelegateEntity>().IgnoreQueryFilters()
                .Where(d => d.ProfileId == id)
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.ProfileId, (int?)null));

            entity.IsDeleted = true;
            entity.UpdatedDate = DateTime.Now;
            await _db.SaveChangesAsync();
            return Result<bool>.Ok(true, "تم حذف القالب، والمندوبون يحتفظون بصلاحياتهم.");
        }

        // ---------- Customer assignment ----------
        /// <summary>
        /// Customers of a delegate: the ones linked by hand (they carry the visit plan) plus every customer
        /// whose region is one of the delegate's regions or belongs to one of the delegate's zones.
        /// </summary>
        public async Task<List<DelegateCustomerDto>> GetCustomersAsync(int delegateId)
        {
            var manual = await _db.DelegateCustomers.AsNoTracking()
                .Where(x => x.DelegateId == delegateId)
                .Select(x => new
                {
                    x.CustomerId,
                    x.VisitDays,
                    x.VisitOrder,
                    x.Customer!.Name,
                    x.Customer.PhoneNumber,
                    x.Customer.Role,
                    x.Customer.SalesRegionId,
                    RegionName = _db.SalesRegions.Where(r => r.Id == x.Customer.SalesRegionId).Select(r => r.Name).FirstOrDefault(),
                    Others = _db.DelegateCustomers
                        .Where(o => o.CustomerId == x.CustomerId && o.DelegateId != delegateId)
                        .Select(o => o.Delegate!.FullName)
                        .ToList()
                })
                .ToListAsync();

            var result = manual.Select(x => new DelegateCustomerDto
            {
                CustomerId = x.CustomerId,
                CustomerName = x.Name,
                PhoneNumber = x.PhoneNumber,
                Role = x.Role,
                VisitDays = x.VisitDays,
                VisitOrder = x.VisitOrder,
                IsManual = true,
                RegionId = x.SalesRegionId,
                RegionName = x.RegionName,
                OtherDelegates = x.Others.Count == 0 ? null : string.Join("، ", x.Others)
            }).ToList();

            var regionIds = await DelegateRegionRules.EffectiveRegionIdsAsync(_db, delegateId);
            foreach (var row in result)
                row.InDelegateRegion = row.RegionId is int regionId && regionIds.Contains(regionId);
            if (regionIds.Count > 0)
            {
                var manualIds = manual.Select(x => x.CustomerId).ToList();
                var byRegion = await _db.Set<User>().AsNoTracking()
                    .Where(u => CustomerRoles.Contains(u.Role) && u.SalesRegionId != null
                             && regionIds.Contains(u.SalesRegionId.Value) && !manualIds.Contains(u.Id))
                    .Select(u => new
                    {
                        u.Id,
                        u.Name,
                        u.PhoneNumber,
                        u.Role,
                        u.SalesRegionId,
                        RegionName = _db.SalesRegions.Where(r => r.Id == u.SalesRegionId).Select(r => r.Name).FirstOrDefault(),
                        Others = _db.DelegateCustomers.Where(o => o.CustomerId == u.Id).Select(o => o.Delegate!.FullName).ToList()
                    })
                    .ToListAsync();

                result.AddRange(byRegion.Select(x => new DelegateCustomerDto
                {
                    CustomerId = x.Id,
                    CustomerName = x.Name,
                    PhoneNumber = x.PhoneNumber,
                    Role = x.Role,
                    IsManual = false,
                    InDelegateRegion = true,
                    RegionId = x.SalesRegionId,
                    RegionName = x.RegionName,
                    OtherDelegates = x.Others.Count == 0 ? null : string.Join("، ", x.Others)
                }));
            }

            return result
                .OrderBy(x => x.VisitOrder == 0 ? 1 : 0).ThenBy(x => x.VisitOrder).ThenBy(x => x.CustomerName)
                .ToList();
        }

        public async Task<Result<int>> AssignCustomersAsync(int delegateId, IReadOnlyCollection<int> customerIds)
        {
            if (!await _db.Set<DelegateEntity>().AnyAsync(x => x.Id == delegateId))
                return Result<int>.Fail("المندوب غير موجود.");

            var ids = customerIds.Distinct().ToList();
            if (ids.Count == 0)
                return Result<int>.Fail("لم يتم اختيار أي عميل.");

            var validCount = await _db.Set<User>()
                .CountAsync(u => ids.Contains(u.Id) && CustomerRoles.Contains(u.Role));
            if (validCount != ids.Count)
                return Result<int>.Fail("بعض الحسابات المختارة ليست عملاء.");

            var existing = await _db.DelegateCustomers
                .Where(x => x.DelegateId == delegateId && ids.Contains(x.CustomerId))
                .Select(x => x.CustomerId)
                .ToListAsync();

            var toAdd = ids.Except(existing).ToList();
            foreach (var id in toAdd)
            {
                _db.DelegateCustomers.Add(new DelegateCustomer
                {
                    DelegateId = delegateId,
                    CustomerId = id,
                    CreatedDate = DateTime.Now,
                    UpdatedDate = DateTime.Now
                });
            }

            await _db.SaveChangesAsync();
            return Result<int>.Ok(toAdd.Count, $"تمت إضافة {toAdd.Count} عميل.");
        }

        public async Task<Result<bool>> UnassignCustomerAsync(int delegateId, int customerId)
        {
            var removed = await _db.DelegateCustomers
                .Where(x => x.DelegateId == delegateId && x.CustomerId == customerId)
                .ExecuteDeleteAsync();

            if (removed == 0)
                return Result<bool>.Fail(await IsRegionCustomerAsync(delegateId, customerId)
                    ? "هذا العميل يتبع المندوب عبر منطقته وليس بربط يدوي. لإزالته غيّر منطقة العميل أو مناطق المندوب."
                    : "العميل غير مرتبط بهذا المندوب.");

            return await IsRegionCustomerAsync(delegateId, customerId)
                ? Result<bool>.Ok(true, "أُزيل الربط اليدوي وخطة الزيارة. العميل ما زال يتبع المندوب عبر منطقته.")
                : Result<bool>.Ok(true, "تمت إزالة العميل من المندوب.");
        }

        /// <summary>Light list for pickers (no invoices loaded).</summary>
        public Task<List<DelegateLookupDto>> GetDelegateLookupAsync() =>
            _db.Set<DelegateEntity>().AsNoTracking()
                .OrderBy(x => x.FullName)
                .Select(x => new DelegateLookupDto { Id = x.Id, Code = x.Code, FullName = x.FullName, Status = x.Status })
                .ToListAsync();

        /// <summary>Active commission plans for the delegate edit window (Code holds nothing).</summary>
        public Task<List<DelegateLookupDto>> GetCommissionPlanLookupAsync() =>
            _db.DelegateCommissionPlans.AsNoTracking()
                .Where(x => x.IsActive)
                .OrderBy(x => x.Name)
                .Select(x => new DelegateLookupDto { Id = x.Id, FullName = x.Name, Status = DelegateStatus.Active })
                .ToListAsync();

        /// <summary>Route plan of one assigned customer: visit days bit mask (Sun=1 … Sat=64) and visit order.</summary>
        public async Task<Result<bool>> SaveVisitPlanAsync(int delegateId, int customerId, int visitDays, int visitOrder)
        {
            if (visitDays is < 0 or > 127 || visitOrder < 0)
                return Result<bool>.Fail("أيام الزيارة أو الترتيب غير صحيحة.");
            var changed = await _db.DelegateCustomers
                .Where(x => x.DelegateId == delegateId && x.CustomerId == customerId)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.VisitDays, visitDays)
                                          .SetProperty(x => x.VisitOrder, visitOrder)
                                          .SetProperty(x => x.UpdatedDate, DateTime.Now));
            if (changed > 0)
                return Result<bool>.Ok(true, "تم حفظ خطة الزيارة.");

            // A customer that follows the delegate through a region gets a link row the first time a plan is set.
            if (!await IsRegionCustomerAsync(delegateId, customerId))
                return Result<bool>.Fail("العميل غير مرتبط بهذا المندوب.");
            _db.DelegateCustomers.Add(new DelegateCustomer
            {
                DelegateId = delegateId,
                CustomerId = customerId,
                VisitDays = visitDays,
                VisitOrder = visitOrder,
                CreatedDate = DateTime.Now,
                UpdatedDate = DateTime.Now
            });
            await _db.SaveChangesAsync();
            return Result<bool>.Ok(true, "تم حفظ خطة الزيارة.");
        }

        private async Task<bool> IsRegionCustomerAsync(int delegateId, int customerId)
        {
            var regionIds = await DelegateRegionRules.EffectiveRegionIdsAsync(_db, delegateId);
            return regionIds.Count > 0 && await _db.Set<User>()
                .AnyAsync(u => u.Id == customerId && u.SalesRegionId != null && regionIds.Contains(u.SalesRegionId.Value));
        }

        /// <summary>Customers the delegate does not have yet, by hand or through a region (shows who else serves them).</summary>
        public async Task<List<DelegateCustomerDto>> GetAssignableCustomersAsync(int delegateId)
        {
            var regionIds = await DelegateRegionRules.EffectiveRegionIdsAsync(_db, delegateId);
            var rows = await _db.Set<User>().AsNoTracking()
                .Where(u => CustomerRoles.Contains(u.Role)
                         && !(u.SalesRegionId != null && regionIds.Contains(u.SalesRegionId.Value))
                         && !_db.DelegateCustomers.Any(x => x.DelegateId == delegateId && x.CustomerId == u.Id))
                .OrderBy(u => u.Name)
                .Select(u => new
                {
                    u.Id,
                    u.Name,
                    u.PhoneNumber,
                    u.Role,
                    Others = _db.DelegateCustomers.Where(x => x.CustomerId == u.Id).Select(x => x.Delegate!.FullName).ToList()
                })
                .ToListAsync();

            return rows.Select(x => new DelegateCustomerDto
            {
                CustomerId = x.Id,
                CustomerName = x.Name,
                PhoneNumber = x.PhoneNumber,
                Role = x.Role,
                OtherDelegates = x.Others.Count == 0 ? null : string.Join("، ", x.Others)
            }).ToList();
        }
    }

    /// <summary>Shared rules for delegate regions (zones cover their regions).</summary>
    public static class DelegateRegionRules
    {
        /// <summary>Regions a delegate covers: the linked ones plus the regions of every linked zone.</summary>
        public static async Task<List<int>> EffectiveRegionIdsAsync(ApplicationDbContext db, int delegateId)
        {
            var direct = await db.DelegateRegions.Where(x => x.DelegateId == delegateId).Select(x => x.RegionId).ToListAsync();
            if (direct.Count == 0) return direct;
            var children = await db.SalesRegions.Where(x => x.ParentId != null && direct.Contains(x.ParentId.Value)).Select(x => x.Id).ToListAsync();
            return direct.Union(children).ToList();
        }

        /// <summary>Text shown for a delegate's regions (the column holds 200 characters).</summary>
        public static string? AreaText(IEnumerable<string> names)
        {
            var text = string.Join("، ", names.Where(n => !string.IsNullOrWhiteSpace(n)));
            if (text.Length == 0) return null;
            return text.Length <= 200 ? text : text[..197] + "...";
        }

        /// <summary>Rewrites Delegate.AreaName from the linked regions (after a rename or a change of links).</summary>
        public static async Task RefreshAreaNamesAsync(ApplicationDbContext db, IReadOnlyCollection<int> delegateIds)
        {
            if (delegateIds.Count == 0) return;
            var links = await db.DelegateRegions.AsNoTracking()
                .Where(x => delegateIds.Contains(x.DelegateId))
                .OrderBy(x => x.Id)
                .Select(x => new { x.DelegateId, x.Region!.Name })
                .ToListAsync();
            foreach (var id in delegateIds.Distinct())
            {
                var text = AreaText(links.Where(x => x.DelegateId == id).Select(x => x.Name));
                await db.Set<DelegateEntity>().IgnoreQueryFilters()
                    .Where(d => d.Id == id)
                    .ExecuteUpdateAsync(u => u.SetProperty(d => d.AreaName, text));
            }
        }
    }
}
