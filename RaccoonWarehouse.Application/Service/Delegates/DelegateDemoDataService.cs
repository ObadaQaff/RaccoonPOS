using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Core.Common;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Domain.Delegates;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.Invoices;
using RaccoonWarehouse.Domain.ProductUnits;
using RaccoonWarehouse.Domain.Settings;
using RaccoonWarehouse.Domain.Users;
using RaccoonWarehouse.Domain.Warehouses;
using DelegateEntity = RaccoonWarehouse.Domain.Delegates.Delegate;

namespace RaccoonWarehouse.Application.Service.Delegates
{
    public interface IDelegateDemoDataService
    {
        Task<bool> HasDemoDataAsync();
        Task<Result<string>> CreateAsync();
        Task<Result<string>> DeleteAsync();
    }

    /// <summary>
    /// Sample delegates data that shows every feature. Only field requests are created (no invoices, vouchers,
    /// journal entries or stock movements). The ids of the created rows are remembered in AppSettings, so
    /// deleting removes exactly those rows and never touches real data.
    /// </summary>
    public sealed class DelegateDemoDataService : IDelegateDemoDataService
    {
        public const string SettingKey = "Delegates.DemoData";
        private const string DefaultLoginPassword = "1234";   // same default the delegate card uses for a new phone login
        private static readonly UserRole[] CustomerRoles = { UserRole.Customer, UserRole.Pharmacy, UserRole.PharmaceuticalWarehouse };
        private readonly ApplicationDbContext _db;
        private readonly IUserSession _session;

        public DelegateDemoDataService(ApplicationDbContext db, IUserSession session)
        {
            _db = db;
            _session = session;
        }

        private sealed class DemoIds
        {
            public List<int> Regions { get; set; } = new();
            public List<int> Profiles { get; set; } = new();
            public List<int> Plans { get; set; } = new();
            public List<int> Warehouses { get; set; } = new();
            public List<int> Customers { get; set; } = new();
            public List<int> Users { get; set; } = new();          // phone login users of the delegates (role Delegate)
            public List<int> Delegates { get; set; } = new();
            public List<int> DelegateCustomers { get; set; } = new();
            public List<int> VanMovements { get; set; } = new();
            public List<int> Orders { get; set; } = new();
            public List<int> Collections { get; set; } = new();
            public List<int> Visits { get; set; } = new();
            public List<int> Returns { get; set; } = new();
            public List<int> Targets { get; set; } = new();
        }

        public async Task<bool> HasDemoDataAsync() => await LoadIdsAsync() != null;

        private async Task<DemoIds?> LoadIdsAsync()
        {
            var value = await _db.AppSettings.AsNoTracking().Where(x => x.Key == SettingKey).Select(x => x.Value).FirstOrDefaultAsync();
            if (string.IsNullOrWhiteSpace(value)) return null;
            try { return JsonSerializer.Deserialize<DemoIds>(value); }
            catch (JsonException) { return null; }
        }

        // =================== Create ===================
        public async Task<Result<string>> CreateAsync()
        {
            if (await HasDemoDataAsync())
                return Result<string>.Fail("البيانات التجريبية مضافة مسبقاً. احذفها أولاً إذا أردت إضافتها من جديد.");

            _db.ChangeTracker.Clear();
            try
            {
                await using var tx = await _db.Database.BeginTransactionAsync();
                var now = DateTime.Now;
                var today = DateTime.Today;
                var ids = new DemoIds();

                // ---- Zones and regions, templates, commission plan, van ----
                // Ordinary names. A zone/region/template/plan that already exists under the same name is reused as it is
                // (not moved under a zone, not tracked for deletion) because it is the user's.
                var zonePlan = new (string Zone, string[] Regions)[]
                {
                    ("غرب عمّان", new[] { "تلاع العلي", "خلدا", "الجاردنز" }),
                    ("شرق عمّان", new[] { "النصر", "المنارة", "حي عدن" }),
                    ("الزرقاء", new[] { "الزرقاء الجديدة", "الرصيفة", "حي معصوم" })
                };
                var zones = new List<SalesRegion>();
                var newRegions = new List<SalesRegion>();      // zones and regions created here
                foreach (var (zoneName, _) in zonePlan)
                {
                    var zone = await _db.SalesRegions.FirstOrDefaultAsync(x => x.Name == zoneName);
                    if (zone == null)
                    {
                        zone = new SalesRegion { Name = zoneName, IsActive = true, CreatedDate = now, UpdatedDate = now };
                        _db.SalesRegions.Add(zone);
                        newRegions.Add(zone);
                    }
                    zones.Add(zone);
                }
                await _db.SaveChangesAsync();   // zones need their ids for the regions below

                var regions = new List<SalesRegion>();         // 9 regions, three per zone, in zonePlan order
                for (var z = 0; z < zonePlan.Length; z++)
                {
                    foreach (var name in zonePlan[z].Regions)
                    {
                        var region = await _db.SalesRegions.FirstOrDefaultAsync(x => x.Name == name);
                        if (region == null)
                        {
                            region = new SalesRegion
                            {
                                Name = name,
                                ParentId = zones[z].ParentId == null ? zones[z].Id : null,   // two levels only
                                IsActive = true,
                                CreatedDate = now,
                                UpdatedDate = now
                            };
                            _db.SalesRegions.Add(region);
                            newRegions.Add(region);
                        }
                        regions.Add(region);
                    }
                }
                await _db.SaveChangesAsync();   // regions need their ids for the customers below

                var profiles = new List<DelegateProfile>
                {
                    new() { Name = "مندوب مبيعات", Description = "طلبيات مسبقة وتحصيل ومرتجعات", CanPreSell = true, CanCollect = true, CanReturn = true, CanAddCustomers = true, MaxDiscountPercent = 5m },
                    new() { Name = "موزع سائق", Description = "توصيل الطلبيات وتحصيل قيمتها", CanDeliver = true, CanCollect = true },
                    new() { Name = "محصّل", Description = "تحصيل فقط", CanCollect = true, CashCustodyLimit = 1000m }
                };
                for (var i = 0; i < profiles.Count; i++)
                {
                    var name = profiles[i].Name;
                    var existing = await _db.DelegateProfiles.FirstOrDefaultAsync(x => x.Name == name);
                    if (existing != null) { profiles[i] = existing; continue; }
                    profiles[i].IsActive = true;
                    profiles[i].CreatedDate = profiles[i].UpdatedDate = now;
                    _db.DelegateProfiles.Add(profiles[i]);
                }
                var newProfiles = profiles.Where(x => x.Id == 0).ToList();

                const string planName = "عمولة مبيعات وتحصيل";
                var plan = await _db.DelegateCommissionPlans.FirstOrDefaultAsync(x => x.Name == planName);
                var planIsNew = plan == null;
                if (plan == null)
                {
                    plan = new DelegateCommissionPlan
                    {
                        Name = planName,
                        Notes = "1% من صافي المبيعات + 0.5% من التحصيل",
                        IsActive = true,
                        CreatedDate = now,
                        UpdatedDate = now,
                        Rules = new List<DelegateCommissionRule>
                        {
                            new() { Basis = DelegateCommissionBasis.NetSales, RatePercent = 1m, CreatedDate = now, UpdatedDate = now },
                            new() { Basis = DelegateCommissionBasis.Collections, RatePercent = 0.5m, CreatedDate = now, UpdatedDate = now }
                        }
                    };
                    _db.DelegateCommissionPlans.Add(plan);
                }

                var vanNumber = 1;
                while (await _db.Set<Warehouse>().AnyAsync(x => x.Name == "سيارة توزيع " + vanNumber)) vanNumber++;
                var van = new Warehouse
                {
                    Code = $"VAN-{vanNumber}",
                    Name = $"سيارة توزيع {vanNumber}",
                    Description = "مستودع سيارة مندوب",
                    Status = WarehouseStatus.active,
                    CreatedBy = _session.CurrentUserId,
                    CreatedDate = now,
                    UpdatedDate = now
                };
                _db.Set<Warehouse>().Add(van);

                // Delegate codes are unique even across deleted delegates.
                var codeStart = 101;
                while (true)
                {
                    var wanted = Enumerable.Range(codeStart, 12).Select(n => "M-" + n).ToList();
                    if (!await _db.Set<DelegateEntity>().IgnoreQueryFilters().AnyAsync(x => wanted.Contains(x.Code))) break;
                    codeStart += 20;
                }

                // ---- Customers: pharmacies and drug warehouses, two in each region ----
                // A customer only carries its region; the delegates of that region (or of its zone) get it without a manual link.
                var customerNames = new[]
                {
                    "صيدلية الشفاء", "صيدلية الحياة",                    // تلاع العلي
                    "صيدلية الرازي", "مستودع أدوية الحكمة",              // خلدا
                    "صيدلية ابن سينا", "صيدلية الجاردنز الحديثة",        // الجاردنز
                    "صيدلية النصر", "مستودع أدوية الشرق",                // النصر
                    "صيدلية المنارة", "صيدلية الأمل",                    // المنارة
                    "صيدلية عدن", "مستودع أدوية الوفاء",                 // حي عدن
                    "صيدلية الزرقاء الجديدة", "صيدلية السلام",           // الزرقاء الجديدة
                    "صيدلية الرصيفة", "مستودع أدوية النور",              // الرصيفة
                    "صيدلية معصوم", "صيدلية الياسمين"                    // حي معصوم
                };
                var customers = customerNames.Select((name, i) => new User
                {
                    Name = name,
                    PhoneNumber = "",
                    Password = Guid.NewGuid().ToString("N"),   // customers do not log in
                    Role = name.StartsWith("مستودع") ? UserRole.PharmaceuticalWarehouse : UserRole.Pharmacy,
                    CreditLimit = name.StartsWith("مستودع") ? 10000m : 3000m,
                    CreditDays = 30,
                    CreditStatus = CreditStatus.Active,
                    SalesRegionId = regions[i / 2].Id,
                    CreatedDate = now,
                    UpdatedDate = now
                }).ToList();
                _db.Set<User>().AddRange(customers);

                // ---- Delegates, each with its own phone login (role Delegate, the same way the delegate card creates it) ----
                var delegateNames = new[]
                {
                    "أحمد سالم", "خالد يوسف", "عمر حداد",        // غرب عمّان: one sales rep per region
                    "يزن العلي", "معتز خليل", "رامي عيسى",       // شرق عمّان
                    "فراس نزال", "بلال حمدان", "طارق سعيد",      // الزرقاء
                    "سامر عودة", "نادر شحادة",                   // distributors, by zone
                    "محمود ناصر"                                 // collector, all zones
                };
                var loginUsers = delegateNames.Select(name => new User
                {
                    Name = name,
                    PhoneNumber = "",
                    Password = DefaultLoginPassword,
                    Role = UserRole.Delegate,
                    CreditStatus = CreditStatus.Active,
                    CreatedDate = now,
                    UpdatedDate = now
                }).ToList();
                _db.Set<User>().AddRange(loginUsers);
                await _db.SaveChangesAsync();

                DelegateEntity NewDelegate(int n, DelegateType type, DelegateProfile? profile) => new()
                {
                    Code = $"M-{codeStart + n}",
                    FullName = delegateNames[n],
                    UserId = loginUsers[n].Id,
                    Status = DelegateStatus.Active,
                    DelegateType = type,
                    ProfileId = profile?.Id,
                    HireDate = today,
                    CommissionPlanId = plan.Id,
                    CreatedBy = _session.CurrentUserId,
                    CreatedDate = now,
                    UpdatedDate = now
                };

                // Nine sales reps, one per region. The second one sells from the van, the others take pre-sale orders.
                var reps = new List<DelegateEntity>();
                for (var n = 0; n < 9; n++)
                {
                    var isVan = n == 1;
                    var rep = NewDelegate(n, isVan ? DelegateType.OutdoorSales : DelegateType.Sales, isVan ? null : profiles[0]);
                    rep.CanCollect = rep.CanReturn = true;
                    if (isVan)
                    {
                        rep.CanVanSell = true;
                        rep.VehiclePlate = "00-00000";
                    }
                    else
                    {
                        rep.CanPreSell = rep.CanAddCustomers = true;
                        rep.MaxDiscountPercent = 5m;
                    }
                    reps.Add(rep);
                }
                var preSeller = reps[0];
                var vanSeller = reps[1];
                var driver = NewDelegate(9, DelegateType.Delivery, profiles[1]);          // both Amman zones
                driver.CanDeliver = driver.CanCollect = true;
                var zarqaDriver = NewDelegate(10, DelegateType.Delivery, profiles[1]);    // Zarqa zone
                zarqaDriver.CanDeliver = zarqaDriver.CanCollect = true;
                var collector = NewDelegate(11, DelegateType.Collection, profiles[2]);    // all three zones
                collector.CanCollect = true;
                collector.CashCustodyLimit = 1000m;
                var delegates = reps.Concat(new[] { driver, zarqaDriver, collector }).ToList();
                _db.Set<DelegateEntity>().AddRange(delegates);
                await _db.SaveChangesAsync();   // also saves the van
                vanSeller.VanWarehouseId = van.Id;

                // ---- Regions of each delegate: a rep works one region; a distributor and the collector are linked
                //      to whole zones, so every region is worked by three delegates ----
                void Cover(DelegateEntity d, params SalesRegion[] covered)
                {
                    foreach (var region in covered)
                        _db.DelegateRegions.Add(new DelegateRegion { DelegateId = d.Id, RegionId = region.Id, CreatedDate = now, UpdatedDate = now });
                    d.RegionId = covered[0].Id;
                    d.AreaName = DelegateRegionRules.AreaText(covered.Select(r => r.Name));
                }
                for (var n = 0; n < 9; n++) Cover(reps[n], regions[n]);
                Cover(driver, zones[0], zones[1]);
                Cover(zarqaDriver, zones[2]);
                Cover(collector, zones[0], zones[1], zones[2]);

                // ---- Routes: the visit plan (days and order) of a customer is kept per delegate.
                //      Today is always on the route so the board shows planned visits ----
                var todayBit = 1 << (int)today.DayOfWeek;
                var otherBit = 1 << (((int)today.DayOfWeek) + 2) % 7;
                var links = new List<DelegateCustomer>();
                void Link(DelegateEntity d, int customerIndex, int days, int order) => links.Add(new DelegateCustomer
                {
                    DelegateId = d.Id,
                    CustomerId = customers[customerIndex].Id,
                    VisitDays = days,
                    VisitOrder = order,
                    CreatedDate = now,
                    UpdatedDate = now
                });
                for (var n = 0; n < 9; n++)
                {
                    Link(reps[n], 2 * n, todayBit, 1);                  // the two customers of the rep's region
                    Link(reps[n], 2 * n + 1, todayBit | otherBit, 2);
                }
                Link(collector, 0, todayBit, 1);
                Link(collector, 6, todayBit, 2);
                Link(collector, 12, otherBit, 3);
                _db.DelegateCustomers.AddRange(links);

                // ---- Monthly targets ----
                var targets = delegates.Select(d => new DelegateTarget
                {
                    DelegateId = d.Id,
                    Year = today.Year,
                    Month = today.Month,
                    SalesTarget = reps.Contains(d) ? 10000m : 0m,
                    CollectionTarget = d == collector ? 20000m : 5000m,
                    VisitTarget = reps.Contains(d) || d == collector ? 60 : 0,
                    CreatedDate = now,
                    UpdatedDate = now
                }).ToList();
                _db.DelegateTargets.AddRange(targets);

                // ---- Visits today ----
                DelegateVisit Visit(DelegateEntity d, int customerIndex, int hoursAgo, DelegateVisitOutcome outcome, string note) => new()
                {
                    EventId = Guid.NewGuid(),
                    DelegateId = d.Id,
                    CustomerId = customers[customerIndex].Id,
                    VisitedAt = now.AddHours(-hoursAgo) < today ? today.AddMinutes(5) : now.AddHours(-hoursAgo),
                    Outcome = outcome,
                    Notes = note,
                    Latitude = 31.953900m,
                    Longitude = 35.910600m,
                    CreatedDate = now,
                    UpdatedDate = now
                };
                var visits = new List<DelegateVisit>
                {
                    Visit(preSeller, 0, 3, DelegateVisitOutcome.Order, "تم أخذ طلبية"),
                    Visit(preSeller, 1, 2, DelegateVisitOutcome.NoOrder, "لا تحتاج بضاعة هذا الأسبوع"),
                    Visit(vanSeller, 3, 2, DelegateVisitOutcome.Order, "بيع مباشر من السيارة"),
                    Visit(vanSeller, 2, 1, DelegateVisitOutcome.Closed, "الصيدلية مغلقة"),
                    Visit(reps[2], 4, 2, DelegateVisitOutcome.Order, "طلبية مع طلب خصم"),
                    Visit(reps[3], 6, 2, DelegateVisitOutcome.Order, "تم أخذ طلبية"),
                    Visit(reps[4], 8, 1, DelegateVisitOutcome.NoOrder, "المسؤول غير موجود"),
                    Visit(reps[6], 12, 3, DelegateVisitOutcome.Order, "تم أخذ طلبية"),
                    Visit(reps[7], 15, 1, DelegateVisitOutcome.Collection, "تحصيل دفعة"),
                    Visit(collector, 0, 1, DelegateVisitOutcome.Collection, "تحصيل دفعة")
                };
                _db.DelegateVisits.AddRange(visits);

                // ---- Collections in custody (nothing is posted) ----
                DelegateCollection Collection(DelegateEntity d, int customerIndex, decimal amount, string note) => new()
                {
                    EventId = Guid.NewGuid(),
                    DelegateId = d.Id,
                    CustomerId = customers[customerIndex].Id,
                    Amount = amount,
                    Method = DelegateCollectionMethod.Cash,
                    Status = DelegateCollectionStatus.Submitted,
                    Notes = note,
                    CreatedDate = now,
                    UpdatedDate = now
                };
                var check = Collection(preSeller, 1, 400m, "شيك مؤجل");
                check.Method = DelegateCollectionMethod.Check;
                check.CheckNumber = "100200";
                check.CheckBank = "البنك العربي";
                check.CheckDueDate = today.AddDays(30);
                var collections = new List<DelegateCollection>
                {
                    Collection(preSeller, 0, 150m, "دفعة نقدية"),
                    check,
                    Collection(reps[7], 15, 600m, "دفعة من المستودع"),
                    Collection(collector, 6, 1500m, "تحصيل رصيد سابق")
                };
                _db.DelegateCollections.AddRange(collections);
                await _db.SaveChangesAsync();

                // ---- Orders, return and van stock need real products ----
                var units = await _db.Set<ProductUnit>().AsNoTracking()
                    .Where(u => !u.Product!.IsDeleted && u.SalePrice > 0)
                    .OrderBy(u => u.ProductId).ThenBy(u => u.QuantityPerUnit)
                    .Select(u => new { u.Id, u.ProductId, u.SalePrice, u.QuantityPerUnit })
                    .Take(40).ToListAsync();
                units = units.GroupBy(u => u.ProductId).Select(g => g.First()).Take(5).ToList();

                var orders = new List<DelegateOrder>();
                var returns = new List<DelegateReturn>();
                var movements = new List<DelegateVanMovement>();
                if (units.Count > 0)
                {
                    decimal Factor(decimal q) => q > 0 ? q : 1m;
                    DelegateOrder Order(DelegateEntity d, int customerIndex, DelegateOrderMode mode, DelegateOrderStatus status, bool cash, decimal discount, int take, decimal qty, string note)
                    {
                        var lines = units.Take(take).Select(u => new DelegateOrderLine
                        {
                            ProductId = u.ProductId, ProductUnitId = u.Id, Quantity = qty, UnitPrice = u.SalePrice, CreatedDate = now, UpdatedDate = now
                        }).ToList();
                        var gross = lines.Sum(l => l.Quantity * l.UnitPrice);
                        return new DelegateOrder
                        {
                            EventId = Guid.NewGuid(),
                            DelegateId = d.Id,
                            CustomerId = customers[customerIndex].Id,
                            Mode = mode,
                            Status = status,
                            IsCash = cash,
                            DiscountPercent = discount,
                            EstimatedTotal = Math.Round(gross * (1m - discount / 100m), 3),
                            Notes = note,
                            RequestedDate = mode == DelegateOrderMode.PreSale ? today.AddDays(1) : null,
                            Latitude = 31.953900m,
                            Longitude = 35.910600m,
                            Lines = lines,
                            CreatedDate = now,
                            UpdatedDate = now
                        };
                    }

                    var fresh = Order(preSeller, 0, DelegateOrderMode.PreSale, DelegateOrderStatus.Submitted, false, 3m, 3, 5m, "طلبية أسبوعية");
                    var approved = Order(preSeller, 1, DelegateOrderMode.PreSale, DelegateOrderStatus.Approved, false, 0m, 2, 4m, "توصيل صباحاً");
                    approved.AssignedDistributorId = driver.Id;
                    approved.DecisionNote = "تم الاعتماد";
                    approved.DecidedAt = now;
                    var vanSale = Order(vanSeller, 3, DelegateOrderMode.VanSale, DelegateOrderStatus.Submitted, true, 0m, 2, 2m, "بيع نقدي من السيارة");
                    var rejected = Order(reps[2], 4, DelegateOrderMode.PreSale, DelegateOrderStatus.Rejected, false, 10m, 1, 3m, "العميل طلب خصماً إضافياً");
                    rejected.DecisionNote = "الخصم يتجاوز حد المندوب";
                    rejected.DecidedAt = now;
                    var eastFresh = Order(reps[3], 6, DelegateOrderMode.PreSale, DelegateOrderStatus.Submitted, false, 2m, 3, 6m, "طلبية شرق عمّان");
                    var zarqaApproved = Order(reps[6], 12, DelegateOrderMode.PreSale, DelegateOrderStatus.Approved, false, 0m, 2, 5m, "توصيل قبل الظهر");
                    zarqaApproved.AssignedDistributorId = zarqaDriver.Id;
                    zarqaApproved.DecisionNote = "تم الاعتماد";
                    zarqaApproved.DecidedAt = now;
                    orders.AddRange(new[] { fresh, approved, vanSale, rejected, eastFresh, zarqaApproved });
                    _db.DelegateOrders.AddRange(orders);

                    var returned = units[0];
                    returns.Add(new DelegateReturn
                    {
                        EventId = Guid.NewGuid(),
                        DelegateId = preSeller.Id,
                        CustomerId = customers[0].Id,
                        Reason = "بضاعة تالفة",
                        ToVan = false,
                        Status = DelegateReturnStatus.Submitted,
                        Lines = new List<DelegateReturnLine>
                        {
                            new() { ProductId = returned.ProductId, ProductUnitId = returned.Id, Quantity = 1m, UnitPrice = returned.SalePrice, CreatedDate = now, UpdatedDate = now }
                        },
                        CreatedDate = now,
                        UpdatedDate = now
                    });
                    _db.DelegateReturns.AddRange(returns);
                    await _db.SaveChangesAsync();

                    // Van custody: load 20 of each product, then the van sale reserves what it sold.
                    DelegateVanMovement Movement(int productId, int unitId, decimal baseQty, DelegateVanMovementType type, int? reference, string note) => new()
                    {
                        VanWarehouseId = van.Id,
                        DelegateId = vanSeller.Id,
                        ProductId = productId,
                        ProductUnitId = unitId,
                        BaseQuantity = baseQty,
                        MovementType = type,
                        ReferenceId = reference,
                        Notes = note,
                        CreatedByUserId = _session.CurrentUserId,
                        CreatedDate = now,
                        UpdatedDate = now
                    };
                    foreach (var u in units)
                        movements.Add(Movement(u.ProductId, u.Id, 20m * Factor(u.QuantityPerUnit), DelegateVanMovementType.Load, null, "تحميل أول المدة"));
                    foreach (var line in vanSale.Lines)
                        movements.Add(Movement(line.ProductId, line.ProductUnitId,
                            -line.Quantity * Factor(units.First(u => u.Id == line.ProductUnitId).QuantityPerUnit),
                            DelegateVanMovementType.Sale, vanSale.Id, $"بيع طلبية {vanSale.Id}"));
                    _db.DelegateVanMovements.AddRange(movements);
                    await _db.SaveChangesAsync();
                }

                ids.Regions = newRegions.Select(x => x.Id).ToList();
                ids.Users = loginUsers.Select(x => x.Id).ToList();
                ids.Profiles = newProfiles.Select(x => x.Id).ToList();
                ids.Plans = planIsNew ? new List<int> { plan.Id } : new List<int>();
                ids.Warehouses = new List<int> { van.Id };
                ids.Customers = customers.Select(x => x.Id).ToList();
                ids.Delegates = delegates.Select(x => x.Id).ToList();
                ids.DelegateCustomers = links.Select(x => x.Id).ToList();
                ids.VanMovements = movements.Select(x => x.Id).ToList();
                ids.Orders = orders.Select(x => x.Id).ToList();
                ids.Collections = collections.Select(x => x.Id).ToList();
                ids.Visits = visits.Select(x => x.Id).ToList();
                ids.Returns = returns.Select(x => x.Id).ToList();
                ids.Targets = targets.Select(x => x.Id).ToList();

                var setting = await _db.AppSettings.FirstOrDefaultAsync(x => x.Key == SettingKey);
                if (setting == null)
                {
                    setting = new AppSetting { Key = SettingKey, Description = "Ids of the delegates demo data, used to delete it.", CreatedDate = now };
                    _db.AppSettings.Add(setting);
                }
                setting.Value = JsonSerializer.Serialize(ids);
                setting.UpdatedDate = now;
                await _db.SaveChangesAsync();
                await tx.CommitAsync();

                var message = "تمت الإضافة: 3 زونات و9 مناطق، 12 مندوباً (9 مبيعات، موزّعان، محصّل) لكل منهم حساب دخول للتلفون،"
                    + " 18 صيدلية ومستودع أدوية موزعة على المناطق، قوالب وخطة عمولة، خطوط سير، زيارات، تحصيلات وأهداف."
                    + $" كلمة مرور حسابات المناديب: {DefaultLoginPassword} (رقم الدخول يظهر في قائمة المستخدمين).";
                message += units.Count > 0
                    ? " وأضيفت 6 طلبيات ومرتجع ورصيد سيارة من أصنافك."
                    : " لم تُضف طلبيات ولا رصيد سيارة لعدم وجود أصناف بسعر بيع.";
                return Result<string>.Ok(message, message);
            }
            catch (Exception ex)
            {
                _db.ChangeTracker.Clear();
                return Result<string>.Fail("تعذرت إضافة البيانات التجريبية (تأكد من تطبيق ملفات SQL الخاصة بالمندوبين): " + (ex.InnerException?.Message ?? ex.Message));
            }
        }

        // =================== Delete ===================
        /// <summary>
        /// Works whatever the user did in between: rows he already deleted are skipped, edited rows are removed by id,
        /// and requests he added on the sample delegates/customers go with them. Anything that became an invoice or a
        /// voucher stays, together with its delegate and customer. Batched: one statement per kind of row.
        /// </summary>
        public async Task<Result<string>> DeleteAsync()
        {
            var ids = await LoadIdsAsync();
            if (ids == null) return Result<string>.Fail("لا توجد بيانات مضافة من هذا الزر للحذف.");
            _db.ChangeTracker.Clear();
            var d = ids.Delegates;
            var c = ids.Customers;
            var w = ids.Warehouses;
            var kept = new List<string>();
            try
            {
                _db.Database.SetCommandTimeout(180);

                // ---- Requests that never became an invoice or a voucher ----
                await _db.DelegateTargets.Where(x => ids.Targets.Contains(x.Id) || d.Contains(x.DelegateId)).ExecuteDeleteAsync();
                await _db.DelegateVisits.Where(x => ids.Visits.Contains(x.Id) || d.Contains(x.DelegateId) || c.Contains(x.CustomerId)).ExecuteDeleteAsync();

                var orders = await _db.DelegateOrders
                    .Where(x => (ids.Orders.Contains(x.Id) || d.Contains(x.DelegateId) || c.Contains(x.CustomerId)) && x.InvoiceId == null)
                    .Select(x => x.Id).ToListAsync();
                await _db.DelegateCollections
                    .Where(x => (ids.Collections.Contains(x.Id) || d.Contains(x.DelegateId) || c.Contains(x.CustomerId)
                                 || (x.OrderId != null && orders.Contains(x.OrderId.Value)))
                                && x.VoucherId == null && x.Status != DelegateCollectionStatus.Posted)
                    .ExecuteDeleteAsync();
                await _db.DelegateReturns
                    .Where(x => (ids.Returns.Contains(x.Id) || d.Contains(x.DelegateId) || c.Contains(x.CustomerId))
                                && x.ReturnInvoiceId == null && x.Status != DelegateReturnStatus.Approved)
                    .ExecuteDeleteAsync();
                await _db.DelegateVanMovements
                    .Where(x => x.ReferenceId != null && orders.Contains(x.ReferenceId.Value)
                                && (x.MovementType == DelegateVanMovementType.Sale || x.MovementType == DelegateVanMovementType.SaleReversal))
                    .ExecuteDeleteAsync();
                await _db.DelegateOrders.Where(x => orders.Contains(x.Id)).ExecuteDeleteAsync();
                // A real order that was only handed to a sample distributor goes back to "no distributor".
                await _db.DelegateOrders.Where(x => x.AssignedDistributorId != null && d.Contains(x.AssignedDistributorId.Value) && x.InvoiceId == null)
                    .ExecuteUpdateAsync(u => u.SetProperty(x => x.AssignedDistributorId, (int?)null));
                await _db.DelegateSettlements.Where(x => d.Contains(x.DelegateId) && x.Status == DelegateSettlementStatus.Submitted).ExecuteDeleteAsync();
                await _db.DelegateCustomers.Where(x => ids.DelegateCustomers.Contains(x.Id) || d.Contains(x.DelegateId) || c.Contains(x.CustomerId)).ExecuteDeleteAsync();

                // Van custody: removed as a whole, unless an invoiced van sale still relies on it.
                var vanStillUsed = await _db.DelegateVanMovements.AnyAsync(x => w.Contains(x.VanWarehouseId)
                    && (x.MovementType == DelegateVanMovementType.Sale || x.MovementType == DelegateVanMovementType.Return));
                if (!vanStillUsed)
                    await _db.DelegateVanMovements.Where(x => w.Contains(x.VanWarehouseId) || ids.VanMovements.Contains(x.Id)).ExecuteDeleteAsync();

                Note(kept, await _db.DelegateOrders.CountAsync(x => (d.Contains(x.DelegateId) || c.Contains(x.CustomerId)) && x.InvoiceId != null), "طلبية مفوترة");
                Note(kept, await _db.DelegateCollections.CountAsync(x => d.Contains(x.DelegateId) || c.Contains(x.CustomerId)), "تحصيل مرحّل بسند قبض");
                Note(kept, await _db.DelegateReturns.CountAsync(x => d.Contains(x.DelegateId) || c.Contains(x.CustomerId)), "مرتجع معتمد");

                // ---- Master data: only rows nothing points to any more ----
                var delegates = _db.Set<DelegateEntity>().IgnoreQueryFilters().Where(x => d.Contains(x.Id));
                await DeleteBatchAsync(d, id => _db.Set<DelegateEntity>().IgnoreQueryFilters().Where(x => x.Id == id),
                    delegates.Where(x =>
                        !_db.DelegateOrders.Any(o => o.DelegateId == x.Id || o.AssignedDistributorId == x.Id)
                        && !_db.DelegateCollections.Any(o => o.DelegateId == x.Id)
                        && !_db.DelegateReturns.Any(o => o.DelegateId == x.Id)
                        && !_db.DelegateSettlements.Any(o => o.DelegateId == x.Id)
                        && !_db.DelegateVanMovements.Any(o => o.DelegateId == x.Id)
                        && !_db.Set<Invoice>().Any(o => o.DelegateId == x.Id)));
                Note(kept, await delegates.CountAsync(), "مندوب عليه فواتير أو سندات");

                // Phone logins of the delegates that are gone (a kept delegate keeps its login).
                var logins = _db.Set<User>().Where(x => ids.Users.Contains(x.Id) && x.Role == UserRole.Delegate);
                await DeleteBatchAsync(ids.Users, id => _db.Set<User>().Where(x => x.Id == id && x.Role == UserRole.Delegate),
                    logins.Where(x => !_db.Set<DelegateEntity>().IgnoreQueryFilters().Any(o => o.UserId == x.Id)));

                var customers = _db.Set<User>().Where(x => c.Contains(x.Id) && CustomerRoles.Contains(x.Role));
                await DeleteBatchAsync(c, id => _db.Set<User>().Where(x => x.Id == id && CustomerRoles.Contains(x.Role)),
                    customers.Where(x =>
                        !_db.DelegateOrders.Any(o => o.CustomerId == x.Id)
                        && !_db.DelegateCollections.Any(o => o.CustomerId == x.Id)
                        && !_db.DelegateReturns.Any(o => o.CustomerId == x.Id)
                        && !_db.Set<Invoice>().Any(o => o.CustomerId == x.Id)));
                Note(kept, await customers.CountAsync(), "عميل عليه فواتير أو سندات");

                var allDelegates = _db.Set<DelegateEntity>().IgnoreQueryFilters();
                var vans = _db.Set<Warehouse>().Where(x => w.Contains(x.Id));
                await DeleteBatchAsync(w, id => _db.Set<Warehouse>().Where(x => x.Id == id),
                    vans.Where(x => !allDelegates.Any(o => o.VanWarehouseId == x.Id) && !_db.DelegateVanMovements.Any(o => o.VanWarehouseId == x.Id)));
                var plans = _db.DelegateCommissionPlans.Where(x => ids.Plans.Contains(x.Id));
                await DeleteBatchAsync(ids.Plans, id => _db.DelegateCommissionPlans.Where(x => x.Id == id),
                    plans.Where(x => !allDelegates.Any(o => o.CommissionPlanId == x.Id)));
                var profiles = _db.DelegateProfiles.IgnoreQueryFilters().Where(x => ids.Profiles.Contains(x.Id));
                await DeleteBatchAsync(ids.Profiles, id => _db.DelegateProfiles.IgnoreQueryFilters().Where(x => x.Id == id),
                    profiles.Where(x => !allDelegates.Any(o => o.ProfileId == x.Id)));
                // Region links of the delegates that were deleted go with them (database cascade); a kept delegate keeps its regions.
                await _db.DelegateRegions.Where(x => d.Contains(x.DelegateId) && !allDelegates.Any(o => o.Id == x.DelegateId)).ExecuteDeleteAsync();
                var regions = _db.SalesRegions.IgnoreQueryFilters().Where(x => ids.Regions.Contains(x.Id));
                var freeRegions = regions.Where(x => !allDelegates.Any(o => o.RegionId == x.Id)
                    && !_db.DelegateRegions.Any(o => o.RegionId == x.Id)
                    && !_db.Set<User>().Any(o => o.SalesRegionId == x.Id)
                    && !_db.SalesRegions.IgnoreQueryFilters().Any(o => o.ParentId == x.Id));
                // Regions under a zone first, then the zones that are left without regions.
                await DeleteBatchAsync(ids.Regions, id => _db.SalesRegions.IgnoreQueryFilters().Where(x => x.Id == id && x.ParentId != null),
                    freeRegions.Where(x => x.ParentId != null));
                await DeleteBatchAsync(ids.Regions, id => _db.SalesRegions.IgnoreQueryFilters().Where(x => x.Id == id),
                    freeRegions);
                Note(kept, await vans.CountAsync() + await plans.CountAsync() + await profiles.CountAsync() + await regions.CountAsync(),
                    "منطقة/قالب/خطة/سيارة ما زالت مستخدمة");

                // What is left is now ordinary data the user decided to keep.
                await _db.AppSettings.Where(x => x.Key == SettingKey).ExecuteDeleteAsync();

                var message = kept.Count == 0
                    ? "تم حذف كل البيانات المضافة."
                    : "تم الحذف. بقي ما صدرت عليه فواتير أو سندات ويُعامل الآن كبيانات عادية: " + string.Join("، ", kept) + ".";
                return Result<string>.Ok(message, message);
            }
            catch (Exception ex)
            {
                return Result<string>.Fail("تعذر إكمال الحذف، ويمكنك إعادة المحاولة: " + (ex.InnerException?.Message ?? ex.Message));
            }
            finally
            {
                _db.Database.SetCommandTimeout(null);
            }
        }

        private static void Note(List<string> kept, int count, string label)
        {
            if (count > 0) kept.Add($"{count} {label}");
        }

        /// <summary>
        /// One statement for the whole batch. If a foreign key we did not check blocks it, fall back to row by row
        /// so one referenced row does not keep the others.
        /// </summary>
        private static async Task DeleteBatchAsync<T>(IReadOnlyCollection<int> ids, Func<int, IQueryable<T>> single, IQueryable<T> batch) where T : class
        {
            if (ids.Count == 0) return;
            try
            {
                await batch.ExecuteDeleteAsync();
            }
            catch (Exception)
            {
                foreach (var id in ids)
                {
                    try { await single(id).ExecuteDeleteAsync(); }
                    catch (Exception) { /* still referenced: it stays */ }
                }
            }
        }
    }
}
