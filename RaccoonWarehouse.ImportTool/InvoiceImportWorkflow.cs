using System.Data;
using System.Globalization;
using System.Text.Json;
using AutoMapper;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using RaccoonWarehouse.Application.Helper;
using RaccoonWarehouse.Application.Service.Accounting;
using RaccoonWarehouse.Application.Service.Audit;
using RaccoonWarehouse.Application.Service.FinancialTransactions;
using RaccoonWarehouse.Application.Service.Invoices;
using RaccoonWarehouse.Application.Service.Modules;
using RaccoonWarehouse.Application.Service.Permissions;
using RaccoonWarehouse.Application.Service.Sales;
using RaccoonWarehouse.Application.Service.Settings;
using RaccoonWarehouse.Application.Service.Stocks;
using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Data.Repository;
using RaccoonWarehouse.Domain.Accounting.Enums;
using RaccoonWarehouse.Domain.Accounting.JournalEntries;
using RaccoonWarehouse.Domain.Accounting.Operations;
using RaccoonWarehouse.Domain.Cashiers;
using RaccoonWarehouse.Domain.Cashiers.DTOs;
using RaccoonWarehouse.Domain.Categories;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.FinancialTransactions;
using RaccoonWarehouse.Domain.FinancialTransactions.DTOs;
using RaccoonWarehouse.Domain.InvoiceLines.DTOs;
using RaccoonWarehouse.Domain.Invoices;
using RaccoonWarehouse.Domain.Invoices.DTOs;
using RaccoonWarehouse.Domain.Products;
using RaccoonWarehouse.Domain.ProductUnits;
using RaccoonWarehouse.Domain.StockTransactions;
using RaccoonWarehouse.Domain.SubCategories;
using RaccoonWarehouse.Domain.Units;
using RaccoonWarehouse.Domain.Users;
using RaccoonWarehouse.Domain.Users.DTOs;
using RaccoonWarehouse.Domain.Warehouses;

namespace RaccoonWarehouse.ImportTool;

internal sealed class InvoiceImportWorkflow(ApplicationDbContext db, IMapper mapper, InvoiceService invoices,
    StockService stock, AccountingService accounting, FinancialTransactionService financial, UOW uow, UserSession userSession)
{
    internal sealed record Request(bool Purchases, int Actor, Header[] Invoices, Line[] Lines, Payment[] Payments);
    internal sealed record Header(int Row, string Number, DateTime Date, string Party, string Warehouse, DateTime? DueDate,
        decimal Discount, string Reference, string Notes, decimal NetTotal, bool CostPriceIncludesTax, string CashierSession);
    internal sealed record Line(string Number, string Code, string Name, string[] Barcodes, decimal Quantity, decimal Bonus,
        decimal Price, decimal? SalePrice, decimal Discount, decimal? TaxRate, DateTime? Expiry);
    internal sealed record Payment(string Number, string Method, decimal Amount);
    internal sealed record Outcome(int Row, string Number, string State, string? Detail = null);

    private static readonly StringComparer Keys = StringComparer.OrdinalIgnoreCase;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static async Task<int> RunAsync(bool commit)
    {
        try
        {
            var request = await JsonSerializer.DeserializeAsync<Request>(Console.OpenStandardInput(), Json)
                ?? throw new InvalidDataException("Missing invoice batch.");
            var connection = Environment.GetEnvironmentVariable("ROCCOPOS_CONNECTION_STRING");
            if (string.IsNullOrWhiteSpace(connection) || request.Invoices.Length is < 1 or > 10000 ||
                request.Invoices.Select(i => i.Number).Distinct(Keys).Count() != request.Invoices.Length)
                throw new InvalidDataException("Invalid invoice batch or ERP connection.");
            var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlServer(connection).Options;
            await using var db = new ApplicationDbContext(options);
            var actor = request.Actor > 0
                ? await db.Set<User>().AsNoTracking().SingleOrDefaultAsync(u => u.Id == request.Actor)
                : null;
            if (commit && actor?.Role != UserRole.Admin)
                throw new InvalidOperationException("Invoice import requires an ERP administrator.");
            var mapping = new MapperConfiguration(c => c.AddProfile<MappingProfile>()).CreateMapper();
            using var uow = new UOW(db, mapping);
            var session = new UserSession();
            if (actor != null) session.SetCurrentUser(mapping.Map<UserReadDto>(actor));
            var services = new ServiceCollection().AddScoped(_ => new ApplicationDbContext(options));
            await using var provider = services.BuildServiceProvider();
            var scopes = provider.GetRequiredService<IServiceScopeFactory>();
            var permission = new PermissionService(scopes, new ModuleStateStore(scopes));
            if (commit && !request.Purchases) await permission.LoadForUserAsync(actor!.Id);
            var accounting = new AccountingService(db, uow, mapping, new CurrencyService(db));
            var workflow = new InvoiceImportWorkflow(db, mapping, new InvoiceService(db, uow, mapping, accounting),
                new StockService(db, uow, mapping, accounting, new InventoryCostingSettingsService(db)), accounting,
                new FinancialTransactionService(db, uow, mapping, session, accounting, permission), uow, session);
            var result = await workflow.RunBatch(request, commit);
            await JsonSerializer.SerializeAsync(Console.OpenStandardOutput(), result, Json);
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.GetType().Name);
            return 2;
        }
    }

    private async Task<List<Outcome>> RunBatch(Request request, bool commit)
    {
        var lines = request.Lines.ToLookup(l => l.Number, Keys);
        var payments = request.Payments.ToLookup(p => p.Number, Keys);
        var results = new List<Outcome>();
        foreach (var header in request.Invoices)
        {
            db.ChangeTracker.Clear();
            try
            {
                if (!commit)
                {
                    results.Add(await Assess(request.Purchases, header, lines[header.Number].ToArray(), payments[header.Number].ToArray(), false));
                    continue;
                }
                // Lock the number lookup and all posting steps together, including POS writes
                // going through EF against the same invoice-number key.
                await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
                await db.Database.ExecuteSqlRawAsync("""
                    DECLARE @result int;
                    EXEC @result = sys.sp_getapplock @Resource=N'ROCCOPOS.InvoiceImport', @LockMode=N'Exclusive',
                        @LockOwner=N'Transaction', @LockTimeout=10000;
                    IF @result < 0 THROW 51000, 'Unable to lock invoice import.', 1;
                    """);
                var outcome = await Assess(request.Purchases, header, lines[header.Number].ToArray(), payments[header.Number].ToArray(), true);
                if (outcome.State is "created" or "repaired") await transaction.CommitAsync();
                results.Add(outcome);
            }
            catch (InvalidDataException ex) { results.Add(new(header.Row, header.Number, "conflict", ex.Message)); }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.GetType().Name);
                results.Add(new(header.Row, header.Number, "failed", "تعذر تأكيد الفاتورة. أعد المعاينة للتحقق من حالتها."));
            }
        }
        return results;
    }

    private async Task<Outcome> Assess(bool purchase, Header header, Line[] rows, Payment[] payments, bool commit)
    {
        var type = purchase ? InvoiceType.Purchase : InvoiceType.Sale;
        if (rows.Length == 0 || header.NetTotal <= 0 || payments.Sum(p => p.Amount) != header.NetTotal)
            throw Invalid("تحقق من أسطر الفاتورة ومجموع الدفع.");
        var allocations = payments.GroupBy(p => ParsePayment(p.Method)).Select(group => new InvoicePaymentWriteDto
        {
            PaymentType = group.Key, Amount = group.Sum(p => p.Amount), CreatedDate = header.Date, UpdatedDate = header.Date
        }).Where(p => p.Amount > 0).ToList();
        if (allocations.Any(p => p.PaymentType == PaymentType.Check))
            throw Invalid("فاتورة الشيك تحتاج بيانات الشيك في ROCCOPOS.");
        var candidates = await db.Set<Invoice>().AsNoTracking().Include(i => i.InvoiceLines).Include(i => i.Payments)
            .AsSplitQuery().Where(i => i.InvoiceNumber == header.Number ||
                (!purchase && i.FalconInvoiceNumber == header.Number)).Take(2).ToListAsync();
        if (candidates.Count > 1 || (candidates.Count == 1 && candidates[0].InvoiceType != type))
            throw Invalid("الرقم مرتبط بفاتورة أخرى أو بأكثر من فاتورة.");
        var existing = candidates.SingleOrDefault();
        var warehouse = await FindWarehouse(header.Warehouse);
        if (existing != null && existing.Status is not (InvoiceStatus.Draft or InvoiceStatus.OnHold) && existing.InvoiceType == type &&
            existing.IsPOS != !purchase) throw Invalid("نوع الفاتورة الموجودة لا يطابق المصدر.");
        var party = await FindParty(header.Party, purchase, commit && existing == null);
        if (!purchase && party == null && (header.Party.Length > 0 || allocations.Any(p => p.PaymentType == PaymentType.Credit)))
            throw Invalid("العميل غير موجود.");
        if (purchase && party == null && (existing != null || int.TryParse(header.Party, out _)))
            throw Invalid("المورد غير موجود.");
        var session = purchase ? null : await FindSession(header, warehouse);
        if (existing == null && !purchase &&
            (!int.TryParse(header.Number, NumberStyles.None, CultureInfo.InvariantCulture, out var posNumber) || posNumber is < 100 or > 99999))
            throw Invalid("رقم فاتورة نقطة البيع يجب أن يتكوّن من 3 إلى 5 أرقام.");

        var lines = new List<InvoiceLineWriteDto>();
        var catalog = await LoadProducts(rows);
        foreach (var row in rows)
        {
            var (product, unit) = await ResolveProduct(row, catalog, purchase, commit && existing == null, party?.Id);
            if (product == null || unit == null)
            {
                if (purchase && existing == null && !commit && row.Name.Length > 0) continue;
                throw Invalid("تعذرت مطابقة الصنف أو وحدة الفاتورة.");
            }
            if (!purchase && unit.AllowFractionalSale && row.Quantity != decimal.Truncate(row.Quantity))
                throw Invalid("بيع أجزاء العلبة يحتاج إدخال الكمية بصيغة نقطة البيع المعتمدة.");
            var factor = unit.QuantityPerUnit > 0 ? unit.QuantityPerUnit : 1m;
            lines.Add(new InvoiceLineWriteDto
            {
                ProductId = product.Id, ProductUnitId = unit.Id, Quantity = row.Quantity, FreeQuantity = row.Bonus,
                QuantityPerUnitSnapshot = factor, BaseQuantity = row.Quantity * factor, UnitPrice = row.Price,
                UnitCost = purchase ? row.Price : unit.PurchasePrice, SalePrice = row.SalePrice ?? unit.SalePrice,
                LineDiscountAmount = row.Discount, TaxRate = row.TaxRate ?? product.TaxRate ?? 0,
                TaxExempt = row.TaxRate.HasValue ? row.TaxRate.Value == 0 : product.TaxExempt == true,
                ExpiryDate = row.Expiry ?? default, CreatedDate = header.Date, UpdatedDate = header.Date
            });
        }

        var dto = new InvoiceWriteDto
        {
            InvoiceNumber = existing?.InvoiceNumber ?? header.Number, InvoiceType = type, WarehouseId = warehouse.Id,
            SupplierId = purchase ? party?.Id : null, CustomerId = purchase ? null : party?.Id, IsPOS = !purchase,
            CasherId = session?.CashierId, CashierSessionId = session?.Id, CreatedBy = userSession.CurrentUserId,
            UpdatedBy = userSession.CurrentUserId, DocumentDate = header.Date, DueDate = header.DueDate,
            CreatedDate = header.Date, ClosedAt = purchase ? null : header.Date, OpenedAt = purchase ? null : header.Date,
            DiscountAmount = header.Discount, TotalAmount = header.NetTotal, CostPriceIncludesTax = header.CostPriceIncludesTax,
            Notes = header.Notes, AllowMissingPurchaseExpiry = purchase, Status = purchase ? InvoiceStatus.Posted : InvoiceStatus.Completed,
            Payments = allocations, PaymentType = allocations[0].PaymentType, InvoiceLines = lines
        };

        if (existing != null)
        {
            if (existing.Status is InvoiceStatus.Draft or InvoiceStatus.OnHold)
            {
                if (purchase || existing.IsPOS != true || existing.CasherId != session?.CashierId ||
                    existing.CashierSessionId != session?.Id || existing.WarehouseId != warehouse.Id ||
                    !SameLines(existing, lines, purchase) || await HasSideEffects(existing.Id))
                    throw Invalid("المسودة الموجودة لا تطابق الملف أو لها آثار ترحيل تحتاج مراجعة.");
                if (!commit) return new(header.Row, header.Number, "incomplete");
                dto.Id = existing.Id;
            }
            else
            {
                if (existing.Status is not (null or InvoiceStatus.Completed or InvoiceStatus.Posted) ||
                    existing.IsInsuranceSale || existing.WarehouseId != dto.WarehouseId ||
                    existing.SupplierId != dto.SupplierId || existing.CustomerId != dto.CustomerId ||
                    (!purchase && (existing.IsPOS != true || existing.CashierSessionId != dto.CashierSessionId)) ||
                    (existing.DocumentDate ?? existing.CreatedDate).Date != header.Date.Date ||
                    existing.TotalAmount != header.NetTotal || (existing.DiscountAmount ?? 0m) != header.Discount ||
                    !SameLines(existing, lines, purchase) || !SamePayments(existing, allocations))
                    throw Invalid("بيانات الفاتورة الموجودة تختلف عن الملف.");

                var stored = mapper.Map<InvoiceWriteDto>(existing);
                stored.InvoiceLines = existing.InvoiceLines!.Select(line => mapper.Map<InvoiceLineWriteDto>(line)).ToList();
                stored.Payments = allocations;
                stored.Status ??= dto.Status;
                var remaining = await MissingStock(stored, purchase);
                var pendingPayments = await MissingPayments(stored, purchase);
                var activeEntries = await db.Set<JournalEntry>().AsNoTracking()
                    .Where(e => e.ReferenceType == "Invoice" && e.ReferenceId == existing.Id && e.Status != JournalEntryStatus.Reversed)
                    .Select(e => e.Status).ToListAsync();
                if (activeEntries.Count > 1 || activeEntries.Any(e => e != JournalEntryStatus.Posted))
                    throw Invalid("قيد الفاتورة الموجود يحتاج مراجعة.");
                var needsJournal = activeEntries.Count == 0;
                if (remaining.Count == 0 && pendingPayments.Count == 0 && !needsJournal)
                    return new(header.Row, header.Number, "complete");
                if (!commit) return new(header.Row, header.Number, "incomplete");
                if (needsJournal)
                {
                    var posted = await accounting.PostInvoiceEntryAsync(stored);
                    if (!posted.Success) throw Invalid(posted.Message);
                }
                if (remaining.Count > 0)
                {
                    var movement = await stock.PostMovementsAsync(remaining);
                    if (!movement.Success) throw Invalid(movement.Message);
                }
                foreach (var missing in pendingPayments)
                    await PostPayment(stored, purchase, missing);
                return new(header.Row, header.Number, "repaired");
            }
        }

        if (!commit) return new(header.Row, header.Number, "new");
        if (purchase)
        {
            var saved = await invoices.CreateAsync(dto);
            if (!saved.Success || saved.Data == null) throw Invalid(saved.Message);
            VerifyTotal(header.NetTotal, saved.Data.TotalAmount);
            var movement = await stock.PostMovementsAsync(Movements(saved.Data, true));
            if (!movement.Success) throw Invalid(movement.Message);
            foreach (var payment in allocations.Where(p => p.PaymentType != PaymentType.Credit))
                await PostPayment(saved.Data, true, payment);
        }
        else
        {
            dto.InvoiceLines = await AllocateSale(lines);
            var posting = new InlineSalePosting(new AccountingOperationService(uow), financial, header.Date, dto);
            var checkout = new SaleCheckoutService(invoices, stock, financial, posting, uow,
                new AuditLogService(NullLogger<AuditLogService>.Instance, userSession, db));
            var result = await checkout.CompleteAsync(new SaleCheckoutRequest
            {
                Invoice = dto, Session = session!,
                StockMovementsFactory = id => Movements(dto, false, id)
            });
            if (!result.Success || result.Data == null) throw Invalid(result.Message);
            VerifyTotal(header.NetTotal, result.Data.SavedInvoice.TotalAmount);
            dto.Id = result.Data.SavedInvoice.Id;
            var journal = await accounting.PostInvoiceEntryAsync(dto);
            if (!journal.Success) throw Invalid(journal.Message);
        }
        var entity = await db.Set<Invoice>().SingleAsync(i => i.Id == dto.Id);
        entity.ReferenceNumber = string.IsNullOrWhiteSpace(header.Reference) ? null : header.Reference;
        entity.BranchId = warehouse.BranchId;
        await db.SaveChangesAsync();
        return new(header.Row, header.Number, existing == null ? "created" : "repaired");
    }

    private async Task<List<InvoiceLineWriteDto>> AllocateSale(List<InvoiceLineWriteDto> lines)
    {
        var allocations = await stock.AllocateOutgoingAsync(lines.Select((line, index) => new StockAllocationRequestDto
        {
            RequestIndex = index, ProductId = line.ProductId, ProductUnitId = line.ProductUnitId, Quantity = line.Quantity
        }));
        if (!allocations.Success || allocations.Data == null) throw Invalid(allocations.Message);
        var result = new List<InvoiceLineWriteDto>();
        foreach (var group in allocations.Data.GroupBy(a => a.RequestIndex))
        {
            var source = lines[group.Key];
            var remainingDiscount = source.LineDiscountAmount;
            var remainingQuantity = source.Quantity;
            foreach (var a in group)
            {
                if (source.ExpiryDate != default && source.ExpiryDate.Date != a.ExpiryDate?.Date)
                    throw Invalid("صلاحية سطر البيع تختلف عن الدفعة المختارة من المخزون.");
                var discount = remainingQuantity == a.Quantity ? remainingDiscount :
                    Math.Min(remainingDiscount, Math.Round(source.LineDiscountAmount * a.Quantity / source.Quantity, 6));
                result.Add(new InvoiceLineWriteDto
                {
                    ProductId = source.ProductId, ProductUnitId = source.ProductUnitId, PreferredStockLotId = a.StockLotId,
                    Quantity = a.Quantity, QuantityPerUnitSnapshot = a.QuantityPerUnitSnapshot, BaseQuantity = a.BaseQuantity,
                    UnitPrice = source.UnitPrice, UnitCost = a.PurchasePrice, PurchaseAcquisitionCost =
                        a.HasAllocatedPurchaseCost ? Math.Round(a.Quantity * a.PurchasePrice, 6) : null,
                    LineDiscountAmount = discount, TaxExempt = source.TaxExempt, TaxRate = source.TaxRate,
                    ExpiryDate = a.ExpiryDate ?? default, CreatedDate = source.CreatedDate, UpdatedDate = source.UpdatedDate
                });
                remainingDiscount -= discount;
                remainingQuantity -= a.Quantity;
            }
            if (remainingQuantity != 0) throw Invalid("تعذر تخصيص كامل كمية سطر البيع.");
        }
        return result;
    }

    private async Task<List<StockMovementPostDto>> MissingStock(InvoiceWriteDto invoice, bool purchase)
    {
        var expected = Movements(invoice, purchase).GroupBy(m =>
            (m.ProductId, m.ProductUnitId, m.ExpiryDate, m.UnitPrice)).ToDictionary(g => g.Key, g => g.ToList());
        var movements = await db.Set<StockTransaction>().AsNoTracking().Where(m => m.InvoiceId == invoice.Id &&
            m.TransactionType == (purchase ? TransactionType.Purchase : TransactionType.Sale)).ToListAsync();
        var posted = movements.GroupBy(m => (m.ProductId, m.ProductUnitId, m.ExpiryDate, m.UnitPrice))
            .ToDictionary(g => g.Key, g => g.Sum(m => Math.Abs(m.BaseQuantity == 0 ? m.Quantity : m.BaseQuantity)));
        if (posted.Keys.Any(key => !expected.ContainsKey(key)))
            throw Invalid("حركات المخزون الموجودة تختلف عن أسطر الفاتورة.");
        var missing = new List<StockMovementPostDto>();
        foreach (var (key, group) in expected)
        {
            var target = group.Sum(m => Math.Abs(m.BaseQuantity));
            var actual = posted.GetValueOrDefault(key);
            if (actual == target) continue;
            if (actual > 0) throw Invalid("حركة مخزون منفّذة جزئياً ضمن سطر واحد وتحتاج مطابقة دفعات.");
            missing.AddRange(group);
        }
        return missing;
    }

    private async Task<List<InvoicePaymentWriteDto>> MissingPayments(InvoiceWriteDto invoice, bool purchase)
    {
        var expected = invoice.Payments!.Where(p => p.PaymentType != PaymentType.Credit).ToDictionary(p => Method(p.PaymentType));
        var source = purchase ? FinancialSourceType.PurchaseInvoice : FinancialSourceType.PosSaleInvoice;
        var posted = await db.Set<FinancialTransaction>().AsNoTracking()
            .Where(f => f.SourceType == source && (f.SourceId == invoice.Id || f.InvoiceId == invoice.Id)).ToListAsync();
        foreach (var group in posted.GroupBy(f => f.Method))
        {
            if (group.Count() != 1 || !expected.TryGetValue(group.Key, out var payment) ||
                group.First().Status != FinancialTransactionStatus.Posted || group.First().Amount != payment.Amount ||
                group.First().Direction != (purchase ? TransactionDirection.Out : TransactionDirection.In))
                throw Invalid("الحركات المالية الموجودة تختلف عن توزيع الدفع.");
            expected.Remove(group.Key);
        }
        if (expected.Count > 0) await EnsureNoQueuedOperation(invoice.Id, "InvoiceFinancial");
        return expected.Values.ToList();
    }

    private async Task<bool> HasSideEffects(int id) =>
        await db.Set<StockTransaction>().AnyAsync(x => x.InvoiceId == id) ||
        await db.Set<FinancialTransaction>().AnyAsync(x => x.InvoiceId == id ||
            (x.SourceType == FinancialSourceType.PosSaleInvoice && x.SourceId == id)) ||
        await db.Set<JournalEntry>().AnyAsync(x => x.ReferenceType == "Invoice" && x.ReferenceId == id) ||
        await db.Set<AccountingOperation>().AnyAsync(x => x.ReferenceId == id &&
            (x.ReferenceType == "Invoice" || x.ReferenceType == "InvoiceFinancial"));

    private async Task EnsureNoQueuedOperation(int id, string kind)
    {
        if (await db.Set<AccountingOperation>().AnyAsync(o => o.ReferenceType == kind && o.ReferenceId == id))
            throw Invalid("هناك مهمة ترحيل مسجلة للفاتورة. راجع حالتها في شاشة الترحيل في ROCCOPOS.");
    }

    private async Task PostPayment(InvoiceWriteDto invoice, bool purchase, InvoicePaymentWriteDto payment)
    {
        var posted = await financial.PostAsync(new FinancialPostDto
        {
            Direction = purchase ? TransactionDirection.Out : TransactionDirection.In, Method = Method(payment.PaymentType),
            Amount = payment.Amount, TransactionDate = invoice.DocumentDate ?? invoice.CreatedDate,
            SourceType = purchase ? FinancialSourceType.PurchaseInvoice : FinancialSourceType.PosSaleInvoice,
            SourceId = invoice.Id, CashierSessionId = invoice.CashierSessionId, CashierId = invoice.CasherId,
            SupplierId = invoice.SupplierId, CustomerId = invoice.CustomerId, Notes = $"Invoice #{invoice.InvoiceNumber}"
        });
        if (!posted.Success) throw Invalid(posted.Message);
    }

    private static IEnumerable<StockMovementPostDto> Movements(InvoiceWriteDto invoice, bool purchase, int? id = null)
    {
        foreach (var line in invoice.InvoiceLines!)
        {
            yield return Movement(line.Quantity, false);
            if (purchase && line.FreeQuantity > 0) yield return Movement(line.FreeQuantity, true);

            StockMovementPostDto Movement(decimal quantity, bool bonus)
            {
                var factor = line.QuantityPerUnitSnapshot > 0 ? line.QuantityPerUnitSnapshot : 1m;
                return new StockMovementPostDto
                {
                    ProductId = line.ProductId, ProductUnitId = line.ProductUnitId, StockLotId = line.PreferredStockLotId,
                    Quantity = purchase ? quantity : -quantity, QuantityPerUnitSnapshot = factor,
                    BaseQuantity = (purchase ? quantity : -quantity) * factor,
                    UnitPrice = bonus ? 0m : line.UnitPrice, PurchasePrice = bonus ? 0m : line.UnitCost,
                    SalePrice = purchase ? line.SalePrice : line.UnitPrice,
                    PurchaseAcquisitionCost = bonus ? null : line.PurchaseAcquisitionCost,
                    SourcePurchaseLineId = purchase && line.Id > 0 ? line.Id : null,
                    ExpiryDate = line.ExpiryDate == default ? null : line.ExpiryDate,
                    TransactionType = purchase ? TransactionType.Purchase : TransactionType.Sale,
                    InvoiceId = id ?? invoice.Id, CasherId = invoice.CasherId, CashierSessionId = invoice.CashierSessionId,
                    CustomerId = invoice.CustomerId, TransactionDate = invoice.DocumentDate ?? invoice.CreatedDate,
                    ReferenceNumber = invoice.InvoiceNumber, UpdateCatalogAverageCost = purchase && !bonus
                };
            }
        }
    }

    private static bool SameLines(Invoice existing, IEnumerable<InvoiceLineWriteDto> proposed, bool purchase)
    {
        var stored = existing.InvoiceLines!.GroupBy(l => (l.ProductId, l.ProductUnitId, l.UnitPrice, l.TaxRate, Expiry: purchase ? l.ExpiryDate.Date : default))
            .ToDictionary(g => g.Key, g => (g.Sum(l => l.Quantity), g.Sum(l => l.FreeQuantity), g.Sum(l => l.LineDiscountAmount)));
        var inputs = proposed.GroupBy(l => (l.ProductId, l.ProductUnitId, l.UnitPrice, l.TaxRate, Expiry: purchase ? l.ExpiryDate.Date : default))
            .ToDictionary(g => g.Key, g => (g.Sum(l => l.Quantity), g.Sum(l => l.FreeQuantity), g.Sum(l => l.LineDiscountAmount)));
        return stored.Count == inputs.Count && stored.All(pair => inputs.TryGetValue(pair.Key, out var value) && pair.Value == value);
    }

    private static bool SamePayments(Invoice existing, List<InvoicePaymentWriteDto> proposed)
    {
        var expected = proposed.ToDictionary(p => p.PaymentType, p => p.Amount);
        var stored = existing.Payments!.Where(p => p.Amount > 0).GroupBy(p => p.PaymentType)
            .ToDictionary(g => g.Key, g => g.Sum(p => p.Amount));
        if (stored.Count == 0 && existing.PaymentType.HasValue) stored.Add(existing.PaymentType.Value, existing.TotalAmount);
        return stored.Count == expected.Count && stored.All(pair => expected.TryGetValue(pair.Key, out var amount) && amount == pair.Value);
    }

    private async Task<List<Product>> LoadProducts(Line[] rows)
    {
        var codes = rows.Select(row => long.TryParse(row.Code, out var code) ? (long?)code : null).Where(code => code.HasValue).Distinct().ToList();
        var barcodes = rows.SelectMany(row => row.Barcodes).Select(BarcodeKey).Distinct().ToList();
        return await db.Set<Product>().Include(p => p.ProductUnits!).ThenInclude(u => u.Barcodes)
            .Where(p => !p.IsDeleted && (codes.Contains(p.ITEMCODE) ||
                p.ProductUnits!.Any(u => (u.AlternateBarcode != null && barcodes.Contains(u.AlternateBarcode)) ||
                    u.Barcodes.Any(b => barcodes.Contains(b.NormalizedBarcode) || barcodes.Contains(b.Barcode)))))
            .AsSplitQuery().ToListAsync();
    }

    private async Task<(Product?, ProductUnit?)> ResolveProduct(Line row, List<Product> catalog, bool purchase, bool update, int? supplierId)
    {
        var barcodes = row.Barcodes.Where(s => !string.IsNullOrWhiteSpace(s)).Select(BarcodeKey).Distinct(Keys).ToArray();
        var code = long.TryParse(row.Code, out var n) ? (long?)n : null;
        bool HasBarcode(ProductUnit unit, string barcode) =>
            (!string.IsNullOrWhiteSpace(unit.AlternateBarcode) && Keys.Equals(BarcodeKey(unit.AlternateBarcode), barcode)) ||
            unit.Barcodes.Any(b => Keys.Equals(b.NormalizedBarcode, barcode) || Keys.Equals(BarcodeKey(b.Barcode), barcode));
        var matches = catalog.Where(p => (code.HasValue && p.ITEMCODE == code) ||
            p.ProductUnits!.Any(u => barcodes.Any(b => HasBarcode(u, b)))).Take(2).ToArray();
        if (matches.Length > 1) throw Invalid("الكود والباركودات تشير إلى أصناف مختلفة.");
        var product = matches.SingleOrDefault();
        if (product == null)
        {
            if (!purchase || !update || row.Name.Length == 0) return (null, null);
            var category = await db.Set<SubCategory>().SingleOrDefaultAsync(c => c.Name == "عامة");
            if (category == null)
            {
                var parent = await db.Set<Category>().SingleOrDefaultAsync(c => c.Name == "عامة")
                    ?? new Category { Name = "عامة", CreatedDate = DateTime.Now, UpdatedDate = DateTime.Now };
                category = new SubCategory { Name = "عامة", ParentCategory = parent, CreatedDate = DateTime.Now, UpdatedDate = DateTime.Now };
            }
            var units = await db.Set<Unit>().SingleOrDefaultAsync(u => u.Name == "علبة")
                ?? new Unit { Name = "علبة", CreatedDate = DateTime.Now, UpdatedDate = DateTime.Now };
            product = new Product
            {
                Name = row.Name, ITEMCODE = code, SubCategory = category, SupplierId = supplierId,
                TaxRate = row.TaxRate, TaxExempt = row.TaxRate == 0, Status = ProductStatus.InStock,
                CreatedDate = DateTime.Now, UpdatedDate = DateTime.Now,
                ProductUnits = new List<ProductUnit>
                {
                    new() { Unit = units, QuantityPerUnit = 1, IsBaseUnit = true, IsDefaultSaleUnit = true,
                        IsDefaultPurchaseUnit = true, PurchasePrice = row.Price, SalePrice = row.SalePrice ?? row.Price,
                        CreatedDate = DateTime.Now, UpdatedDate = DateTime.Now }
                }
            };
            db.Set<Product>().Add(product);
            catalog.Add(product);
        }
        var matchingUnits = product.ProductUnits!.Where(u => barcodes.Any(b => HasBarcode(u, b))).Take(2).ToArray();
        if (matchingUnits.Length > 1) throw Invalid("الباركودات تشير إلى وحدات مختلفة للصنف.");
        var unit = matchingUnits.SingleOrDefault() ?? product.ProductUnits!
            .OrderByDescending(u => purchase ? u.IsDefaultPurchaseUnit : u.IsDefaultSaleUnit).ThenByDescending(u => u.IsBaseUnit)
            .ThenBy(u => u.Id).FirstOrDefault();
        if (!purchase || !update || unit == null) return (product, unit);
        if (row.Name.Length > 0) product.Name = row.Name;
        if (row.SalePrice.HasValue)
        {
            var saleUnit = product.ProductUnits!.FirstOrDefault(u => u.IsDefaultSaleUnit) ?? unit;
            saleUnit.SalePrice = row.SalePrice.Value;
        }
        foreach (var barcode in row.Barcodes.Where(b => !product.ProductUnits!.Any(u => HasBarcode(u, BarcodeKey(b)))))
            unit.Barcodes.Add(new ProductUnitBarcode { Barcode = barcode, NormalizedBarcode = BarcodeKey(barcode),
                CreatedDate = DateTime.Now, UpdatedDate = DateTime.Now });
        await db.SaveChangesAsync();
        return (product, unit);
    }

    private async Task<CashierSessionReadDto> FindSession(Header header, Warehouse warehouse)
    {
        var key = header.CashierSession;
        if (string.IsNullOrWhiteSpace(key)) throw Invalid("حدد جلسة الكاشير المرتبطة بتاريخ فاتورة البيع.");
        var id = int.TryParse(key, out var parsed) ? parsed : -1;
        var rows = await db.Set<CashierSession>().AsNoTracking().Where(s => s.Id == id || s.SessionNumber == key).Take(2).ToListAsync();
        var session = rows.Count == 1 ? rows[0] : null;
        if (session == null || session.SettlementLocked || session.BranchId != warehouse.BranchId ||
            session.OpenedAt > header.Date || session.ClosedAt < header.Date)
            throw Invalid("جلسة الكاشير لا تطابق التاريخ والمستودع أو تسويتها مقفلة.");
        return mapper.Map<CashierSessionReadDto>(session);
    }

    private async Task<Warehouse> FindWarehouse(string key)
    {
        var id = int.TryParse(key, out var parsed) ? parsed : -1;
        var rows = await db.Set<Warehouse>().AsNoTracking().Where(w => w.Id == id || w.Name == key).Take(2).ToListAsync();
        return rows.Count == 1 ? rows[0] : throw Invalid("المستودع غير موجود أو الاسم مكرر.");
    }

    private async Task<User?> FindParty(string key, bool purchase, bool create)
    {
        if (key.Length == 0) return null;
        var id = int.TryParse(key, out var parsed) ? parsed : -1;
        var role = purchase ? UserRole.Supplier : UserRole.Customer;
        var rows = await db.Set<User>().Where(u => u.Role == role && (u.Id == id || u.Name == key)).Take(2).ToListAsync();
        if (rows.Count > 1) throw Invalid("اسم الطرف مكرر. استخدم رقمه.");
        if (rows.Count == 1 || !create || id > 0) return rows.SingleOrDefault();
        var party = new User
        {
            UserNumber = (await db.Set<User>().MaxAsync(x => (int?)x.UserNumber) ?? 0) + 1,
            Name = key, PhoneNumber = "", Password = "", Role = UserRole.Supplier,
            CreditStatus = CreditStatus.Active, CreatedDate = DateTime.Now, UpdatedDate = DateTime.Now
        };
        db.Set<User>().Add(party);
        await db.SaveChangesAsync();
        return party;
    }

    private static string BarcodeKey(string value) => value.Trim().ToUpperInvariant();
    private static void VerifyTotal(decimal expected, decimal actual)
    {
        if (expected != actual) throw Invalid($"إجمالي ERP ({actual:0.######}) يختلف عن الصافي في الملف.");
    }

    private static InvalidDataException Invalid(string? message) => new(message ?? "تعذر التحقق من بيانات الفاتورة.");

    private static PaymentType ParsePayment(string method) => method switch
    {
        "نقدي" => PaymentType.Cash, "آجل" => PaymentType.Credit, "بطاقة خصم" => PaymentType.Debit,
        "شيك" => PaymentType.Check, "دفع إلكتروني" => PaymentType.MobilePayment,
        "ماستركارد" => PaymentType.Master, "فيزا" => PaymentType.Visa,
        _ => throw Invalid("طريقة الدفع غير معروفة.")
    };

    private static PaymentMethod Method(PaymentType payment) => payment switch
    {
        PaymentType.Cash => PaymentMethod.Cash, PaymentType.Debit => PaymentMethod.BankTransfer,
        PaymentType.MobilePayment => PaymentMethod.MobilePayment, PaymentType.Master => PaymentMethod.Master,
        PaymentType.Visa => PaymentMethod.Visa, _ => throw Invalid("طريقة الدفع غير مدعومة لهذه الحركة.")
    };

    // Use the same checkout with the financial step inside the import transaction.
    // Its asynchronous queue would otherwise use the import time and could retry after reconciliation.
    private sealed class InlineSalePosting(IAccountingOperationService queue, FinancialTransactionService financial,
        DateTime date, InvoiceWriteDto invoice) : IAccountingOperationService
    {
        public Task EnqueueInvoiceAsync(InvoiceWriteDto value) => queue.EnqueueInvoiceAsync(value);
        public async Task EnqueueFinancialAsync(FinancialPostDto transaction, string referenceNumber)
        {
            transaction.TransactionDate = date;
            transaction.CustomerId = invoice.CustomerId;
            var result = await financial.PostAsync(transaction);
            if (!result.Success) throw Invalid(result.Message);
        }

        public Task<List<AccountingOperation>> GetAllAsync() => queue.GetAllAsync();
        public Task<List<AccountingOperation>> GetFailedAsync() => queue.GetFailedAsync();
        public Task<bool> RetryAsync(int id) => queue.RetryAsync(id);
        public Task<int> RetryFailedAsync() => queue.RetryFailedAsync();
        public Task<bool> DeleteFailedAsync(int id) => queue.DeleteFailedAsync(id);
    }
}
