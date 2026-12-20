using Microsoft.EntityFrameworkCore;
using RaccoonWarehouse.Core.Common;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Domain.Delegates;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.Invoices;
using DelegateEntity = RaccoonWarehouse.Domain.Delegates.Delegate;

namespace RaccoonWarehouse.Application.Service.Delegates
{
    public sealed class DelegateCommissionRuleRow
    {
        public int Id { get; set; }
        public DelegateCommissionBasis Basis { get; set; }
        public decimal RatePercent { get; set; }
        public decimal MinAmount { get; set; }
        public string BasisText => Basis == DelegateCommissionBasis.Collections ? "التحصيل" : "صافي المبيعات";
    }

    public sealed class DelegateCommissionPlanRow
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string? Notes { get; set; }
        public bool IsActive { get; set; } = true;
        public int DelegateCount { get; set; }
        public List<DelegateCommissionRuleRow> Rules { get; set; } = new();
        public string RulesText => Rules.Count == 0 ? "—" : string.Join(" + ", Rules.Select(r =>
            $"{r.RatePercent:0.##}% {r.BasisText}" + (r.MinAmount > 0 ? $" (من {r.MinAmount:0.##})" : "")));
    }

    public sealed class DelegateTargetRow
    {
        public int DelegateId { get; set; }
        public string DelegateName { get; set; } = string.Empty;
        public decimal SalesTarget { get; set; }
        public decimal CollectionTarget { get; set; }
        public int VisitTarget { get; set; }
    }

    public sealed class DelegatePerformanceRow
    {
        public int DelegateId { get; set; }
        public string DelegateName { get; set; } = string.Empty;
        public string? PlanName { get; set; }
        public decimal Sales { get; set; }
        public decimal Returns { get; set; }
        public decimal NetSales => Sales - Returns;
        public decimal Collections { get; set; }
        public int Orders { get; set; }
        public int Visits { get; set; }
        public decimal SalesTarget { get; set; }
        public decimal CollectionTarget { get; set; }
        public int VisitTarget { get; set; }
        public decimal Commission { get; set; }
        public string SalesAchievement => SalesTarget > 0 ? $"{NetSales / SalesTarget * 100m:0.#}%" : "—";
        public string CollectionAchievement => CollectionTarget > 0 ? $"{Collections / CollectionTarget * 100m:0.#}%" : "—";
        public string VisitAchievement => VisitTarget > 0 ? $"{Visits * 100m / VisitTarget:0.#}%" : "—";
    }

    public interface IDelegatePerformanceService
    {
        Task<List<DelegateCommissionPlanRow>> GetPlansAsync();
        Task<Result<int>> SavePlanAsync(DelegateCommissionPlanRow plan);
        Task<Result<bool>> DeletePlanAsync(int planId);
        Task<List<DelegateTargetRow>> GetTargetsAsync(int year, int month);
        Task<Result<bool>> SaveTargetsAsync(int year, int month, IReadOnlyCollection<DelegateTargetRow> targets);
        Task<List<DelegatePerformanceRow>> GetPerformanceAsync(DateTime from, DateTime to);
    }

    /// <summary>
    /// Targets, commission plans and the period performance report. A plan holds several rules that all apply
    /// together, so commission on sales and on collections can coexist. Commission is calculated, not posted.
    /// </summary>
    public sealed class DelegatePerformanceService : IDelegatePerformanceService
    {
        private readonly ApplicationDbContext _db;

        public DelegatePerformanceService(ApplicationDbContext db)
        {
            _db = db;
        }

        public async Task<List<DelegateCommissionPlanRow>> GetPlansAsync()
        {
            var plans = await _db.DelegateCommissionPlans.AsNoTracking().Include(x => x.Rules).OrderBy(x => x.Name).ToListAsync();
            var counts = await _db.Set<DelegateEntity>().AsNoTracking().Where(x => x.CommissionPlanId != null)
                .GroupBy(x => x.CommissionPlanId!.Value).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count);
            return plans.Select(p => new DelegateCommissionPlanRow
            {
                Id = p.Id,
                Name = p.Name,
                Notes = p.Notes,
                IsActive = p.IsActive,
                DelegateCount = counts.GetValueOrDefault(p.Id),
                Rules = p.Rules.OrderBy(r => r.Basis).ThenBy(r => r.MinAmount)
                    .Select(r => new DelegateCommissionRuleRow { Id = r.Id, Basis = r.Basis, RatePercent = r.RatePercent, MinAmount = r.MinAmount }).ToList()
            }).ToList();
        }

        public async Task<Result<int>> SavePlanAsync(DelegateCommissionPlanRow row)
        {
            var name = row.Name?.Trim() ?? "";
            if (name.Length == 0) return Result<int>.Fail("اسم الخطة مطلوب.");
            if (row.Rules.Count == 0) return Result<int>.Fail("أضف قاعدة عمولة واحدة على الأقل.");
            if (row.Rules.Any(r => r.RatePercent <= 0 || r.RatePercent > 100 || r.MinAmount < 0 || !Enum.IsDefined(r.Basis)))
                return Result<int>.Fail("النسبة يجب أن تكون بين 0 و100 والحد الأدنى غير سالب.");
            if (await _db.DelegateCommissionPlans.AnyAsync(x => x.Name == name && x.Id != row.Id))
                return Result<int>.Fail("يوجد خطة بنفس الاسم.");

            var plan = row.Id > 0
                ? await _db.DelegateCommissionPlans.Include(x => x.Rules).FirstOrDefaultAsync(x => x.Id == row.Id)
                : null;
            if (row.Id > 0 && plan == null) return Result<int>.Fail("الخطة غير موجودة.");
            if (plan == null)
            {
                plan = new DelegateCommissionPlan { CreatedDate = DateTime.Now };
                _db.DelegateCommissionPlans.Add(plan);
            }
            plan.Name = name;
            plan.Notes = row.Notes?.Trim();
            plan.IsActive = row.IsActive;
            plan.UpdatedDate = DateTime.Now;
            _db.DelegateCommissionRules.RemoveRange(plan.Rules);
            plan.Rules = row.Rules.Select(r => new DelegateCommissionRule
            {
                Basis = r.Basis,
                RatePercent = r.RatePercent,
                MinAmount = r.MinAmount,
                CreatedDate = DateTime.Now,
                UpdatedDate = DateTime.Now
            }).ToList();
            await _db.SaveChangesAsync();
            return Result<int>.Ok(plan.Id, "تم حفظ خطة العمولة.");
        }

        public async Task<Result<bool>> DeletePlanAsync(int planId)
        {
            if (await _db.Set<DelegateEntity>().AnyAsync(x => x.CommissionPlanId == planId))
                return Result<bool>.Fail("الخطة مرتبطة بمندوبين. عطّلها أو غيّر خطة المندوبين أولاً.");
            var deleted = await _db.DelegateCommissionPlans.Where(x => x.Id == planId).ExecuteDeleteAsync();
            return deleted == 1 ? Result<bool>.Ok(true, "تم حذف الخطة.") : Result<bool>.Fail("الخطة غير موجودة.");
        }

        public async Task<List<DelegateTargetRow>> GetTargetsAsync(int year, int month)
        {
            var delegates = await _db.Set<DelegateEntity>().AsNoTracking()
                .Where(x => x.Status == DelegateStatus.Active)
                .OrderBy(x => x.FullName).Select(x => new { x.Id, x.FullName }).ToListAsync();
            var targets = await _db.DelegateTargets.AsNoTracking().Where(x => x.Year == year && x.Month == month)
                .ToDictionaryAsync(x => x.DelegateId);
            return delegates.Select(d => new DelegateTargetRow
            {
                DelegateId = d.Id,
                DelegateName = d.FullName,
                SalesTarget = targets.TryGetValue(d.Id, out var t) ? t.SalesTarget : 0m,
                CollectionTarget = t?.CollectionTarget ?? 0m,
                VisitTarget = t?.VisitTarget ?? 0
            }).ToList();
        }

        public async Task<Result<bool>> SaveTargetsAsync(int year, int month, IReadOnlyCollection<DelegateTargetRow> rows)
        {
            if (year is < 2000 or > 2100 || month is < 1 or > 12) return Result<bool>.Fail("الفترة غير صحيحة.");
            if (rows.Any(r => r.SalesTarget < 0 || r.CollectionTarget < 0 || r.VisitTarget < 0))
                return Result<bool>.Fail("الأهداف لا يمكن أن تكون سالبة.");
            var existing = await _db.DelegateTargets.Where(x => x.Year == year && x.Month == month).ToDictionaryAsync(x => x.DelegateId);
            foreach (var row in rows)
            {
                if (!existing.TryGetValue(row.DelegateId, out var target))
                {
                    if (row.SalesTarget == 0 && row.CollectionTarget == 0 && row.VisitTarget == 0) continue;
                    target = new DelegateTarget { DelegateId = row.DelegateId, Year = year, Month = month, CreatedDate = DateTime.Now };
                    _db.DelegateTargets.Add(target);
                }
                target.SalesTarget = row.SalesTarget;
                target.CollectionTarget = row.CollectionTarget;
                target.VisitTarget = row.VisitTarget;
                target.UpdatedDate = DateTime.Now;
            }
            await _db.SaveChangesAsync();
            return Result<bool>.Ok(true, "تم حفظ الأهداف.");
        }

        /// <summary>
        /// Net sales = completed sale invoices minus return invoices carrying the delegate (from POS or the field).
        /// Collections = posted field collections. Targets are summed over the months the period touches.
        /// </summary>
        public async Task<List<DelegatePerformanceRow>> GetPerformanceAsync(DateTime from, DateTime to)
        {
            var start = from.Date;
            var end = to.Date.AddDays(1);
            var delegates = await _db.Set<DelegateEntity>().AsNoTracking()
                .OrderBy(x => x.FullName)
                .Select(x => new { x.Id, x.FullName, x.Status, x.CommissionPlanId, PlanName = x.CommissionPlan != null ? x.CommissionPlan.Name : null })
                .ToListAsync();

            var invoices = await _db.Set<Invoice>().AsNoTracking()
                .Where(i => i.DelegateId != null && i.CreatedDate >= start && i.CreatedDate < end
                            && (i.InvoiceType == InvoiceType.Sale || i.InvoiceType == InvoiceType.Return)
                            && i.Status != InvoiceStatus.Cancelled && i.Status != InvoiceStatus.Draft && i.Status != InvoiceStatus.OnHold)
                .GroupBy(i => new { DelegateId = i.DelegateId!.Value, i.InvoiceType })
                .Select(g => new { g.Key.DelegateId, g.Key.InvoiceType, Total = g.Sum(i => i.TotalAmount) })
                .ToListAsync();
            var collections = await _db.DelegateCollections.AsNoTracking()
                .Where(c => c.Status == DelegateCollectionStatus.Posted && c.DecidedAt >= start && c.DecidedAt < end)
                .GroupBy(c => c.DelegateId).Select(g => new { g.Key, Total = g.Sum(c => c.Amount) })
                .ToDictionaryAsync(x => x.Key, x => x.Total);
            var orders = await _db.DelegateOrders.AsNoTracking()
                .Where(o => o.CreatedDate >= start && o.CreatedDate < end && o.Status != DelegateOrderStatus.Rejected && o.Status != DelegateOrderStatus.Cancelled)
                .GroupBy(o => o.DelegateId).Select(g => new { g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.Key, x => x.Count);
            var visits = await _db.DelegateVisits.AsNoTracking()
                .Where(v => v.VisitedAt >= start && v.VisitedAt < end)
                .GroupBy(v => v.DelegateId).Select(g => new { g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.Key, x => x.Count);

            var months = new List<(int Year, int Month)>();
            for (var m = new DateTime(start.Year, start.Month, 1); m < end; m = m.AddMonths(1)) months.Add((m.Year, m.Month));
            var monthKeys = months.Select(m => m.Year * 100 + m.Month).ToList();
            var targets = (await _db.DelegateTargets.AsNoTracking()
                    .Where(t => monthKeys.Contains(t.Year * 100 + t.Month)).ToListAsync())
                .GroupBy(t => t.DelegateId).ToDictionary(g => g.Key, g => g.ToList());
            var rules = (await _db.DelegateCommissionRules.AsNoTracking().ToListAsync())
                .GroupBy(r => r.PlanId).ToDictionary(g => g.Key, g => g.ToList());

            var rows = new List<DelegatePerformanceRow>();
            foreach (var d in delegates)
            {
                var sales = invoices.Where(i => i.DelegateId == d.Id && i.InvoiceType == InvoiceType.Sale).Sum(i => i.Total);
                var returns = Math.Abs(invoices.Where(i => i.DelegateId == d.Id && i.InvoiceType == InvoiceType.Return).Sum(i => i.Total));
                var row = new DelegatePerformanceRow
                {
                    DelegateId = d.Id,
                    DelegateName = d.FullName,
                    PlanName = d.PlanName,
                    Sales = sales,
                    Returns = returns,
                    Collections = collections.GetValueOrDefault(d.Id),
                    Orders = orders.GetValueOrDefault(d.Id),
                    Visits = visits.GetValueOrDefault(d.Id),
                    SalesTarget = targets.GetValueOrDefault(d.Id)?.Sum(t => t.SalesTarget) ?? 0m,
                    CollectionTarget = targets.GetValueOrDefault(d.Id)?.Sum(t => t.CollectionTarget) ?? 0m,
                    VisitTarget = targets.GetValueOrDefault(d.Id)?.Sum(t => t.VisitTarget) ?? 0
                };
                if (d.Status != DelegateStatus.Active && row.Sales == 0 && row.Collections == 0 && row.Visits == 0) continue;
                if (d.CommissionPlanId is int planId && rules.TryGetValue(planId, out var planRules))
                {
                    foreach (var rule in planRules)
                    {
                        var basis = rule.Basis == DelegateCommissionBasis.Collections ? row.Collections : row.NetSales;
                        if (basis > 0 && basis >= rule.MinAmount) row.Commission += Math.Round(basis * rule.RatePercent / 100m, 3);
                    }
                }
                rows.Add(row);
            }
            return rows;
        }
    }
}
