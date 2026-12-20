using Microsoft.EntityFrameworkCore;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Domain.CostCenters;
using RaccoonWarehouse.Domain.CostCenters.DTOs;

namespace RaccoonWarehouse.Application.Service.Accounting
{
    public class CostCenterService : ICostCenterService{
        private readonly ApplicationDbContext _dbContext;

        public CostCenterService(ApplicationDbContext dbContext)
        {
            _dbContext = dbContext;
        }

        public async Task<CostCenter> CreateAsync(string code, string name, int? parentId = null)
        {
            var normalizedCode = RequireText(code, "رمز مركز التكلفة مطلوب.");
            var normalizedName = RequireText(name, "اسم مركز التكلفة مطلوب.");

            if (await _dbContext.CostCenters.AnyAsync(x => x.Code == normalizedCode))
                throw new InvalidOperationException("رمز مركز التكلفة مستخدم مسبقاً.");

            CostCenter? parent = null;
            if (parentId.HasValue)
            {
                parent = await _dbContext.CostCenters.FirstOrDefaultAsync(x => x.Id == parentId.Value)
                    ?? throw new InvalidOperationException("المركز الرئيسي غير موجود.");
                if (!parent.IsActive)
                    throw new InvalidOperationException("لا يمكن الإضافة تحت مركز موقوف.");
            }

            var entity = new CostCenter
            {
                Code = normalizedCode,
                Name = normalizedName,
                ParentCostCenterId = parentId,
                Level = (parent?.Level ?? 0) + 1,
                IsActive = true,
                CreatedDate = DateTime.Now,
                UpdatedDate = DateTime.Now
            };

            _dbContext.CostCenters.Add(entity);
            await _dbContext.SaveChangesAsync();
            return entity;
        }

        public async Task UpdateAsync(int id, string code, string name, int? parentId, bool isActive)
        {
            var all = await _dbContext.CostCenters.ToListAsync();
            var entity = all.FirstOrDefault(x => x.Id == id)
                ?? throw new InvalidOperationException("مركز التكلفة غير موجود.");

            var normalizedCode = RequireText(code, "رمز مركز التكلفة مطلوب.");
            var normalizedName = RequireText(name, "اسم مركز التكلفة مطلوب.");

            if (all.Any(x => x.Id != id && x.Code == normalizedCode))
                throw new InvalidOperationException("رمز مركز التكلفة مستخدم مسبقاً.");

            CostCenter? parent = null;
            if (parentId.HasValue)
            {
                parent = all.FirstOrDefault(x => x.Id == parentId.Value)
                    ?? throw new InvalidOperationException("المركز الرئيسي غير موجود.");

                // The new parent cannot be the center itself or one of its descendants.
                var cursor = parent;
                var guard = 0;
                while (cursor != null && guard++ < 1000)
                {
                    if (cursor.Id == id)
                        throw new InvalidOperationException("لا يمكن نقل المركز تحت نفسه أو تحت أحد فروعه.");
                    cursor = cursor.ParentCostCenterId is int parentOfCursor
                        ? all.FirstOrDefault(x => x.Id == parentOfCursor)
                        : null;
                }
            }

            if (!isActive && entity.IsActive && all.Any(x => x.ParentCostCenterId == id && x.IsActive))
                throw new InvalidOperationException("أوقف الفروع النشطة أولاً.");
            if (isActive && parent is { IsActive: false })
                throw new InvalidOperationException("المركز الرئيسي موقوف.");

            entity.Code = normalizedCode;
            entity.Name = normalizedName;
            entity.ParentCostCenterId = parentId;
            entity.Level = (parent?.Level ?? 0) + 1;
            entity.IsActive = isActive;
            entity.UpdatedDate = DateTime.Now;

            // Keep the descendants' levels right after a move.
            void Relevel(CostCenter node)
            {
                foreach (var child in all.Where(x => x.ParentCostCenterId == node.Id))
                {
                    child.Level = node.Level + 1;
                    Relevel(child);
                }
            }
            Relevel(entity);

            await _dbContext.SaveChangesAsync();
        }

        public async Task DeactivateAsync(int id)
        {
            var entity = await _dbContext.CostCenters.FirstOrDefaultAsync(x => x.Id == id)
                ?? throw new InvalidOperationException("مركز التكلفة غير موجود.");

            if (await _dbContext.CostCenters.AnyAsync(x => x.ParentCostCenterId == id && x.IsActive))
                throw new InvalidOperationException("أوقف الفروع النشطة أولاً.");

            entity.IsActive = false;
            entity.UpdatedDate = DateTime.Now;
            await _dbContext.SaveChangesAsync();
        }

        public async Task<List<CostCenterNodeDto>> GetTreeAsync()
        {
            var list = await _dbContext.CostCenters
                .AsNoTracking()
                .OrderBy(x => x.Code)
                .ThenBy(x => x.Name)
                .ThenBy(x => x.Id)
                .ToListAsync();

            var map = list.ToDictionary(
                x => x.Id,
                x => new CostCenterNodeDto
                {
                    Id = x.Id,
                    Code = x.Code,
                    Name = x.Name,
                    ParentId = x.ParentCostCenterId,
                    IsActive = x.IsActive
                });

            var roots = new List<CostCenterNodeDto>();
            foreach (var item in list)
            {
                var node = map[item.Id];
                if (item.ParentCostCenterId.HasValue && map.TryGetValue(item.ParentCostCenterId.Value, out var parent))
                {
                    parent.Children.Add(node);
                }
                else
                {
                    roots.Add(node);
                }
            }

            return roots;
        }

        public async Task<string> SuggestCodeAsync(int? parentId)
        {
            var codes = await _dbContext.CostCenters.AsNoTracking()
                .Where(x => x.ParentCostCenterId == parentId)
                .Select(x => x.Code)
                .ToListAsync();
            var taken = await _dbContext.CostCenters.AsNoTracking().Select(x => x.Code).ToListAsync();

            if (!parentId.HasValue)
            {
                var next = codes.Select(c => int.TryParse(c, out var n) ? n : 0).DefaultIfEmpty(0).Max() + 1;
                while (taken.Contains(next.ToString())) next++;
                return next.ToString();
            }

            var parentCode = await _dbContext.CostCenters.AsNoTracking()
                .Where(x => x.Id == parentId.Value).Select(x => x.Code).FirstOrDefaultAsync() ?? string.Empty;
            var suffix = codes
                .Where(c => c.StartsWith(parentCode) && c.Length > parentCode.Length)
                .Select(c => int.TryParse(c[parentCode.Length..], out var n) ? n : 0)
                .DefaultIfEmpty(0).Max() + 1;
            string candidate;
            do
            {
                candidate = parentCode + suffix.ToString("00");
                suffix++;
            } while (taken.Contains(candidate));
            return candidate;
        }

        private static string RequireText(string? value, string message)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new InvalidOperationException(message);
            return value.Trim();
        }
    }
}
