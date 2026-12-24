using RaccoonWarehouse.Application.Service.Purchases;
using RaccoonWarehouse.Application.Service.ProductUnits;
using AutoMapper;
using Microsoft.EntityFrameworkCore;
using RaccoonWarehouse.Application.Service.Accounting;
using RaccoonWarehouse.Application.Service.Generic;
using RaccoonWarehouse.Application.Service.Sales;
using RaccoonWarehouse.Application.Service.Settings;
using RaccoonWarehouse.Core.Common;
using RaccoonWarehouse.Core.Interface;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Data.Repository;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.Products;
using RaccoonWarehouse.Domain.Products.DTOs;
using RaccoonWarehouse.Domain.ProductUnits;
using RaccoonWarehouse.Domain.Stock;
using RaccoonWarehouse.Domain.Stock.DTOs;
using RaccoonWarehouse.Domain.StockAdjustments;
using RaccoonWarehouse.Domain.StockAdjustments.DTOs;
using RaccoonWarehouse.Domain.StockLots;
using RaccoonWarehouse.Domain.StockTransactions;
using RaccoonWarehouse.Domain.Units;
using RaccoonWarehouse.Domain.POS.DTOs;
using RaccoonWarehouse.Domain.POS;
using RaccoonWarehouse.Domain.SubCategories.DTOs;
using System.Diagnostics;

namespace RaccoonWarehouse.Application.Service.Stocks
{
    public class StockService : GenericService<Stock, StockWriteDto, StockReadDto>, IStockService
    {
        private readonly IUOW _uow;
        private readonly IMapper _mapper;
        private readonly IAccountingService? _accountingService;
        private readonly IInventoryCostingSettingsService? _inventoryCostingSettingsService;
        private readonly IPosProductCatalogService? _posProductCatalogService;
        private readonly IPosProductCatalogRefreshQueue? _posProductCatalogRefreshQueue;
        private readonly IDbContextFactory<ApplicationDbContext>? _contextFactory;
        private static readonly SemaphoreSlim PosSearchGate = new(1, 1);

        public StockService(ApplicationDbContext context, IUOW uow, IMapper mapper)
            : this(context, uow, mapper, null, null, null, null, null)
        {
        }

        public StockService(
            ApplicationDbContext context,
            IUOW uow,
            IMapper mapper,
            IAccountingService? accountingService,
            IInventoryCostingSettingsService? inventoryCostingSettingsService = null,
            IPosProductCatalogService? posProductCatalogService = null,
            IPosProductCatalogRefreshQueue? posProductCatalogRefreshQueue = null,
            IDbContextFactory<ApplicationDbContext>? contextFactory = null) : base(context, uow, mapper)
        {
            _uow = uow;
            _mapper = mapper;
            _accountingService = accountingService;
            _inventoryCostingSettingsService = inventoryCostingSettingsService;
            _posProductCatalogService = posProductCatalogService;
            _posProductCatalogRefreshQueue = posProductCatalogRefreshQueue;
            _contextFactory = contextFactory;
        }

        public override Task<Result<StockWriteDto>> UpdateAsync(StockWriteDto dto)
        {
            return Task.FromResult(Result<StockWriteDto>.Fail(
                "Direct stock editing is blocked. Use the stock adjustment and batch replacement flow so invoice, costing, and reporting history remains unchanged."));
        }

        public async Task<bool> HasExpiredStockAsync(DateTime? asOfDate = null)
        {
            var today = (asOfDate ?? DateTime.Today).Date;

            return await _uow.GetRepository<StockLot>()
                .GetAllAsQueryable()
                .AsNoTracking()
                .AnyAsync(lot =>
                    lot.RemainingQuantity > 0 &&
                    lot.ExpiryDate.HasValue &&
                    lot.ExpiryDate.Value.Date <= today);
        }

        public async Task<Result<List<StockBatchLookupDto>>> GetBatchLookupAsync(int? productId = null)
        {
            // A window can close while an awaited lookup is still running. Own the
            // read context for the complete operation, rather than borrowing its scope.
            await using var lookupContext = _contextFactory == null
                ? null
                : await _contextFactory.CreateDbContextAsync();
            var context = lookupContext ?? _context;

            var query = context.Set<StockLot>()
                .AsNoTracking()
                .Include(x => x.Product)
                .Include(x => x.ProductUnit)
                    .ThenInclude(x => x.Unit)
                .AsQueryable();

            if (productId.HasValue)
                query = query.Where(x => x.ProductId == productId.Value);

            var lots = await query
                .OrderBy(x => x.Product!.Name)
                .ThenByDescending(x => x.CreatedDate)
                .ToListAsync();

            var lotIds = lots.Select(x => x.Id).ToList();
            var usedTransactionLotIds = await context.Set<StockTransaction>()
                .Where(x => x.StockLotId.HasValue && lotIds.Contains(x.StockLotId.Value) && x.BaseQuantity < 0)
                .Select(x => x.StockLotId!.Value)
                .Distinct()
                .ToListAsync();

            var usedAdjustmentSourceLotIds = await context.Set<StockAdjustment>()
                .Where(x => lotIds.Contains(x.StockLotId))
                .Select(x => x.StockLotId)
                .Distinct()
                .ToListAsync();

            var usedAdjustmentNewLotIds = await context.Set<StockAdjustment>()
                .Where(x => x.NewStockLotId.HasValue && lotIds.Contains(x.NewStockLotId.Value))
                .Select(x => x.NewStockLotId!.Value)
                .Distinct()
                .ToListAsync();

            var usedLotIds = usedTransactionLotIds
                .Concat(usedAdjustmentSourceLotIds)
                .Concat(usedAdjustmentNewLotIds)
                .ToHashSet();

            var result = new List<StockBatchLookupDto>();
            foreach (var lot in lots)
            {
                result.Add(new StockBatchLookupDto
                {
                    StockLotId = lot.Id,
                    ProductId = lot.ProductId,
                    ProductName = lot.Product?.Name ?? $"#{lot.ProductId}",
                    ProductUnitId = lot.ProductUnitId,
                    UnitName = lot.ProductUnit?.Unit?.Name ?? $"#{lot.ProductUnitId}",
                    OriginalQuantity = lot.Quantity,
                    RemainingQuantity = lot.RemainingQuantity,
                    PurchasePrice = lot.PurchasePrice,
                    SalePrice = lot.SalePrice,
                    CreatedDate = lot.CreatedDate,
                    ExpiryDate = lot.ExpiryDate,
                    Status = lot.Status,
                    IsUsed = lot.RemainingQuantity != lot.Quantity ||
                             lot.Status != BatchStatus.Active ||
                             usedLotIds.Contains(lot.Id)
                });
            }

            return Result<List<StockBatchLookupDto>>.Ok(result);
        }

        public async Task<Result<PagedResult<StockBatchLookupDto>>> GetBatchLookupPageAsync(
            int productId,
            int pageNumber = 1,
            int pageSize = 80,
            string? searchText = null)
        {
            if (productId <= 0)
                return Result<PagedResult<StockBatchLookupDto>>.Fail("Product is required.");

            // Use one independently owned context for count, rows and usage flags.
            await using var lookupContext = _contextFactory == null
                ? null
                : await _contextFactory.CreateDbContextAsync();
            var context = lookupContext ?? _context;

            pageNumber = Math.Max(pageNumber, 1);
            pageSize = Math.Clamp(pageSize, 20, 200);

            var lotQuery = context.Set<StockLot>()
                .AsNoTracking()
                .Where(x => x.ProductId == productId);

            if (!string.IsNullOrWhiteSpace(searchText))
            {
                var term = searchText.Trim();
                lotQuery = lotQuery.Where(x =>
                    (x.Product != null && x.Product.Name != null && x.Product.Name.Contains(term)) ||
                    (x.ProductUnit != null && x.ProductUnit.Unit != null && x.ProductUnit.Unit.Name != null && x.ProductUnit.Unit.Name.Contains(term)) ||
                    x.Id.ToString().Contains(term));
            }

            var totalCount = await lotQuery.CountAsync();
            var rows = await lotQuery
                .OrderByDescending(x => x.Status == BatchStatus.Active)
                .ThenByDescending(x => x.Id)
                .Skip((pageNumber - 1) * pageSize)
                .Take(pageSize)
                .Select(x => new StockBatchLookupDto
                {
                    StockLotId = x.Id,
                    ProductId = x.ProductId,
                    ProductName = x.Product != null ? x.Product.Name ?? $"#{x.ProductId}" : $"#{x.ProductId}",
                    ProductUnitId = x.ProductUnitId,
                    UnitName = x.ProductUnit != null && x.ProductUnit.Unit != null
                        ? x.ProductUnit.Unit.Name ?? $"#{x.ProductUnitId}"
                        : $"#{x.ProductUnitId}",
                    OriginalQuantity = x.Quantity,
                    RemainingQuantity = x.RemainingQuantity,
                    PurchasePrice = x.PurchasePrice,
                    SalePrice = x.SalePrice,
                    CreatedDate = x.CreatedDate,
                    ExpiryDate = x.ExpiryDate,
                    Status = x.Status
                })
                .ToListAsync();

            var lotIds = rows.Select(x => x.StockLotId).ToList();
            if (lotIds.Count > 0)
            {
                var usedTransactionLotIds = await context.Set<StockTransaction>()
                    .Where(x => x.StockLotId.HasValue && lotIds.Contains(x.StockLotId.Value) && x.BaseQuantity < 0)
                    .Select(x => x.StockLotId!.Value)
                    .Distinct()
                    .ToListAsync();

                var usedAdjustmentSourceLotIds = await context.Set<StockAdjustment>()
                    .Where(x => lotIds.Contains(x.StockLotId))
                    .Select(x => x.StockLotId)
                    .Distinct()
                    .ToListAsync();

                var usedAdjustmentNewLotIds = await context.Set<StockAdjustment>()
                    .Where(x => x.NewStockLotId.HasValue && lotIds.Contains(x.NewStockLotId.Value))
                    .Select(x => x.NewStockLotId!.Value)
                    .Distinct()
                    .ToListAsync();

                var usedLotIds = usedTransactionLotIds
                    .Concat(usedAdjustmentSourceLotIds)
                    .Concat(usedAdjustmentNewLotIds)
                    .ToHashSet();

                foreach (var row in rows)
                {
                    row.IsUsed = row.RemainingQuantity != row.OriginalQuantity ||
                                 row.Status != BatchStatus.Active ||
                                 usedLotIds.Contains(row.StockLotId);
                }
            }

            return Result<PagedResult<StockBatchLookupDto>>.Ok(
                new PagedResult<StockBatchLookupDto>(rows, totalCount, pageNumber, pageSize));
        }

        public async Task<HashSet<int>> GetMultiLotProductIdsAsync()
            => (await _uow.GetRepository<StockLot>().GetAllAsQueryable().AsNoTracking()
                .Where(lot => lot.Status == BatchStatus.Active &&
                              (lot.RemainingBaseQuantity > 0 || lot.RemainingQuantity > 0))
                .GroupBy(lot => lot.ProductId)
                .Where(group => group.Count() > 1)
                .Select(group => group.Key)
                .ToListAsync()).ToHashSet();

        public async Task<Result<List<PosStockLotOptionDto>>> GetPosStockLotOptionsAsync(int productId, int productUnitId)
        {
            if (productId <= 0 || productUnitId <= 0)
                return Result<List<PosStockLotOptionDto>>.Fail("Product and unit are required.");

            var today = DateTime.Today;
            var includeExpiredLots = await IncludeExpiredLotsForLegacyClearanceAsync(); // usually served from cache

            // One round trip: the unit row joined with the product's active lots.
            var rows = await (
                    from unit in _uow.GetRepository<ProductUnit>().GetAllAsQueryable().AsNoTracking()
                        .Where(x => x.Id == productUnitId && x.ProductId == productId)
                    from lot in _uow.GetRepository<StockLot>().GetAllAsQueryable().AsNoTracking()
                        .Where(l => l.ProductId == productId &&
                                    l.Status == BatchStatus.Active &&
                                    (includeExpiredLots || !l.ExpiryDate.HasValue || l.ExpiryDate.Value.Date >= today) &&
                                    (l.RemainingBaseQuantity > 0 || l.RemainingQuantity > 0))
                    select new { unit.QuantityPerUnit, UnitSalePrice = unit.SalePrice, Lot = lot })
                .OrderBy(row => row.Lot.ExpiryDate == null ? 1 : 0)
                .ThenBy(row => row.Lot.ExpiryDate)
                .ThenBy(row => row.Lot.CreatedDate)
                .ThenBy(row => row.Lot.Id)
                .ToListAsync();

            return Result<List<PosStockLotOptionDto>>.Ok(rows.Select(row =>
            {
                var requestedFactor = row.QuantityPerUnit > 0 ? row.QuantityPerUnit : 1m;
                var lot = row.Lot;
                var remainingBase = GetEffectiveRemainingBaseQuantity(lot);
                var lotFactor = lot.QuantityPerUnitSnapshot > 0 ? lot.QuantityPerUnitSnapshot : 1m;
                // A lot price belongs to the unit it was received in.
                var lotPrice = lotFactor == requestedFactor ? lot.SalePrice : 0m;
                var salePrice = SalePricePolicy.Pick(lotPrice, row.UnitSalePrice);

                return new PosStockLotOptionDto
                {
                    StockLotId = lot.Id,
                    ExpiryDate = lot.ExpiryDate,
                    AvailableQuantity = remainingBase / requestedFactor,
                    SalePrice = salePrice,
                    QuantityPerUnitSnapshot = lotFactor
                };
            }).Where(option => option.AvailableQuantity > 0).ToList());
        }

        public async Task<Result<Dictionary<int, decimal>>> GetPurchaseLineSalePricesAsync(
            IEnumerable<int> sourcePurchaseLineIds)
        {
            var sourceIds = sourcePurchaseLineIds
                .Where(id => id > 0)
                .Distinct()
                .ToList();

            if (sourceIds.Count == 0)
                return Result<Dictionary<int, decimal>>.Ok(new Dictionary<int, decimal>());

            var rows = await _uow.GetRepository<StockLot>()
                .GetAllAsQueryable()
                .AsNoTracking()
                .Where(lot => lot.SourcePurchaseLineId.HasValue
                    && sourceIds.Contains(lot.SourcePurchaseLineId.Value))
                .OrderByDescending(lot => lot.CreatedDate)
                .ThenByDescending(lot => lot.Id)
                .Select(lot => new
                {
                    SourcePurchaseLineId = lot.SourcePurchaseLineId!.Value,
                    lot.SalePrice
                })
                .ToListAsync();

            var salePrices = rows
                .GroupBy(row => row.SourcePurchaseLineId)
                .ToDictionary(group => group.Key, group => group.First().SalePrice);

            return Result<Dictionary<int, decimal>>.Ok(salePrices);
        }

        public async Task<Result<decimal>> GetAvailableQuantityInUnitAsync(int productId, int productUnitId)
        {
            if (productId <= 0)
                return Result<decimal>.Fail("ProductId is required.");

            if (productUnitId <= 0)
                return Result<decimal>.Fail("ProductUnitId is required.");

            var unitRepo = _uow.GetRepository<ProductUnit>();
            var lotRepo = _uow.GetRepository<StockLot>();
            var today = DateTime.Today;
            var includeExpiredLots = await IncludeExpiredLotsForLegacyClearanceAsync();

            var selectedUnit = await unitRepo.GetAllAsQueryable()
                .FirstOrDefaultAsync(unit => unit.Id == productUnitId && unit.ProductId == productId);

            if (selectedUnit == null)
                return Result<decimal>.Fail("Product unit not found.");

            var factor = selectedUnit.QuantityPerUnit > 0 ? selectedUnit.QuantityPerUnit : 1m;
            var totalBaseQuantity = await lotRepo.GetAllAsQueryable()
                .Where(lot =>
                    lot.ProductId == productId &&
                    lot.Status == BatchStatus.Active &&
                    (includeExpiredLots || !lot.ExpiryDate.HasValue || lot.ExpiryDate.Value >= today) &&
                    (lot.RemainingBaseQuantity > 0 || lot.RemainingQuantity > 0)
                    )
                .Select(lot => lot.RemainingBaseQuantity > 0
                    ? lot.RemainingBaseQuantity
                    : lot.RemainingQuantity * (lot.QuantityPerUnitSnapshot > 0 ? lot.QuantityPerUnitSnapshot : 1m))
                .SumAsync();

            var availableQuantity = factor > 0 ? totalBaseQuantity / factor : totalBaseQuantity;
            return Result<decimal>.Ok(Math.Max(availableQuantity, 0m));
        }

        public async Task<Result<List<StockAvailabilityDto>>> GetAvailableQuantitiesInUnitsAsync(
            IEnumerable<StockAllocationRequestDto> requests)
        {
            var keys = requests?
                .Where(x => x != null && x.ProductId > 0 && x.ProductUnitId > 0)
                .Select(x => (x.ProductId, x.ProductUnitId))
                .Distinct()
                .ToList() ?? new List<(int ProductId, int ProductUnitId)>();

            if (keys.Count == 0)
                return Result<List<StockAvailabilityDto>>.Ok(new List<StockAvailabilityDto>());

            var unitIds = keys.Select(x => x.ProductUnitId).ToList();
            var productIds = keys.Select(x => x.ProductId).Distinct().ToList();
            var today = DateTime.Today;
            var includeExpiredLots = await IncludeExpiredLotsForLegacyClearanceAsync();
            var unitRepo = _uow.GetRepository<ProductUnit>();
            var lotRepo = _uow.GetRepository<StockLot>();

            var factors = await unitRepo.GetAllAsQueryable()
                .Where(unit => unitIds.Contains(unit.Id))
                .Select(unit => new { unit.Id, unit.ProductId, unit.QuantityPerUnit })
                .ToListAsync();

            var totalsByProduct = await lotRepo.GetAllAsQueryable()
                .Where(lot => productIds.Contains(lot.ProductId) &&
                              lot.Status == BatchStatus.Active &&
                              (includeExpiredLots || !lot.ExpiryDate.HasValue || lot.ExpiryDate.Value >= today) &&
                              (lot.RemainingBaseQuantity > 0 || lot.RemainingQuantity > 0)
                              )
                .GroupBy(lot => lot.ProductId)
                .Select(group => new
                {
                    ProductId = group.Key,
                    TotalBaseQuantity = group.Sum(lot => lot.RemainingBaseQuantity > 0
                        ? lot.RemainingBaseQuantity
                        : lot.RemainingQuantity * (lot.QuantityPerUnitSnapshot > 0 ? lot.QuantityPerUnitSnapshot : 1m))
                })
                .ToDictionaryAsync(x => x.ProductId, x => x.TotalBaseQuantity);

            var result = keys.Select(key =>
            {
                var factor = factors.FirstOrDefault(x => x.Id == key.ProductUnitId && x.ProductId == key.ProductId)?.QuantityPerUnit ?? 1m;
                var totalBaseQuantity = totalsByProduct.TryGetValue(key.ProductId, out var total) ? total : 0m;
                return new StockAvailabilityDto
                {
                    ProductId = key.ProductId,
                    ProductUnitId = key.ProductUnitId,
                    AvailableQuantity = Math.Max(totalBaseQuantity / (factor > 0 ? factor : 1m), 0m)
                };
            }).ToList();

            return Result<List<StockAvailabilityDto>>.Ok(result);
        }

        public async Task<Result<StockLotUpdateDto>> UpdateBatchMetadataAsync(StockLotUpdateDto dto)
        {
            var lotRepo = _uow.GetRepository<StockLot>();
            var lot = await lotRepo.GetAllAsQueryable()
                .FirstOrDefaultAsync(x => x.Id == dto.StockLotId);

            if (lot == null)
                return Result<StockLotUpdateDto>.Fail("Batch not found.");

            if (await IsLotUsedAsync(lot))
            {
                return Result<StockLotUpdateDto>.Fail(
                    "This batch has already been used in stock history. Direct updates are blocked. Use replacement or adjustment instead.");
            }

            if (dto.PurchasePrice.HasValue)
                lot.PurchasePrice = dto.PurchasePrice.Value;

            if (dto.SalePrice.HasValue)
                lot.SalePrice = dto.SalePrice.Value;

            lot.ExpiryDate = dto.ExpiryDate;

            if (!string.IsNullOrWhiteSpace(dto.Notes))
                lot.Notes = dto.Notes;

            if (dto.Status.HasValue)
                lot.Status = dto.Status.Value;

            lot.UpdatedDate = NowInJordan();

            await lotRepo.UpdateAsync(lot);
            await _uow.CommitAsync();
            await SyncStockSummaryAsync(_uow.GetRepository<Stock>(), lotRepo, lot.ProductId, lot.ProductUnitId, lot.UpdatedDate);
            await _uow.CommitAsync();

            return Result<StockLotUpdateDto>.Ok(dto, "Batch metadata updated safely.");
        }

        public async Task<Result<StockAdjustmentWriteDto>> CreateAdjustmentAsync(StockAdjustmentWriteDto dto)
        {
            var lotRepo = _uow.GetRepository<StockLot>();
            var transactionRepo = _uow.GetRepository<StockTransaction>();
            var adjustmentRepo = _uow.GetRepository<StockAdjustment>();
            var stockRepo = _uow.GetRepository<Stock>();
            var now = NowInJordan();

            var lot = await lotRepo.GetAllAsQueryable()
                .Include(x => x.Product)
                .Include(x => x.ProductUnit)
                    .ThenInclude(x => x.Unit)
                .FirstOrDefaultAsync(x => x.Id == dto.StockLotId);

            if (lot == null)
                return Result<StockAdjustmentWriteDto>.Fail("Batch not found.");

            if (lot.Status != BatchStatus.Active && dto.AdjustmentType is StockAdjustmentType.Increase or StockAdjustmentType.Decrease)
                return Result<StockAdjustmentWriteDto>.Fail("Only active batches can receive quantity adjustments.");

            if (dto.AdjustmentType is StockAdjustmentType.Increase or StockAdjustmentType.Decrease && dto.QuantityDelta <= 0)
                return Result<StockAdjustmentWriteDto>.Fail("Quantity must be greater than zero for increase or decrease adjustments.");

            var quantityPerUnit = lot.QuantityPerUnitSnapshot > 0 ? lot.QuantityPerUnitSnapshot : 1m;
            var absoluteQty = Math.Abs(dto.QuantityDelta);
            var effectiveQty = absoluteQty;
            var effectiveBaseQty = effectiveQty * quantityPerUnit;
            var adjustmentDate = dto.AdjustmentDate == default ? now : dto.AdjustmentDate;

            if (string.IsNullOrWhiteSpace(dto.Reason))
                return Result<StockAdjustmentWriteDto>.Fail("Adjustment reason is required.");

            var adjustment = new StockAdjustment
            {
                ProductId = lot.ProductId,
                ProductUnitId = lot.ProductUnitId,
                StockLotId = lot.Id,
                AdjustmentType = dto.AdjustmentType,
                QuantityDelta = dto.AdjustmentType == StockAdjustmentType.Decrease ? -effectiveQty : effectiveQty,
                QuantityPerUnitSnapshot = quantityPerUnit,
                BaseQuantityDelta = dto.AdjustmentType == StockAdjustmentType.Decrease ? -effectiveBaseQty : effectiveBaseQty,
                PurchasePrice = dto.PurchasePrice ?? lot.PurchasePrice,
                SalePrice = dto.SalePrice ?? lot.SalePrice,
                ExpiryDate = dto.ExpiryDate ?? lot.ExpiryDate,
                Reason = dto.Reason.Trim(),
                Reference = dto.Reference?.Trim(),
                AdjustmentDate = adjustmentDate,
                UserId = dto.UserId,
                CreatedDate = now,
                UpdatedDate = now
            };

            await adjustmentRepo.AddAsync(adjustment);

            StockLot? newLot = null;
            switch (dto.AdjustmentType)
            {
                case StockAdjustmentType.Increase:
                    if (effectiveQty <= 0)
                        return Result<StockAdjustmentWriteDto>.Fail("Increase quantity must be greater than zero.");

                    newLot = CreateLinkedLot(
                        lot,
                        effectiveQty,
                        quantityPerUnit,
                        dto.PurchasePrice ?? lot.PurchasePrice,
                        dto.SalePrice ?? lot.SalePrice,
                        dto.ExpiryDate ?? lot.ExpiryDate,
                        $"Adjustment increase from batch #{lot.Id}. {dto.Reason}",
                        now);

                    await lotRepo.AddAsync(newLot);
                    await transactionRepo.AddAsync(CreateTransaction(
                        lot.ProductId,
                        lot.ProductUnitId,
                        newLot,
                        adjustment,
                        effectiveQty,
                        effectiveBaseQty,
                        dto.PurchasePrice ?? lot.PurchasePrice,
                        dto.ExpiryDate ?? lot.ExpiryDate,
                        TransactionType.Adjustment,
                        adjustmentDate,
                        dto.Reference,
                        dto.Reason,
                        dto.UserId,
                        positiveMovement: true));
                    break;

                case StockAdjustmentType.Decrease:
                    if (effectiveQty <= 0)
                        return Result<StockAdjustmentWriteDto>.Fail("Decrease quantity must be greater than zero.");
                    if (effectiveQty > lot.RemainingQuantity)
                        return Result<StockAdjustmentWriteDto>.Fail("Decrease quantity exceeds remaining batch quantity.");

                    lot.RemainingQuantity -= effectiveQty;
                    lot.RemainingBaseQuantity -= effectiveBaseQty;
                    if (lot.RemainingQuantity <= 0)
                    {
                        lot.RemainingQuantity = 0;
                        lot.RemainingBaseQuantity = 0;
                        lot.Status = BatchStatus.Closed;
                        lot.ClosedDate = now;
                        lot.ClosedReason = dto.Reason;
                        lot.ClosedByUserId = dto.UserId;
                    }
                    lot.UpdatedDate = now;
                    await lotRepo.UpdateAsync(lot);

                    await transactionRepo.AddAsync(CreateTransaction(
                        lot.ProductId,
                        lot.ProductUnitId,
                        lot,
                        adjustment,
                        -effectiveQty,
                        -effectiveBaseQty,
                        dto.SalePrice ?? lot.SalePrice,
                        lot.ExpiryDate,
                        TransactionType.Adjustment,
                        adjustmentDate,
                        dto.Reference,
                        dto.Reason,
                        dto.UserId,
                        positiveMovement: false));
                    break;

                case StockAdjustmentType.Replace:
                case StockAdjustmentType.CloseAndRecreate:
                    var replacementQty = lot.RemainingQuantity > 0 ? lot.RemainingQuantity : effectiveQty;
                    if (replacementQty <= 0)
                        return Result<StockAdjustmentWriteDto>.Fail("Replacement quantity must be greater than zero.");

                    if (lot.RemainingQuantity > 0)
                    {
                        var oldRemainingBase = replacementQty * quantityPerUnit;
                        lot.RemainingQuantity -= replacementQty;
                        lot.RemainingBaseQuantity -= oldRemainingBase;

                        await transactionRepo.AddAsync(CreateTransaction(
                            lot.ProductId,
                            lot.ProductUnitId,
                            lot,
                            adjustment,
                            -replacementQty,
                            -oldRemainingBase,
                            lot.SalePrice,
                            lot.ExpiryDate,
                            TransactionType.Adjustment,
                            adjustmentDate,
                            dto.Reference,
                            $"Close batch #{lot.Id} before replacement. {dto.Reason}",
                            dto.UserId,
                            positiveMovement: false));
                    }

                    newLot = CreateLinkedLot(
                        lot,
                        replacementQty,
                        quantityPerUnit,
                        dto.PurchasePrice ?? lot.PurchasePrice,
                        dto.SalePrice ?? lot.SalePrice,
                        dto.ExpiryDate ?? lot.ExpiryDate,
                        $"Replacement for batch #{lot.Id}. {dto.Reason}",
                        now);

                    newLot.ReplacesStockLotId = lot.Id;
                    await lotRepo.AddAsync(newLot);

                    lot.Status = dto.AdjustmentType == StockAdjustmentType.Replace ? BatchStatus.Replaced : BatchStatus.Closed;
                    lot.ClosedDate = now;
                    lot.ClosedReason = dto.Reason;
                    lot.ClosedByUserId = dto.UserId;
                    lot.UpdatedDate = now;
                    lot.RemainingQuantity = Math.Max(lot.RemainingQuantity, 0);
                    lot.RemainingBaseQuantity = Math.Max(lot.RemainingBaseQuantity, 0);
                    await lotRepo.UpdateAsync(lot);

                    await transactionRepo.AddAsync(CreateTransaction(
                        lot.ProductId,
                        lot.ProductUnitId,
                        newLot,
                        adjustment,
                        replacementQty,
                        replacementQty * quantityPerUnit,
                        dto.SalePrice ?? lot.SalePrice,
                        dto.ExpiryDate ?? lot.ExpiryDate,
                        TransactionType.Adjustment,
                        adjustmentDate,
                        dto.Reference,
                        $"New replacement batch for #{lot.Id}. {dto.Reason}",
                        dto.UserId,
                        positiveMovement: true));
                    break;

                default:
                    return Result<StockAdjustmentWriteDto>.Fail("Unsupported adjustment type.");
            }

            await _uow.CommitAsync();

            if (newLot != null)
            {
                adjustment.NewStockLotId = newLot.Id;
                adjustment.UpdatedDate = now;

                if (dto.AdjustmentType is StockAdjustmentType.Replace or StockAdjustmentType.CloseAndRecreate)
                {
                    lot.ReplacedByStockLotId = newLot.Id;
                    await lotRepo.UpdateAsync(lot);
                }

                await adjustmentRepo.UpdateAsync(adjustment);
                await _uow.CommitAsync();
            }

            await SyncStockSummaryAsync(stockRepo, lotRepo, lot.ProductId, lot.ProductUnitId, now);
            await _uow.CommitAsync();

            dto.Id = adjustment.Id;
            dto.NewStockLotId = adjustment.NewStockLotId;
            dto.AdjustmentDate = adjustment.AdjustmentDate;
            dto.QuantityPerUnitSnapshot = quantityPerUnit;
            dto.BaseQuantityDelta = adjustment.BaseQuantityDelta;
            dto.CreatedDate = adjustment.CreatedDate;
            dto.UpdatedDate = adjustment.UpdatedDate;

            if (_accountingService != null)
            {
                var journalResult = await _accountingService.PostStockAdjustmentEntryAsync(dto);
                if (!journalResult.Success)
                    return Result<StockAdjustmentWriteDto>.Fail($"Stock adjustment saved but accounting posting failed: {journalResult.Message}");
            }

            return Result<StockAdjustmentWriteDto>.Ok(dto, "Stock adjustment saved successfully.");
        }

        public async Task<Result> PostMovementAsync(StockMovementPostDto dto)
        {
            return await PostMovementsAsync(new[] { dto });
        }

        public async Task<Result<List<StockLotAllocationDto>>> AllocateOutgoingAsync(IEnumerable<StockAllocationRequestDto> requests)
        {
            var items = requests?.Where(x => x != null && x.Quantity > 0).ToList() ?? new List<StockAllocationRequestDto>();
            if (items.Count == 0)
                return Result<List<StockLotAllocationDto>>.Ok(new List<StockLotAllocationDto>());

            var lotRepo = _uow.GetRepository<StockLot>();
            var unitRepo = _uow.GetRepository<ProductUnit>();
            var productRepo = _uow.GetRepository<Product>();
            var simulatedRemaining = new Dictionary<int, decimal>();
            var allocations = new List<StockLotAllocationDto>();

            var unitIds = items.Select(x => x.ProductUnitId).Distinct().ToList();
            var productIds = items.Select(x => x.ProductId).Distinct().ToList();
            var includeExpiredLots = await IncludeExpiredLotsForLegacyClearanceAsync();
            var selectedUnits = await unitRepo.GetAllAsQueryable()
                .AsNoTracking()
                .Where(unit => unitIds.Contains(unit.Id))
                .ToDictionaryAsync(unit => unit.Id);

            var availableLots = await lotRepo.GetAllAsQueryable()
                .AsNoTracking()
                .Where(lot => productIds.Contains(lot.ProductId) &&
                              lot.Status == BatchStatus.Active &&
                              (includeExpiredLots || !lot.ExpiryDate.HasValue || lot.ExpiryDate.Value.Date >= DateTime.Today) &&
                              (lot.RemainingBaseQuantity > 0 || lot.RemainingQuantity > 0)
                              )
                .OrderBy(lot => lot.ProductId)
                .ThenBy(lot => lot.ExpiryDate == null ? 1 : 0)
                .ThenBy(lot => lot.ExpiryDate)
                .ThenBy(lot => lot.CreatedDate)
                .ToListAsync();
            var lotsByProduct = availableLots
                .GroupBy(lot => lot.ProductId)
                .ToDictionary(group => group.Key, group => group.ToList());
            var costingMethod = await GetCurrentCostingMethodAsync();
            // A single invoice may contain multiple lines for the same product.
            // Order the immutable query snapshot once per product instead of
            // sorting the same lot collection for every line.
            var orderedLotsByProduct = new Dictionary<int, IReadOnlyList<StockLot>>();

            foreach (var request in items)
            {
                selectedUnits.TryGetValue(request.ProductUnitId, out var selectedUnit);

                if (selectedUnit == null || selectedUnit.ProductId != request.ProductId)
                {
                    return Result<List<StockLotAllocationDto>>.Fail(
                        $"Product unit #{request.ProductUnitId} was not found for product #{request.ProductId}.");
                }

                var requestedFactor = selectedUnit.QuantityPerUnit > 0 ? selectedUnit.QuantityPerUnit : 1m;
                var requestedBaseQuantity = 0m;
                if (request.UsesNormalizedRetailQuantity)
                {
                    if (!selectedUnit.AllowFractionalSale ||
                        !ProductUnitService.TryConvertNormalizedRetailQuantityToBaseQuantity(
                            request.Quantity, selectedUnit.FractionalPartsPerUnit, requestedFactor, out requestedBaseQuantity))
                        return Result<List<StockLotAllocationDto>>.Fail("Invalid normalized retail stock quantity.");
                }
                else
                {
                    requestedBaseQuantity = GetRequestedBaseQuantity(request.Quantity, selectedUnit, requestedFactor);
                }
                PosPerformanceLogger.WriteQuantityTrace("stock.fefo_request", request.ProductId, request.ProductUnitId,
                    request.Quantity, requestedBaseQuantity, requestedFactor,
                    $"request_index={request.RequestIndex}\tallows_fractional_sale={selectedUnit.AllowFractionalSale}\tparts_per_unit={selectedUnit.FractionalPartsPerUnit}\tpreferred_lot_id={request.PreferredStockLotId}");
                if (!orderedLotsByProduct.TryGetValue(request.ProductId, out var lots))
                {
                    var productLots = lotsByProduct.TryGetValue(request.ProductId, out var availableProductLots)
                        ? availableProductLots
                        : new List<StockLot>();
                    lots = OrderAvailableLots(productLots, costingMethod, null, includeExpiredLots).ToList();
                    orderedLotsByProduct[request.ProductId] = lots;
                }

                if (request.PreferredStockLotId is > 0)
                {
                    var preferredLot = lots.FirstOrDefault(lot => lot.Id == request.PreferredStockLotId.Value);
                    if (preferredLot != null)
                    {
                        lots = new[] { preferredLot }
                            .Concat(lots.Where(lot => lot.Id != preferredLot.Id))
                            .ToList();
                        orderedLotsByProduct[request.ProductId] = lots;
                    }
                }
                var totalAvailableBaseQuantity = lots.Sum(GetEffectiveRemainingBaseQuantity);
                var availableQuantityAfterAllocation = Math.Max(
                    totalAvailableBaseQuantity - requestedBaseQuantity,
                    0m) / requestedFactor;
                var averagePurchasePrice = CalculateWeightedAverageUnitCost(lots, requestedFactor);

                var remainingRequiredBase = requestedBaseQuantity;
                foreach (var lot in lots)
                {
                    var availableBase = simulatedRemaining.TryGetValue(lot.Id, out var cachedRemaining)
                        ? cachedRemaining
                        : GetEffectiveRemainingBaseQuantity(lot);

                    if (availableBase <= 0)
                        continue;

                    var allocatedBaseQuantity = Math.Min(availableBase, remainingRequiredBase);
                    if (allocatedBaseQuantity <= 0)
                        continue;

                    var allocatedQuantity = GetAllocatedQuantity(
                        allocatedBaseQuantity,
                        selectedUnit,
                        requestedFactor,
                        request.Quantity);
                    PosPerformanceLogger.WriteQuantityTrace("stock.fefo_allocation", request.ProductId, request.ProductUnitId,
                        allocatedQuantity, allocatedBaseQuantity, requestedFactor,
                        $"request_index={request.RequestIndex}\trequested_quantity={request.Quantity}\tparts_per_unit={selectedUnit.FractionalPartsPerUnit}\tlot_id={lot.Id}");
                    var purchasePrice = !lot.PurchaseAcquisitionCost.HasValue && costingMethod == InventoryCostingMethod.WeightedAverage
                        ? averagePurchasePrice
                        : ConvertLotCostToRequestedUnit(lot, requestedFactor);
                    if (purchasePrice <= 0m && !lot.PurchaseAcquisitionCost.HasValue)
                        purchasePrice = selectedUnit.PurchasePrice;
                    var salePrice = SalePricePolicy.Pick(lot.SalePrice, selectedUnit.SalePrice);

                    allocations.Add(new StockLotAllocationDto
                    {
                        RequestIndex = request.RequestIndex,
                        StockLotId = lot.Id,
                        ProductId = request.ProductId,
                        ProductUnitId = request.ProductUnitId,
                        Quantity = allocatedQuantity,
                        QuantityPerUnitSnapshot = requestedFactor,
                        BaseQuantity = allocatedBaseQuantity,
                        AvailableQuantityAfterAllocation = availableQuantityAfterAllocation,
                        PurchasePrice = purchasePrice,
                        HasAllocatedPurchaseCost = lot.PurchaseAcquisitionCost.HasValue,
                        SalePrice = salePrice,
                        ExpiryDate = lot.ExpiryDate
                    });

                    simulatedRemaining[lot.Id] = availableBase - allocatedBaseQuantity;
                    remainingRequiredBase -= allocatedBaseQuantity;
                    if (remainingRequiredBase <= 0)
                        break;
                }

                if (remainingRequiredBase > 0)
                {
                    var product = await productRepo.GetByIdAsync(request.ProductId);
                    var unit = selectedUnit.UnitId > 0
                        ? await _uow.GetRepository<Unit>().GetByIdAsync(selectedUnit.UnitId)
                        : null;
                    var availableQuantity = request.Quantity - (remainingRequiredBase / requestedFactor);
                    var missingQuantity = remainingRequiredBase / requestedFactor;
                    var productName = !string.IsNullOrWhiteSpace(product?.Name)
                        ? product.Name
                        : $"Product #{request.ProductId}";
                    var barcode = product?.ITEMCODE?.ToString() ?? "Not available";
                    var unitName = !string.IsNullOrWhiteSpace(unit?.Name)
                        ? unit.Name
                        : $"Unit #{request.ProductUnitId}";

                    return Result<List<StockLotAllocationDto>>.Fail(
                        $"Insufficient stock.{Environment.NewLine}" +
                        $"Product: {productName}{Environment.NewLine}" +
                        $"Barcode: {barcode}{Environment.NewLine}" +
                        $"Unit: {unitName}{Environment.NewLine}" +
                        $"Requested quantity: {request.Quantity:0.###}{Environment.NewLine}" +
                        $"Available quantity: {availableQuantity:0.###}{Environment.NewLine}" +
                        $"Missing quantity: {missingQuantity:0.###}{Environment.NewLine}" +
                        "Increase the product stock or reduce the Box order quantity.");
                }
            }

            return Result<List<StockLotAllocationDto>>.Ok(allocations);
        }

        private sealed class SaleReturnLot
        {
            public StockLot Lot { get; init; } = null!;
            // Base quantity the sale took from this lot and no return has put back yet.
            public decimal OpenBaseQuantity { get; set; }
        }

        // For POS sale returns: the lots each original sale took from, in the order it took them.
        private static async Task<Dictionary<(int InvoiceId, int ProductId), List<SaleReturnLot>>> LoadSaleReturnLotsAsync(
            IReadOnlyCollection<StockMovementPostDto> items,
            IGenericRepository<StockTransaction> transactionRepo,
            IGenericRepository<StockLot> lotRepo)
        {
            var result = new Dictionary<(int InvoiceId, int ProductId), List<SaleReturnLot>>();
            var returns = items.Where(item => item.Quantity > 0 && item.ReturnOfInvoiceId.HasValue).ToList();
            if (returns.Count == 0)
                return result;

            var invoiceIds = returns.Select(item => item.ReturnOfInvoiceId!.Value).Distinct().ToList();
            var productIds = returns.Select(item => item.ProductId).Distinct().ToList();
            var invoiceIdByNumber = returns
                .Where(item => !string.IsNullOrWhiteSpace(item.ReturnOfInvoiceNumber))
                .GroupBy(item => item.ReturnOfInvoiceNumber!)
                .ToDictionary(group => group.Key, group => group.First().ReturnOfInvoiceId!.Value);
            var invoiceNumbers = invoiceIdByNumber.Keys.ToList();

            // The sale's own movements, plus what earlier returns of the same sale put back.
            var movements = await transactionRepo.GetAllAsQueryable()
                .AsNoTracking()
                .Where(transaction => transaction.StockLotId != null &&
                                      transaction.InvoiceId != null &&
                                      productIds.Contains(transaction.ProductId) &&
                                      (invoiceIds.Contains(transaction.InvoiceId.Value) ||
                                       (transaction.BaseQuantity > 0 &&
                                        transaction.Invoice!.OriginalInvoiceId != null &&
                                        invoiceNumbers.Contains(transaction.Invoice.OriginalInvoiceId))))
                .Select(transaction => new
                {
                    transaction.Id,
                    LotId = transaction.StockLotId!.Value,
                    transaction.ProductId,
                    InvoiceId = transaction.InvoiceId!.Value,
                    transaction.BaseQuantity,
                    OriginalNumber = transaction.Invoice!.OriginalInvoiceId
                })
                .ToListAsync();

            var open = new Dictionary<(int InvoiceId, int ProductId, int LotId), decimal>();
            var order = new List<(int InvoiceId, int ProductId, int LotId)>();
            foreach (var movement in movements.OrderBy(movement => movement.Id))
            {
                int saleInvoiceId;
                if (invoiceIds.Contains(movement.InvoiceId))
                    saleInvoiceId = movement.InvoiceId;
                else if (movement.OriginalNumber == null ||
                         !invoiceIdByNumber.TryGetValue(movement.OriginalNumber, out saleInvoiceId))
                    continue;

                var key = (saleInvoiceId, movement.ProductId, movement.LotId);
                if (!open.ContainsKey(key))
                    order.Add(key);
                // The sale's movements are negative; a return's are positive.
                open[key] = open.GetValueOrDefault(key) - movement.BaseQuantity;
            }

            var lotIds = order.Where(key => open[key] > 0m).Select(key => key.LotId).Distinct().ToList();
            if (lotIds.Count == 0)
                return result;

            var lots = await lotRepo.GetAllAsQueryable()
                .Where(lot => lotIds.Contains(lot.Id))
                .ToDictionaryAsync(lot => lot.Id);
            foreach (var key in order)
            {
                if (open[key] <= 0m || !lots.TryGetValue(key.LotId, out var lot))
                    continue;

                if (!result.TryGetValue((key.InvoiceId, key.ProductId), out var list))
                    result[(key.InvoiceId, key.ProductId)] = list = new List<SaleReturnLot>();
                list.Add(new SaleReturnLot { Lot = lot, OpenBaseQuantity = open[key] });
            }

            return result;
        }

        private static decimal GetEffectiveRemainingBaseQuantity(StockLot lot)
        {
            if (lot.RemainingBaseQuantity > 0)
                return lot.RemainingBaseQuantity;

            if (lot.RemainingQuantity <= 0)
                return 0m;

            var lotFactor = lot.QuantityPerUnitSnapshot > 0 ? lot.QuantityPerUnitSnapshot : 1m;
            return lot.RemainingQuantity * lotFactor;
        }

        private static decimal GetRequestedBaseQuantity(
            decimal requestedQuantity,
            ProductUnit selectedUnit,
            decimal quantityPerUnit)
        {
            var absoluteQuantity = Math.Abs(requestedQuantity);
            var partsPerUnit = selectedUnit.FractionalPartsPerUnit;
            var isFractionalNotation = selectedUnit.AllowFractionalSale &&
                partsPerUnit >= 2m &&
                partsPerUnit == decimal.Truncate(partsPerUnit) &&
                absoluteQuantity != decimal.Truncate(absoluteQuantity);

            if (isFractionalNotation &&
                ProductUnitService.TryConvertPartialQuantityToBaseQuantity(
                    absoluteQuantity,
                    partsPerUnit,
                    quantityPerUnit,
                    out var convertedBaseQuantity))
            {
                return convertedBaseQuantity;
            }

            return absoluteQuantity * quantityPerUnit;
        }

        private static decimal GetAllocatedQuantity(
            decimal allocatedBaseQuantity,
            ProductUnit selectedUnit,
            decimal quantityPerUnit,
            decimal requestedQuantity)
        {
            var partsPerUnit = selectedUnit.FractionalPartsPerUnit;
            var isFractionalNotation = selectedUnit.AllowFractionalSale &&
                partsPerUnit >= 2m &&
                partsPerUnit == decimal.Truncate(partsPerUnit) &&
                requestedQuantity != decimal.Truncate(requestedQuantity);

            if (!isFractionalNotation || quantityPerUnit <= 0m)
                return allocatedBaseQuantity / quantityPerUnit;

            var pieces = allocatedBaseQuantity / quantityPerUnit * partsPerUnit;
            var roundedPieces = decimal.Round(pieces, 0, MidpointRounding.AwayFromZero);
            if (Math.Abs(pieces - roundedPieces) > 0.000001m)
                return allocatedBaseQuantity / quantityPerUnit;

            var completeUnits = decimal.Truncate(roundedPieces / partsPerUnit);
            var remainderPieces = roundedPieces - completeUnits * partsPerUnit;
            return ProductUnitService.ComposeNormalizedRetailQuantity(completeUnits, remainderPieces);
        }

        private static decimal CalculateWeightedAverageUnitCost(
            IEnumerable<StockLot> lots,
            decimal requestedUnitFactor)
        {
            var availableLots = lots.Where(lot => GetEffectiveRemainingBaseQuantity(lot) > 0).ToList();
            var totalBaseQuantity = availableLots.Sum(GetEffectiveRemainingBaseQuantity);
            if (totalBaseQuantity <= 0)
                return 0m;

            var totalBaseValue = availableLots.Sum(lot =>
            {
                var lotFactor = lot.QuantityPerUnitSnapshot > 0 ? lot.QuantityPerUnitSnapshot : 1m;
                return GetEffectiveRemainingBaseQuantity(lot) * ((lot.PurchaseAcquisitionCost.HasValue && lot.Quantity > 0m ? lot.PurchaseAcquisitionCost.Value / lot.Quantity : lot.PurchasePrice) / lotFactor);
            });
            var factor = requestedUnitFactor > 0 ? requestedUnitFactor : 1m;
            return Math.Round((totalBaseValue / totalBaseQuantity) * factor, 3);
        }

        public async Task<Result<PagedResult<PosBrowseItemDto>>> GetPosBrowsePageAsync(
            int pageNumber,
            int pageSize,
            string? searchText,
            int? subCategoryId)
        {
            if (pageNumber <= 0)
                pageNumber = 1;

            if (pageSize <= 0)
                pageSize = 60;

            var includeExpiredLots = await IncludeExpiredLotsForLegacyClearanceAsync();

            var stockRepo = _uow.GetRepository<Stock>();
            var baseQuery = stockRepo.GetAllAsQueryable()
                .AsNoTracking()
                .Where(s => (includeExpiredLots || s.Quantity > 0) && s.Product != null);

            if (subCategoryId.HasValue)
                baseQuery = baseQuery.Where(s => s.Product!.SubCategoryId == subCategoryId.Value);

            var trimmed = searchText?.Trim();
            if (!string.IsNullOrWhiteSpace(trimmed))
            {
                baseQuery = baseQuery.Where(s =>
                    (s.Product!.Name != null && EF.Functions.Like(s.Product.Name, $"%{trimmed}%")) ||
                    s.Product.ITEMCODE.ToString().Contains(trimmed));
            }

            // Count distinct products for paging.
            var totalCount = await baseQuery
                .Select(s => s.ProductId)
                .Distinct()
                .CountAsync();

            // Get the page of product ids (stable order by product name + id).
            var productIdPage = await baseQuery
                .Select(s => new { s.ProductId, ProductName = s.Product!.Name })
                .Distinct()
                .OrderBy(x => x.ProductName)
                .ThenBy(x => x.ProductId)
                .Skip((pageNumber - 1) * pageSize)
                .Take(pageSize)
                .Select(x => x.ProductId)
                .ToListAsync();

            if (productIdPage.Count == 0)
            {
                return Result<PagedResult<PosBrowseItemDto>>.Ok(
                    new PagedResult<PosBrowseItemDto>(new List<PosBrowseItemDto>(), totalCount, pageNumber, pageSize));
            }

            // Fetch one "preferred stock" per product for display price, keeping the query lightweight.
            var preferredRows = await baseQuery
                .Where(s => productIdPage.Contains(s.ProductId))
                .Select(s => new
                {
                    s.ProductId,
                    ProductName = s.Product!.Name,
                    s.Product.ITEMCODE,
                    s.Product.SubCategoryId,
                    s.Product.TaxExempt,
                    s.Product.TaxRate,
                    s.SalePrice,
                    AverageCost = s.ProductUnit != null ? s.ProductUnit.PurchasePrice : 0m,
                    UnitSalePrice = s.ProductUnit != null ? s.ProductUnit.SalePrice : 0m,
                    IsDefaultSaleUnit = s.ProductUnit != null && s.ProductUnit.IsDefaultSaleUnit,
                    QuantityPerUnit = s.ProductUnit != null && s.ProductUnit.QuantityPerUnit > 0
                        ? s.ProductUnit.QuantityPerUnit
                        : 1m,
                    s.Quantity,
                    s.ProductUnitId
                })
                .ToListAsync();

            // Display availability from active lots, not summary rows. Summary rows are
            // useful for fast stock screens, but they can be stale or contain more than
            // one selling unit. Lots are the source of truth for available base quantity.
            var availableBaseByProduct = await _uow.GetRepository<StockLot>().GetAllAsQueryable()
                .AsNoTracking()
                .Where(lot => productIdPage.Contains(lot.ProductId) &&
                             lot.Status == BatchStatus.Active &&
                             lot.RemainingBaseQuantity > 0
                             )
                .GroupBy(lot => lot.ProductId)
                .Select(group => new
                {
                    ProductId = group.Key,
                    TotalBaseQuantity = group.Sum(lot => lot.RemainingBaseQuantity)
                })
                .ToDictionaryAsync(x => x.ProductId, x => x.TotalBaseQuantity);

            var latestCostRows = await _uow.GetRepository<StockLot>().GetAllAsQueryable()
                .AsNoTracking()
                .Where(lot => productIdPage.Contains(lot.ProductId) && lot.PurchasePrice > 0)
                .Select(lot => new
                {
                    lot.ProductId,
                    lot.ProductUnitId,
                    lot.PurchasePrice,
                    lot.CreatedDate
                })
                .OrderByDescending(x => x.CreatedDate)
                .ToListAsync();

            var latestCostByProductUnit = latestCostRows
                .GroupBy(x => (x.ProductId, x.ProductUnitId))
                .ToDictionary(g => g.Key, g => g.First().PurchasePrice);

            var itemsByProduct = preferredRows
                .GroupBy(x => x.ProductId)
                .ToDictionary(
                    g => g.Key,
                    g =>
                    {
                        var preferred = g
                            .OrderByDescending(x => x.IsDefaultSaleUnit)
                            .ThenByDescending(x => x.Quantity)
                            .ThenBy(x => x.ProductUnitId)
                            .First();

                        return new PosBrowseItemDto
                        {
                            ProductId = preferred.ProductId,
                            Name = preferred.ProductName,
                            ItemCode = preferred.ITEMCODE,
                            SubCategoryId = preferred.SubCategoryId,
                            TaxExempt = preferred.TaxExempt,
                            TaxRate = preferred.TaxRate,
                            CurrentSalePrice = SalePricePolicy.Pick(preferred.SalePrice, preferred.UnitSalePrice),
                            LastCostIncludingTax = ToTaxInclusiveCost(
                                latestCostByProductUnit.TryGetValue(
                                    (preferred.ProductId, preferred.ProductUnitId), out var lastCost)
                                    ? lastCost
                                    : preferred.AverageCost,
                                preferred.TaxExempt,
                                preferred.TaxRate),
                            AverageCostIncludingTax = ToTaxInclusiveCost(
                                latestCostByProductUnit.TryGetValue(
                                    (preferred.ProductId, preferred.ProductUnitId), out var lotCostForDisplay)
                                    ? lotCostForDisplay
                                    : preferred.AverageCost,
                                preferred.TaxExempt,
                                preferred.TaxRate),
                            AvailableQuantity = availableBaseByProduct.TryGetValue(
                                preferred.ProductId,
                                out var totalBaseQuantity)
                                ? Math.Max(totalBaseQuantity / preferred.QuantityPerUnit, 0m)
                                : 0m
                        };
                    });

            // Preserve page order.
            var items = productIdPage
                .Where(itemsByProduct.ContainsKey)
                .Select(id => itemsByProduct[id])
                .ToList();

            return Result<PagedResult<PosBrowseItemDto>>.Ok(new PagedResult<PosBrowseItemDto>(items, totalCount, pageNumber, pageSize));
        }

        public Task<Result<List<PosProductSearchResultDto>>> SearchPosProductsAsync(
            string searchText,
            int maxResults = 100,
            int? supplierId = null)
            => SearchPosProductsAsync(searchText, null, maxResults, supplierId, CancellationToken.None);

        public async Task<Result<List<PosProductSearchResultDto>>> GetPosProductCatalogAsync(
            CancellationToken cancellationToken = default)
        {
            if (_posProductCatalogService == null)
                return Result<List<PosProductSearchResultDto>>.Fail("POS product catalog service is not configured.");

            var catalog = (await _posProductCatalogService.GetCatalogAsync(cancellationToken))
                .Select(MapCatalogEntry)
                .ToList();

            return Result<List<PosProductSearchResultDto>>.Ok(catalog);
        }

        private static PosProductSearchResultDto MapCatalogEntry(PosProductCatalogEntry entry)
            => new()
            {
                ProductId = entry.ProductId,
                SubCategoryId = entry.SubCategoryId,
                ProductName = entry.ProductName,
                ItemCode = entry.ItemCode,
                TaxExempt = entry.TaxExempt,
                TaxRate = entry.TaxRate,
                ProductUnitId = entry.ProductUnitId,
                AlternateBarcode = entry.AlternateBarcode,
                UnitName = entry.UnitName,
                UnitSalePrice = entry.UnitSalePrice,
                UnitPurchasePrice = entry.UnitPurchasePrice,
                QuantityPerUnit = entry.QuantityPerUnit,
                AllowFractionalSale = entry.AllowFractionalSale,
                FractionalPartsPerUnit = entry.FractionalPartsPerUnit,
                FractionalPartName = entry.FractionalPartName,
                IsBaseUnit = entry.IsBaseUnit,
                IsDefaultSaleUnit = entry.IsDefaultSaleUnit,
                IsDefaultPurchaseUnit = entry.IsDefaultPurchaseUnit,
                SupplierId = entry.SupplierId,
                SupplierName = entry.SupplierName,
                StockQuantity = entry.StockQuantity,
                StockPurchasePrice = entry.StockPurchasePrice,
                StockSalePrice = entry.StockSalePrice,
                ExpiryDate = entry.ExpiryDate,
                AvailableToSale = entry.AvailableToSale,
                StockStatus = entry.StockStatus
            };

        public async Task<Result<List<PosProductSearchResultDto>>> GetPosProductStockAsync(
            IEnumerable<int> productIds,
            CancellationToken cancellationToken = default)
        {
            var ids = productIds.Where(id => id > 0).Distinct().ToList();
            if (ids.Count == 0)
                return Result<List<PosProductSearchResultDto>>.Ok(new List<PosProductSearchResultDto>());

            // Same rule as the full catalog load: a product's stock is the base quantity of all
            // its active lots, shown in each of its units by that unit's factor.
            var lots = await _uow.GetRepository<StockLot>()
                .GetAllAsQueryable()
                .AsNoTracking()
                .Where(lot => ids.Contains(lot.ProductId) &&
                              lot.Status == BatchStatus.Active &&
                              (lot.RemainingQuantity > 0 || lot.RemainingBaseQuantity > 0))
                .Select(lot => new
                {
                    lot.ProductId,
                    lot.ProductUnitId,
                    lot.RemainingQuantity,
                    lot.RemainingBaseQuantity,
                    lot.QuantityPerUnitSnapshot,
                    lot.PurchasePrice,
                    lot.SalePrice,
                    lot.ExpiryDate,
                    lot.CreatedDate
                })
                .ToListAsync(cancellationToken);
            var units = await _uow.GetRepository<ProductUnit>()
                .GetAllAsQueryable()
                .AsNoTracking()
                .Where(unit => ids.Contains(unit.ProductId))
                .Select(unit => new { unit.Id, unit.ProductId, unit.QuantityPerUnit, unit.PurchasePrice, unit.SalePrice })
                .ToListAsync(cancellationToken);

            var today = DateTime.Today;
            var stock = units
                .Select(unit =>
                {
                    var productLots = lots.Where(lot => lot.ProductId == unit.ProductId).ToList();
                    var totalBaseQuantity = productLots.Sum(lot => lot.RemainingBaseQuantity > 0m
                        ? lot.RemainingBaseQuantity
                        : lot.RemainingQuantity * (lot.QuantityPerUnitSnapshot > 0m ? lot.QuantityPerUnitSnapshot : 1m));
                    var preferredLot = productLots
                        .Where(lot => lot.ProductUnitId == unit.Id)
                        .OrderBy(lot => lot.ExpiryDate == null ? 1 : 0)
                        .ThenBy(lot => lot.ExpiryDate)
                        .ThenBy(lot => lot.CreatedDate)
                        .FirstOrDefault();

                    return new PosProductSearchResultDto
                    {
                        ProductId = unit.ProductId,
                        ProductUnitId = unit.Id,
                        StockQuantity = totalBaseQuantity / (unit.QuantityPerUnit > 0m ? unit.QuantityPerUnit : 1m),
                        StockPurchasePrice = preferredLot != null && preferredLot.PurchasePrice > 0m
                            ? preferredLot.PurchasePrice
                            : unit.PurchasePrice,
                        StockSalePrice = SalePricePolicy.Pick(preferredLot?.SalePrice ?? 0m, unit.SalePrice),
                        ExpiryDate = preferredLot?.ExpiryDate,
                        AvailableToSale = totalBaseQuantity > 0m,
                        StockStatus = totalBaseQuantity <= 0m
                            ? "OutOfStock"
                            : preferredLot?.ExpiryDate is DateTime expiry && expiry.Date < today
                                ? "Expired"
                                : "Available"
                    };
                })
                .ToList();

            return Result<List<PosProductSearchResultDto>>.Ok(stock);
        }

        private static string EscapeLikeFragment(string fragment)
            => fragment
                .Replace("\\", "\\\\")
                .Replace("%", "\\%")
                .Replace("_", "\\_")
                .Replace("[", "\\[")
                .Replace("]", "\\]");

        public async Task<Result<List<PosProductSearchResultDto>>> SearchPosProductsAsync(
            string? productName,
            string? barcode,
            int maxResults = 100,
            int? supplierId = null,
            CancellationToken cancellationToken = default)
        {
            var terms = (productName ?? string.Empty)
                .Trim()
                .Split(new[] { ' ', '\t', '\r', '\n', '%' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var normalizedBarcode = BarcodeLookup.Normalize(barcode);

            if (maxResults <= 0 || (terms.Length == 0 && string.IsNullOrWhiteSpace(normalizedBarcode) && (!supplierId.HasValue || supplierId.Value <= 0)))
                return Result<List<PosProductSearchResultDto>>.Ok(new List<PosProductSearchResultDto>());

            await PosSearchGate.WaitAsync(cancellationToken);
            try
            {
                if (!string.IsNullOrWhiteSpace(normalizedBarcode) &&
                    !supplierId.HasValue &&
                    _posProductCatalogService != null)
                {
                    var catalogRows = await _posProductCatalogService.SearchByBarcodeAsync(
                        normalizedBarcode,
                        cancellationToken);
                    if (catalogRows.Count > 0)
                        return Result<List<PosProductSearchResultDto>>.Ok(
                            catalogRows.Select(MapCatalogEntry).ToList());
                }

            // Search the product catalog first, not the stock table. A product with
            // zero stock (or no stock record yet) must still be visible in POS so
            // the cashier can identify it and see that it is unavailable.
            var productQuery = _uow.GetRepository<Product>()
                .GetAllAsQueryable()
                .AsNoTracking()
                .Include(product => product.Supplier)
                .Include(product => product.ProductUnits!)
                    .ThenInclude(unit => unit.Unit)
                .Where(product => !product.IsDeleted && product.ProductUnits != null);

            if (supplierId.HasValue && supplierId.Value > 0)
                productQuery = productQuery.Where(product => product.SupplierId == supplierId.Value);

            if (!string.IsNullOrWhiteSpace(normalizedBarcode))
            {
                if (long.TryParse(normalizedBarcode, out var numericBarcode))
                {
                    productQuery = productQuery.Where(product =>
                        product.ITEMCODE == numericBarcode ||
                        product.ProductUnits!.Any(unit =>
                            unit.AlternateBarcode == normalizedBarcode ||
                            unit.Barcodes.Any(barcode => barcode.NormalizedBarcode == normalizedBarcode)));
                }
                else
                {
                    productQuery = productQuery.Where(product =>
                        product.ProductUnits!.Any(unit =>
                            unit.AlternateBarcode == normalizedBarcode ||
                            unit.Barcodes.Any(barcode => barcode.NormalizedBarcode == normalizedBarcode)));
                }
            }
            else
            {
                var orderedPattern = "%" + string.Join("%", terms.Select(EscapeLikeFragment)) + "%";
                productQuery = productQuery.Where(product =>
                    product.Name != null &&
                    EF.Functions.Like(product.Name, orderedPattern, "\\"));
            }

                var products = await productQuery
                .OrderBy(product => product.Name)
                .Take(maxResults)
                .ToListAsync(cancellationToken);

            if (products.Count == 0)
                return Result<List<PosProductSearchResultDto>>.Ok(new List<PosProductSearchResultDto>());

            var productIds = products.Select(product => product.Id).ToList();
            // Use active stock lots as the source of truth for POS search. The
            // summary Stock table does not carry expiry information and can be
            // stale after purchase/return operations. Expired lots remain
            // visible here intentionally; POS handles the confirmation before
            // completing a sale.
            var stockLotQuery = _uow.GetRepository<StockLot>()
                .GetAllAsQueryable()
                .AsNoTracking()
                .Where(lot => productIds.Contains(lot.ProductId) &&
                              lot.Status == BatchStatus.Active &&
                              lot.RemainingQuantity > 0);

            var stockByUnit = (await stockLotQuery
                .GroupBy(lot => new { lot.ProductId, lot.ProductUnitId })
                .Select(group => new
                {
                    group.Key.ProductId,
                    group.Key.ProductUnitId,
                    Quantity = group.Sum(lot => lot.RemainingQuantity),
                    PurchasePrice = group.OrderBy(lot => lot.ExpiryDate == null ? 1 : 0)
                        .ThenBy(lot => lot.ExpiryDate)
                        .ThenBy(lot => lot.CreatedDate)
                        .Select(lot => lot.PurchasePrice)
                        .FirstOrDefault(),
                    SalePrice = group.OrderBy(lot => lot.ExpiryDate == null ? 1 : 0)
                        .ThenBy(lot => lot.ExpiryDate)
                        .ThenBy(lot => lot.CreatedDate)
                        .Select(lot => lot.SalePrice)
                        .FirstOrDefault(),
                    ExpiryDate = group.OrderBy(lot => lot.ExpiryDate == null ? 1 : 0)
                        .ThenBy(lot => lot.ExpiryDate)
                        .ThenBy(lot => lot.CreatedDate)
                        .Select(lot => lot.ExpiryDate)
                        .FirstOrDefault()
                })
                .ToListAsync(cancellationToken))
                .ToDictionary(row => (row.ProductId, row.ProductUnitId));

            var baseQuantityByProduct = await stockLotQuery
                .GroupBy(lot => lot.ProductId)
                .Select(group => new
                {
                    ProductId = group.Key,
                    TotalBaseQuantity = group.Sum(lot => lot.RemainingBaseQuantity > 0
                        ? lot.RemainingBaseQuantity
                        : lot.RemainingQuantity * (lot.QuantityPerUnitSnapshot > 0 ? lot.QuantityPerUnitSnapshot : 1m))
                })
                .ToDictionaryAsync(row => row.ProductId, row => row.TotalBaseQuantity, cancellationToken);

            var rows = products
                .SelectMany(product => (product.ProductUnits ?? new List<ProductUnit>())
                    .Where(unit => unit != null)
                    .Select(unit =>
                    {
                        stockByUnit.TryGetValue((product.Id, unit.Id), out var stock);
                        return new PosProductSearchResultDto
                        {
                            ProductId = product.Id,
                    SubCategoryId = product.SubCategoryId,
                            ProductName = product.Name,
                            ItemCode = product.ITEMCODE,
                            TaxExempt = product.TaxExempt,
                            TaxRate = product.TaxRate,
                            ProductUnitId = unit.Id,
                            AlternateBarcode = unit.AlternateBarcode,
                            UnitName = unit.Unit?.Name,
                            UnitSalePrice = unit.SalePrice,
                            UnitPurchasePrice = unit.PurchasePrice,
                            QuantityPerUnit = unit.QuantityPerUnit,
                            IsBaseUnit = unit.IsBaseUnit,
                            IsDefaultSaleUnit = unit.IsDefaultSaleUnit,
                            IsDefaultPurchaseUnit = unit.IsDefaultPurchaseUnit,
                            StockQuantity = baseQuantityByProduct.TryGetValue(product.Id, out var totalBaseQuantity)
                                ? totalBaseQuantity / (unit.QuantityPerUnit > 0 ? unit.QuantityPerUnit : 1m)
                                : 0m,
                            StockPurchasePrice = stock?.PurchasePrice > 0m ? stock.PurchasePrice : unit.PurchasePrice,
                            StockSalePrice = SalePricePolicy.Pick(stock?.SalePrice ?? 0m, unit.SalePrice),
                            AllowFractionalSale = unit.AllowFractionalSale,
                            FractionalPartsPerUnit = unit.FractionalPartsPerUnit,
                            FractionalPartName = unit.FractionalPartName,
                            ExpiryDate = stock?.ExpiryDate,
                            AvailableToSale = baseQuantityByProduct.TryGetValue(product.Id, out var availableBaseQuantity)
                                && availableBaseQuantity > 0m,
                            StockStatus = baseQuantityByProduct.TryGetValue(product.Id, out var statusBaseQuantity)
                                && statusBaseQuantity > 0m
                                ? (stock?.ExpiryDate?.Date < DateTime.Today ? "Expired" : "Available")
                                : "OutOfStock",
                            SupplierName = product.Supplier?.Name
                        };
                    }))
                .ToList();

                return Result<List<PosProductSearchResultDto>>.Ok(
                    rows.GroupBy(row => row.ProductId)
                        .OrderBy(group => group.First().ProductName)
                        .SelectMany(group => group)
                        .ToList());
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // Typing or deleting search text supersedes the previous query.
                // Return an empty result instead of leaking expected EF cancellation
                // through the POS search workflow.
                return Result<List<PosProductSearchResultDto>>.Ok(new List<PosProductSearchResultDto>());
            }
            finally
            {
                PosSearchGate.Release();
            }
        }

        private static decimal ToTaxInclusiveCost(decimal cost, bool? taxExempt, decimal? taxRate)
        {
            if (cost <= 0 || taxExempt == true)
                return Math.Round(Math.Max(cost, 0m), 3);

            var rate = taxRate.GetValueOrDefault();
            return Math.Round(Math.Max(cost, 0m) * (1m + rate / 100m), 3);
        }

        public async Task<Result<List<SubCategoryReadDto>>> GetPosBrowseSubCategoriesAsync()
        {
            var stockRepo = _uow.GetRepository<Stock>();
            var query = stockRepo.GetAllAsQueryable()
                .AsNoTracking()
                .Where(s => s.Quantity > 0 && s.Product != null && s.Product.SubCategory != null)
                .Select(s => new
                {
                    s.Product!.SubCategory!.Id,
                    s.Product.SubCategory.Name
                })
                .Distinct()
                .OrderBy(s => s.Name);

            var subCategories = await query
                .Select(s => new SubCategoryReadDto { Id = s.Id, Name = s.Name })
                .ToListAsync();

            return Result<List<SubCategoryReadDto>>.Ok(subCategories);
        }

        public async Task<Result> PostMovementsAsync(
            IEnumerable<StockMovementPostDto> dtos,
            bool refreshCatalog = true,
            bool refreshStockSummary = true)
        {
            var totalTiming = Stopwatch.StartNew();
            var stepTiming = Stopwatch.StartNew();
            var items = dtos?.ToList() ?? new List<StockMovementPostDto>();
            if (items.Count == 0)
                return Result.Ok("No stock movements to post.");

            var productIds = items
                .Select(item => item.ProductId)
                .Where(productId => productId > 0)
                .Distinct()
                .ToList();

            var errors = new List<string>();
            foreach (var dto in items)
            {
                if (dto.ProductId <= 0)
                    errors.Add("ProductId is required.");
                if (dto.ProductUnitId <= 0)
                    errors.Add("ProductUnitId is required.");
                if (dto.PurchaseAcquisitionCost < 0m)
                    errors.Add("Acquisition cost cannot be negative.");
                if (dto.Quantity == 0)
                    errors.Add("Quantity cannot be zero.");
                if (dto.QuantityPerUnitSnapshot <= 0)
                    errors.Add("QuantityPerUnitSnapshot must be greater than zero.");
                if (dto.BaseQuantity == 0)
                    errors.Add("BaseQuantity cannot be zero.");
                if (dto.Quantity > 0 &&
                    dto.TransactionType == TransactionType.Purchase &&
                    !dto.ExpiryDate.HasValue)
                    errors.Add("ExpiryDate is required for purchase stock movements.");
            }

            if (errors.Count > 0)
                return Result.Fail("Invalid stock movement.", errors.Distinct().ToList());

            var costingMethod = await GetCurrentCostingMethodAsync();

            LogStockTiming("stock movement validation", totalTiming, stepTiming);

            var stockRepo = _uow.GetRepository<Stock>();
            var transactionRepo = _uow.GetRepository<StockTransaction>();
            var lotRepo = _uow.GetRepository<StockLot>();
            var productRepo = _uow.GetRepository<Product>();
            var productUnitRepo = _uow.GetRepository<ProductUnit>();
            var unitRepo = _uow.GetRepository<Unit>();
            var unitsById = await productUnitRepo.GetAllAsQueryable()
                .Where(unit => items.Select(item => item.ProductUnitId).Contains(unit.Id))
                .ToDictionaryAsync(unit => unit.Id);

            // Keep mixed fractional notation out of the stock boundary. A value
            // such as 2.001 is represented as two movements: two complete units
            // and one 0.001 remainder. This prevents any downstream decimal
            // formatting or allocation code from treating the shorthand as 2.
            var expandedItems = new List<StockMovementPostDto>();
            foreach (var item in items)
            {
                TraceSaleMovement("stock.movement_input", item, item.Quantity, item.BaseQuantity,
                    $"lot_id={item.StockLotId}");
                var isNormalizedRetailSale = item.UsesNormalizedRetailQuantity && item.TransactionType == TransactionType.Sale;
                var fullPackages = 0m;
                var remainderPieces = 0m;
                if (item.Quantity < 0m &&
                    unitsById.TryGetValue(item.ProductUnitId, out var itemUnit) &&
                    itemUnit.AllowFractionalSale &&
                    itemUnit.FractionalPartsPerUnit >= 2m &&
                    itemUnit.FractionalPartsPerUnit == decimal.Truncate(itemUnit.FractionalPartsPerUnit) &&
                    item.Quantity != decimal.Truncate(item.Quantity) &&
                    (item.UsesNormalizedRetailQuantity
                        ? ProductUnitService.TrySplitNormalizedRetailQuantity(
                            Math.Abs(item.Quantity), itemUnit.FractionalPartsPerUnit, out fullPackages, out remainderPieces)
                        : ProductUnitService.TrySplitPartialQuantity(
                            Math.Abs(item.Quantity), itemUnit.FractionalPartsPerUnit, out fullPackages, out remainderPieces)) &&
                    (fullPackages > 0m || isNormalizedRetailSale) &&
                    remainderPieces > 0m)
                {
                    var factor = item.QuantityPerUnitSnapshot > 0m ? item.QuantityPerUnitSnapshot : 1m;
                    var remainderQuantity = ProductUnitService.ComposeNormalizedRetailQuantity(0m, remainderPieces);
                    var remainderBaseQuantity = item.UsesNormalizedRetailQuantity
                        ? Math.Round(remainderPieces / itemUnit.FractionalPartsPerUnit * factor, 6, MidpointRounding.AwayFromZero)
                        : ProductUnitService.TryConvertPartialQuantityToBaseQuantity(
                            remainderQuantity, itemUnit.FractionalPartsPerUnit, factor, out var convertedRemainderBaseQuantity)
                            ? convertedRemainderBaseQuantity
                            : remainderQuantity * factor;

                    var wholeUnitPrice = item.UnitPrice;
                    var piecePrice = item.UnitPrice;
                    if (isNormalizedRetailSale && item.UnitPrice > 0m)
                    {
                        // Checkout carries an equivalent price against the normalized invoice
                        // quantity. Store each component's price on its own stock movement.
                        var grossAmount = Math.Abs(item.Quantity) * item.UnitPrice;
                        if (fullPackages == 0m)
                        {
                            piecePrice = Math.Round(grossAmount / remainderPieces, 6, MidpointRounding.AwayFromZero);
                        }
                        else if (itemUnit.FractionalSalePrice is > 0m &&
                            grossAmount > itemUnit.FractionalSalePrice.Value * remainderPieces)
                        {
                            piecePrice = itemUnit.FractionalSalePrice.Value;
                            wholeUnitPrice = Math.Round((grossAmount - piecePrice * remainderPieces) / fullPackages,
                                6, MidpointRounding.AwayFromZero);
                        }
                    }

                    StockMovementPostDto CopyMovement(decimal quantity, decimal baseQuantity, decimal unitPrice)
                        => new()
                        {
                            ProductId = item.ProductId,
                            ProductUnitId = item.ProductUnitId,
                            StockLotId = item.StockLotId,
                            Quantity = quantity,
                            UsesNormalizedRetailQuantity = item.UsesNormalizedRetailQuantity,
                            QuantityPerUnitSnapshot = item.QuantityPerUnitSnapshot,
                            BaseQuantity = baseQuantity,
                            UnitPrice = unitPrice,
                            PurchasePrice = item.PurchasePrice,
                            SalePrice = item.SalePrice,
                            ExpiryDate = item.ExpiryDate,
                            TransactionType = item.TransactionType,
                            InvoiceId = item.InvoiceId,
                            VoucherId = item.VoucherId,
                            CasherId = item.CasherId,
                            CashierSessionId = item.CashierSessionId,
                            CustomerId = item.CustomerId,
                            TransactionDate = item.TransactionDate,
                            Notes = item.Notes,
                            ReferenceNumber = item.ReferenceNumber,
                            PurchaseAcquisitionCost = item.PurchaseAcquisitionCost,
                            SourcePurchaseLineId = item.SourcePurchaseLineId,
                            UpdateCatalogAverageCost = item.UpdateCatalogAverageCost
                        };

                    if (fullPackages > 0m)
                        expandedItems.Add(CopyMovement(-fullPackages, -fullPackages * factor, wholeUnitPrice));
                    expandedItems.Add(CopyMovement(-remainderQuantity, -remainderBaseQuantity, piecePrice));
                    TraceSaleMovement("stock.movement_split", item, item.Quantity,
                        -(fullPackages * factor + remainderBaseQuantity),
                        $"whole={fullPackages}\twhole_unit_price={wholeUnitPrice}\tremainder_quantity={remainderQuantity}\tremainder_base_quantity={remainderBaseQuantity}\tpiece_price={piecePrice}\tparts_per_unit={itemUnit.FractionalPartsPerUnit}");
                    continue;
                }

                // A POS sale return of a unit sold in pieces arrives as W.PPP with an
                // equivalent price. Record it like the sale: complete units at the unit
                // price, and pieces as a real part of the unit at the piece price.
                if (item.Quantity > 0m && item.ReturnOfInvoiceId.HasValue &&
                    item.RetailPartsPerUnit is >= 2m &&
                    item.Quantity != decimal.Truncate(item.Quantity) &&
                    ProductUnitService.TrySplitNormalizedRetailQuantity(
                        item.Quantity, item.RetailPartsPerUnit.Value, out var returnedUnits, out var returnedPieces) &&
                    returnedPieces > 0m)
                {
                    var parts = item.RetailPartsPerUnit.Value;
                    var factor = item.QuantityPerUnitSnapshot > 0m ? item.QuantityPerUnitSnapshot : 1m;
                    var piecesQuantity = returnedPieces / parts;
                    var realQuantity = returnedUnits + piecesQuantity;
                    var amount = item.Quantity * item.UnitPrice;
                    var piecePrice = returnedUnits == 0m
                        ? amount / returnedPieces
                        : item.RetailPiecePrice ?? amount / (returnedUnits * parts + returnedPieces);
                    var unitCost = item.PurchasePrice.HasValue
                        ? item.Quantity * item.PurchasePrice.Value / realQuantity
                        : (decimal?)null;

                    StockMovementPostDto CopyReturn(decimal quantity, decimal unitPrice)
                        => new()
                        {
                            ProductId = item.ProductId,
                            ProductUnitId = item.ProductUnitId,
                            StockLotId = item.StockLotId,
                            Quantity = quantity,
                            QuantityPerUnitSnapshot = item.QuantityPerUnitSnapshot,
                            BaseQuantity = Math.Round(quantity * factor, 6, MidpointRounding.AwayFromZero),
                            UnitPrice = Math.Round(unitPrice, 6, MidpointRounding.AwayFromZero),
                            PurchasePrice = unitCost,
                            SalePrice = amount / realQuantity,
                            ExpiryDate = item.ExpiryDate,
                            TransactionType = item.TransactionType,
                            InvoiceId = item.InvoiceId,
                            VoucherId = item.VoucherId,
                            CasherId = item.CasherId,
                            CashierSessionId = item.CashierSessionId,
                            CustomerId = item.CustomerId,
                            TransactionDate = item.TransactionDate,
                            Notes = item.Notes,
                            ReferenceNumber = item.ReferenceNumber,
                            StockDocumentId = item.StockDocumentId,
                            PurchaseAcquisitionCost = item.PurchaseAcquisitionCost.HasValue
                                ? item.PurchaseAcquisitionCost.Value * quantity / realQuantity
                                : null,
                            SourcePurchaseLineId = item.SourcePurchaseLineId,
                            UpdateCatalogAverageCost = item.UpdateCatalogAverageCost,
                            ReturnOfInvoiceId = item.ReturnOfInvoiceId,
                            ReturnOfInvoiceNumber = item.ReturnOfInvoiceNumber
                        };

                    if (returnedUnits > 0m)
                        expandedItems.Add(CopyReturn(returnedUnits, (amount - piecePrice * returnedPieces) / returnedUnits));
                    expandedItems.Add(CopyReturn(piecesQuantity, piecePrice));
                    continue;
                }

                expandedItems.Add(item);
            }

            items = expandedItems;
            var now = NowInJordan();
            var includeExpiredLots = await IncludeExpiredLotsForLegacyClearanceAsync();
            var touchedKeys = new HashSet<(int ProductId, int ProductUnitId)>();
            var outgoingProductIds = items
                .Where(item => item.Quantity < 0)
                .Select(item => item.ProductId)
                .Distinct()
                .ToList();
            var returnSources = items.Where(x => x.Quantity < 0 && x.SourcePurchaseLineId.HasValue)
                .Select(x => x.SourcePurchaseLineId!.Value).Distinct().ToList();
            var outgoingLotQueryTiming = Stopwatch.StartNew();
            var outgoingLots = outgoingProductIds.Count == 0
                ? new List<StockLot>()
                : await lotRepo.GetAllAsQueryable()
                    .Where(lot => outgoingProductIds.Contains(lot.ProductId) &&
                                  lot.Status == BatchStatus.Active &&
                                  (includeExpiredLots || !lot.ExpiryDate.HasValue || lot.ExpiryDate.Value >= now.Date || (lot.SourcePurchaseLineId.HasValue && returnSources.Contains(lot.SourcePurchaseLineId.Value))) &&
                                  (lot.RemainingBaseQuantity > 0 || lot.RemainingQuantity > 0)
                                  )
                    .ToListAsync();
            LogStockTiming("outgoing stock lots batch query", totalTiming, outgoingLotQueryTiming);
            var outgoingLotsByProduct = outgoingLots
                .GroupBy(lot => lot.ProductId)
                .ToDictionary(group => group.Key, group => group.ToList());

            var saleReturnLots = await LoadSaleReturnLotsAsync(items, transactionRepo, lotRepo);

            foreach (var dto in items)
            {
                touchedKeys.Add((dto.ProductId, dto.ProductUnitId));

                if (dto.Quantity > 0)
                {
                    var quantityPerUnit = dto.QuantityPerUnitSnapshot > 0 ? dto.QuantityPerUnitSnapshot : 1m;
                    var baseQuantity = dto.BaseQuantity != 0 ? dto.BaseQuantity : dto.Quantity * quantityPerUnit;
                    var expiryDate = dto.ExpiryDate.HasValue && dto.ExpiryDate.Value > DateTime.MinValue.AddDays(1)
                        ? dto.ExpiryDate
                        : null;
                    var lotQuantity = dto.Quantity;

                    // A POS sale return goes back to the lots the original sale took from.
                    if (dto.ReturnOfInvoiceId.HasValue)
                    {
                        var returnedBaseQuantity = baseQuantity;
                        saleReturnLots.TryGetValue((dto.ReturnOfInvoiceId.Value, dto.ProductId), out var sourceLots);
                        foreach (var source in sourceLots ?? new List<SaleReturnLot>())
                        {
                            var restoredBaseQuantity = Math.Min(baseQuantity, source.OpenBaseQuantity);
                            if (restoredBaseQuantity <= 0m)
                                continue;

                            var sourceLot = source.Lot;
                            var wasEmpty = GetEffectiveRemainingBaseQuantity(sourceLot) <= 0m;
                            sourceLot.RemainingBaseQuantity = GetEffectiveRemainingBaseQuantity(sourceLot) + restoredBaseQuantity;
                            sourceLot.RemainingQuantity = sourceLot.RemainingBaseQuantity /
                                (sourceLot.QuantityPerUnitSnapshot > 0 ? sourceLot.QuantityPerUnitSnapshot : 1m);
                            // Reopen only a lot that was closed because it ran out.
                            if (wasEmpty && sourceLot.Status == BatchStatus.Closed)
                            {
                                sourceLot.Status = BatchStatus.Active;
                                sourceLot.ClosedDate = null;
                                sourceLot.ClosedReason = null;
                            }
                            sourceLot.UpdatedDate = now;

                            await transactionRepo.AddAsync(new StockTransaction
                            {
                                ProductId = dto.ProductId,
                                ProductUnitId = dto.ProductUnitId,
                                StockLotId = sourceLot.Id,
                                Quantity = restoredBaseQuantity == returnedBaseQuantity
                                    ? dto.Quantity
                                    : restoredBaseQuantity / quantityPerUnit,
                                QuantityPerUnitSnapshot = quantityPerUnit,
                                BaseQuantity = restoredBaseQuantity,
                                UnitPrice = dto.UnitPrice,
                                ExpiryDate = sourceLot.ExpiryDate,
                                TransactionType = dto.TransactionType,
                                InvoiceId = dto.InvoiceId,
                                VoucherId = dto.VoucherId,
                                CasherId = dto.CasherId,
                                CashierSessionId = dto.CashierSessionId,
                                CustomerId = dto.CustomerId,
                                TransactionDate = dto.TransactionDate == default ? now : dto.TransactionDate,
                                Notes = dto.Notes,
                                ReferenceNumber = dto.ReferenceNumber,
                                StockDocumentId = dto.StockDocumentId,
                                CreatedDate = now,
                                UpdatedDate = now
                            });

                            source.OpenBaseQuantity -= restoredBaseQuantity;
                            baseQuantity -= restoredBaseQuantity;
                        }

                        if (baseQuantity <= 0m)
                            continue;

                        // What the sale's lots cannot take (a sale saved before lots were recorded)
                        // opens a lot, counted in real units rather than the W.PPP shortcut.
                        lotQuantity = baseQuantity / quantityPerUnit;
                    }

                    var lot = new StockLot
                    {
                        ProductId = dto.ProductId,
                        ProductUnitId = dto.ProductUnitId,
                        Quantity = lotQuantity,
                        RemainingQuantity = lotQuantity,
                        QuantityPerUnitSnapshot = quantityPerUnit,
                        BaseQuantity = baseQuantity,
                        RemainingBaseQuantity = baseQuantity,
                        PurchasePrice = dto.PurchaseAcquisitionCost.HasValue
                            ? PurchaseBonusCosting.EffectiveUnitCost(dto.PurchaseAcquisitionCost.Value, dto.Quantity)
                            : dto.PurchasePrice ?? 0m,
                        PurchaseAcquisitionCost = dto.PurchaseAcquisitionCost,
                        SourcePurchaseLineId = dto.SourcePurchaseLineId,
                        SalePrice = dto.SalePrice ?? dto.UnitPrice,
                        ExpiryDate = expiryDate,
                        Notes = dto.Notes,
                        Status = BatchStatus.Active,
                        CreatedDate = now,
                        UpdatedDate = now
                    };

                    await lotRepo.AddAsync(lot);

                    await transactionRepo.AddAsync(new StockTransaction
                    {
                        ProductId = dto.ProductId,
                        ProductUnitId = dto.ProductUnitId,
                        StockLot = lot,
                        Quantity = dto.ReturnOfInvoiceId.HasValue ? lotQuantity : dto.Quantity,
                        QuantityPerUnitSnapshot = quantityPerUnit,
                        BaseQuantity = baseQuantity,
                        UnitPrice = dto.UnitPrice,
                        ExpiryDate = expiryDate,
                        TransactionType = dto.TransactionType,
                        InvoiceId = dto.InvoiceId,
                        VoucherId = dto.VoucherId,
                        CasherId = dto.CasherId,
                        CashierSessionId = dto.CashierSessionId,
                        CustomerId = dto.CustomerId,
                        TransactionDate = dto.TransactionDate == default ? now : dto.TransactionDate,
                        Notes = dto.Notes,
                        ReferenceNumber = dto.ReferenceNumber,
                        StockDocumentId = dto.StockDocumentId,
                        CreatedDate = now,
                        UpdatedDate = now
                    });
                }
                else
                {
                    var requestedFactor = dto.QuantityPerUnitSnapshot > 0 ? dto.QuantityPerUnitSnapshot : 1m;
                    var selectedUnit = unitsById.TryGetValue(dto.ProductUnitId, out var loadedUnit)
                        ? loadedUnit
                        : new ProductUnit { QuantityPerUnit = requestedFactor };
                    // Recalculate fractional notation from the persisted unit definition at
                    // the final stock boundary. For example, 2.001 with two parts per unit
                    // means five pieces, so the physical stock deduction is 2.5 base units.
                    // Ordinary whole-quantity movements keep their existing BaseQuantity.
                    var isFractionalNotation = selectedUnit.AllowFractionalSale &&
                        selectedUnit.FractionalPartsPerUnit >= 2m &&
                        selectedUnit.FractionalPartsPerUnit == decimal.Truncate(selectedUnit.FractionalPartsPerUnit) &&
                        dto.Quantity != decimal.Truncate(dto.Quantity);
                    decimal remainingToConsumeBase;
                    if (dto.UsesNormalizedRetailQuantity)
                    {
                        if (!selectedUnit.AllowFractionalSale ||
                            !ProductUnitService.TryConvertNormalizedRetailQuantityToBaseQuantity(
                                Math.Abs(dto.Quantity), selectedUnit.FractionalPartsPerUnit, requestedFactor,
                                out remainingToConsumeBase))
                            return Result.Fail("Invalid normalized retail stock quantity.");
                    }
                    else
                    {
                        remainingToConsumeBase = isFractionalNotation &&
                            ProductUnitService.TryConvertPartialQuantityToBaseQuantity(
                                Math.Abs(dto.Quantity), selectedUnit.FractionalPartsPerUnit, requestedFactor,
                                out var convertedFractionalBaseQuantity)
                            ? convertedFractionalBaseQuantity
                            : dto.BaseQuantity != 0
                                ? Math.Abs(dto.BaseQuantity)
                                : Math.Abs(dto.Quantity) * requestedFactor;
                    }
                    TraceSaleMovement("stock.deduction_request", dto, dto.Quantity, -remainingToConsumeBase,
                        $"input_base_quantity={dto.BaseQuantity}\tallows_fractional_sale={selectedUnit.AllowFractionalSale}\tparts_per_unit={selectedUnit.FractionalPartsPerUnit}\tis_fractional_notation={isFractionalNotation}");
                    outgoingLotsByProduct.TryGetValue(dto.ProductId, out var availableLots);
                    var candidates = OrderAvailableLots(
                        GetAvailableLots(availableLots ?? Enumerable.Empty<StockLot>(), dto, includeExpiredLots),
                        costingMethod,
                        dto,
                        includeExpiredLots).ToList();
                    var totalAvailableBeforeConsumption = candidates.Sum(GetEffectiveRemainingBaseQuantity) / requestedFactor;

                    if (dto.SourcePurchaseLineId.HasValue && totalAvailableBeforeConsumption < Math.Abs(dto.Quantity))
                        return Result.Fail("Original purchase lot has insufficient remaining quantity / الكمية المتبقية في لوط الشراء الأصلي غير كافية.");

                    if (!candidates.Any())
                    {
                        return Result.Fail(await BuildInsufficientStockMessageAsync(
                            productRepo,
                            productUnitRepo,
                            unitRepo,
                            dto.ProductId,
                            dto.ProductUnitId,
                            0m));
                    }

                    foreach (var lot in candidates)
                    {
                        if (remainingToConsumeBase <= 0)
                            break;

                        var availableBase = GetEffectiveRemainingBaseQuantity(lot);
                        if (availableBase <= 0)
                            continue;

                        var consumedBaseQuantity = Math.Min(availableBase, remainingToConsumeBase);
                        if (consumedBaseQuantity <= 0)
                            continue;

                        // Keep the movement quantity in the same normalized notation
                        // shown on the POS line (for example 2.001), while
                        // BaseQuantity remains the physical stock quantity (2.5).
                        var consumedQuantity = GetAllocatedQuantity(
                            consumedBaseQuantity,
                            selectedUnit,
                            requestedFactor,
                            dto.Quantity);

                        lot.RemainingBaseQuantity = availableBase - consumedBaseQuantity;
                        lot.RemainingQuantity = lot.RemainingBaseQuantity / (lot.QuantityPerUnitSnapshot > 0 ? lot.QuantityPerUnitSnapshot : 1m);
                        if (lot.RemainingBaseQuantity <= 0)
                        {
                            lot.RemainingBaseQuantity = 0;
                            lot.RemainingQuantity = 0;
                            if (lot.Status == BatchStatus.Active)
                            {
                                lot.Status = BatchStatus.Closed;
                                lot.ClosedDate = now;
                                lot.ClosedReason = dto.Notes ?? "Batch fully consumed.";
                            }
                        }

                        lot.UpdatedDate = now;

                        var transactionUnitPrice = dto.SourcePurchaseLineId.HasValue || dto.UnitPrice != 0m
                            ? dto.UnitPrice
                            : lot.SalePrice;
                        TraceSaleMovement("stock.transaction", dto, -consumedQuantity, -consumedBaseQuantity,
                            $"lot_id={lot.Id}\tunit_price={transactionUnitPrice}\tremaining_lot_base_before={availableBase}\tremaining_lot_base_after={lot.RemainingBaseQuantity}");
                        await transactionRepo.AddAsync(new StockTransaction
                        {
                            ProductId = dto.ProductId,
                            ProductUnitId = dto.ProductUnitId,
                            StockLotId = lot.Id,
                            Quantity = -consumedQuantity,
                            QuantityPerUnitSnapshot = requestedFactor,
                            BaseQuantity = -consumedBaseQuantity,
                            UnitPrice = transactionUnitPrice,
                            ExpiryDate = lot.ExpiryDate,
                            TransactionType = dto.TransactionType,
                            InvoiceId = dto.InvoiceId,
                            VoucherId = dto.VoucherId,
                            CasherId = dto.CasherId,
                            CashierSessionId = dto.CashierSessionId,
                            CustomerId = dto.CustomerId,
                            TransactionDate = dto.TransactionDate == default ? now : dto.TransactionDate,
                            Notes = dto.Notes,
                            ReferenceNumber = dto.ReferenceNumber,
                            StockDocumentId = dto.StockDocumentId,
                            CreatedDate = now,
                            UpdatedDate = now
                        });

                        remainingToConsumeBase -= consumedBaseQuantity;
                    }

                    if (remainingToConsumeBase > 0)
                    {
                        return Result.Fail(await BuildInsufficientStockMessageAsync(
                            productRepo,
                            productUnitRepo,
                            unitRepo,
                            dto.ProductId,
                            dto.ProductUnitId,
                            totalAvailableBeforeConsumption));
                    }
                }
            }

            LogStockTiming("stock lot and transaction preparation", totalTiming, stepTiming);

            var requiresInitialCommit = items.Any(item => item.Quantity > 0);
            if (requiresInitialCommit)
            {
                await _uow.CommitAsync();
                LogStockTiming("stock movement database save", totalTiming, stepTiming);
            }
            else
            {
                PosPerformanceLogger.Write(
                    "stock movement initial database save skipped",
                    0,
                    totalTiming.ElapsedMilliseconds);
            }

            if (refreshStockSummary)
            {
                await SyncStockSummariesAsync(stockRepo, lotRepo, touchedKeys, now);
                LogStockTiming("stock summary synchronization", totalTiming, stepTiming);
            }
            else
            {
                PosPerformanceLogger.Write(
                    "stock summary synchronization deferred",
                    0,
                    totalTiming.ElapsedMilliseconds);
            }

            var averageCostKeys = items
                .Where(item => item.Quantity > 0 &&
                               item.TransactionType == TransactionType.Purchase &&
                               item.UpdateCatalogAverageCost && !item.PurchaseAcquisitionCost.HasValue)
                .Select(item => (item.ProductId, item.ProductUnitId))
                .Distinct()
                .ToList();
            foreach (var key in averageCostKeys)
                await UpdateProductUnitAverageCostAsync(productUnitRepo, lotRepo, key.ProductId, key.ProductUnitId, now);
            LogStockTiming("product average cost synchronization", totalTiming, stepTiming);

            var latestCardPrices = items
                .Where(item => item.Quantity > 0 &&
                               item.TransactionType == TransactionType.Purchase &&
                               item.UpdateCatalogAverageCost &&
                               item.PurchasePrice.GetValueOrDefault() > 0m &&
                               item.SalePrice.GetValueOrDefault() > 0m)
                .GroupBy(item => (item.ProductId, item.ProductUnitId))
                .Select(group => new
                {
                    group.Key.ProductId,
                    group.Key.ProductUnitId,
                    LatestPurchasePrice = group.Last().PurchasePrice!.Value,
                    LatestSalePrice = group.Last().SalePrice!.Value
                })
                .ToList();

            foreach (var latest in latestCardPrices)
            {
                var unit = await productUnitRepo.GetAllAsQueryable()
                    .FirstOrDefaultAsync(item => item.Id == latest.ProductUnitId && item.ProductId == latest.ProductId);
                if (unit == null)
                    continue;

                unit.PurchasePrice = latest.LatestPurchasePrice;
                unit.SalePrice = latest.LatestSalePrice;
                unit.UpdatedDate = now;
                await productUnitRepo.UpdateAsync(unit);
            }
            LogStockTiming("latest product-card prices synchronization", totalTiming, stepTiming);

            await _uow.CommitAsync();
            LogStockTiming("stock final database save", totalTiming, stepTiming);
            if (refreshCatalog)
                _posProductCatalogRefreshQueue?.Enqueue(productIds);
            PosPerformanceLogger.Write("stock posting total", totalTiming.ElapsedMilliseconds, totalTiming.ElapsedMilliseconds);
            return Result.Ok("Stock movement posted successfully.");
        }

        public async Task RefreshStockSummariesAsync(
            IEnumerable<int> productIds,
            CancellationToken cancellationToken = default)
        {
            var ids = productIds
                .Where(id => id > 0)
                .Distinct()
                .ToList();
            if (ids.Count == 0)
                return;

            var unitKeys = await _uow.GetRepository<ProductUnit>()
                .GetAllAsQueryable()
                .AsNoTracking()
                .Where(unit => ids.Contains(unit.ProductId))
                .Select(unit => new { unit.ProductId, ProductUnitId = unit.Id })
                .ToListAsync(cancellationToken);

            var keys = unitKeys
                .Select(unit => (unit.ProductId, unit.ProductUnitId))
                .ToList();
            if (keys.Count == 0)
                return;

            var now = NowInJordan();
            await SyncStockSummariesAsync(
                _uow.GetRepository<Stock>(),
                _uow.GetRepository<StockLot>(),
                keys,
                now);
            await _uow.CommitAsync();
        }

        [Conditional("DEBUG")]
        private static void TraceSaleMovement(string stage, StockMovementPostDto movement,
            decimal quantity, decimal baseQuantity, FormattableString details)
        {
            if (movement.TransactionType != TransactionType.Sale || !movement.InvoiceId.HasValue)
                return;

            PosPerformanceLogger.WriteQuantityTrace(stage, movement.ProductId, movement.ProductUnitId,
                quantity, baseQuantity, movement.QuantityPerUnitSnapshot,
                $"invoice_id={movement.InvoiceId}\t{FormattableString.Invariant(details)}");
        }

        private static void LogStockTiming(string step, Stopwatch totalTiming, Stopwatch stepTiming)
        {
            var stepMilliseconds = stepTiming.ElapsedMilliseconds;
            var totalMilliseconds = totalTiming.ElapsedMilliseconds;
            PosPerformanceLogger.Write(step, stepMilliseconds, totalMilliseconds);
            Debug.WriteLine($"[POS timing] {step}: {stepMilliseconds} ms (total {totalMilliseconds} ms)");
            stepTiming.Restart();
        }

        private static async Task UpdateProductUnitAverageCostAsync(
            IGenericRepository<ProductUnit> productUnitRepo,
            IGenericRepository<StockLot> lotRepo,
            int productId,
            int productUnitId,
            DateTime now)
        {
            var unit = await productUnitRepo.GetAllAsQueryable()
                .FirstOrDefaultAsync(item => item.Id == productUnitId && item.ProductId == productId);
            if (unit == null)
                return;

            var lots = await lotRepo.GetAllAsQueryable()
                .Where(lot => lot.ProductId == productId &&
                              lot.Status == BatchStatus.Active &&
                              lot.RemainingBaseQuantity > 0)
                .ToListAsync();
            var totalBaseQuantity = lots.Sum(lot => lot.RemainingBaseQuantity);
            if (totalBaseQuantity <= 0)
                return;

            var totalBaseValue = lots.Sum(lot =>
            {
                var factor = lot.QuantityPerUnitSnapshot > 0 ? lot.QuantityPerUnitSnapshot : 1m;
                return lot.RemainingBaseQuantity * (lot.PurchasePrice / factor);
            });
            var selectedFactor = unit.QuantityPerUnit > 0 ? unit.QuantityPerUnit : 1m;
            unit.PurchasePrice = Math.Round((totalBaseValue / totalBaseQuantity) * selectedFactor, 3);
            unit.UpdatedDate = now;
            await productUnitRepo.UpdateAsync(unit);
        }

        private static IQueryable<StockLot> GetAvailableLotsQuery(
            IGenericRepository<StockLot> lotRepo,
            int productId,
            StockMovementPostDto? hint = null)
        {
            IQueryable<StockLot> query = lotRepo.GetAllAsQueryable()
                .Where(l => l.ProductId == productId &&
                            l.Status == BatchStatus.Active &&
                            (!l.ExpiryDate.HasValue || l.ExpiryDate.Value >= DateTime.Today) &&
                            (l.RemainingBaseQuantity > 0 || l.RemainingQuantity > 0)
                            );

            if (hint?.ProductUnitId > 0)
                query = query.Where(l => l.ProductUnitId == hint.ProductUnitId);

            if (hint?.StockLotId is > 0)
            {
                query = query
                    .OrderByDescending(l => l.Id == hint.StockLotId)
                    .ThenBy(l => l.ExpiryDate == null ? 1 : 0)
                    .ThenBy(l => l.ExpiryDate)
                    .ThenBy(l => l.CreatedDate);
                return query;
            }

            var hasHint = hint?.ExpiryDate.HasValue == true ||
                          hint?.PurchasePrice.HasValue == true ||
                          hint?.SalePrice.HasValue == true;

            if (hasHint)
            {
                query = query.OrderByDescending(l =>
                        l.ExpiryDate == hint!.ExpiryDate &&
                        (!hint.PurchasePrice.HasValue || l.PurchasePrice == hint.PurchasePrice.Value) &&
                        (!hint.SalePrice.HasValue || l.SalePrice == hint.SalePrice.Value))
                    .ThenBy(l => l.ExpiryDate == null ? 1 : 0)
                    .ThenBy(l => l.ExpiryDate)
                    .ThenBy(l => l.CreatedDate);
            }
            else
            {
                query = query
                    .OrderBy(l => l.ExpiryDate == null ? 1 : 0)
                    .ThenBy(l => l.ExpiryDate)
                    .ThenBy(l => l.CreatedDate);
            }

            return query;
        }

        private static IEnumerable<StockLot> GetAvailableLots(
            IEnumerable<StockLot> lots,
            StockMovementPostDto? hint = null,
            bool includeExpiredLots = false)
        {
            var availableLots = lots.Where(lot =>
                lot.Status == BatchStatus.Active &&
                (includeExpiredLots || !lot.ExpiryDate.HasValue || lot.ExpiryDate.Value.Date >= DateTime.Today || hint?.SourcePurchaseLineId.HasValue == true) &&
                GetEffectiveRemainingBaseQuantity(lot) > 0
                );

            if (hint?.SourcePurchaseLineId is > 0)
                availableLots = availableLots.Where(lot => lot.SourcePurchaseLineId == hint.SourcePurchaseLineId
                    && lot.ProductUnitId == hint.ProductUnitId);

            if (hint?.StockLotId is > 0)
            {
                return availableLots
                    .OrderByDescending(lot => lot.Id == hint.StockLotId)
                    .ThenBy(lot => lot.ExpiryDate == null ? 1 : 0)
                    .ThenBy(lot => lot.ExpiryDate)
                    .ThenBy(lot => lot.CreatedDate);
            }

            var hasHint = hint?.ExpiryDate.HasValue == true ||
                          hint?.PurchasePrice.HasValue == true ||
                          hint?.SalePrice.HasValue == true;

            if (hasHint)
            {
                return availableLots
                    .OrderByDescending(lot =>
                        lot.ExpiryDate == hint!.ExpiryDate &&
                        (!hint.PurchasePrice.HasValue || lot.PurchasePrice == hint.PurchasePrice.Value) &&
                        (!hint.SalePrice.HasValue || lot.SalePrice == hint.SalePrice.Value))
                    .ThenBy(lot => lot.ExpiryDate == null ? 1 : 0)
                    .ThenBy(lot => lot.ExpiryDate)
                    .ThenBy(lot => lot.CreatedDate);
            }

            return availableLots
                .OrderBy(lot => lot.ExpiryDate == null ? 1 : 0)
                .ThenBy(lot => lot.ExpiryDate)
                .ThenBy(lot => lot.CreatedDate);
        }

        private static IEnumerable<StockLot> OrderAvailableLots(
            IEnumerable<StockLot> lots,
            InventoryCostingMethod costingMethod,
            StockMovementPostDto? hint = null,
            bool includeExpiredLots = false)
        {
            var ordered = lots.Where(lot =>
                lot.Status == BatchStatus.Active &&
                (includeExpiredLots || !lot.ExpiryDate.HasValue || lot.ExpiryDate.Value.Date >= DateTime.Today || hint?.SourcePurchaseLineId.HasValue == true) &&
                GetEffectiveRemainingBaseQuantity(lot) > 0
                );

            if (hint?.StockLotId is > 0)
            {
                return costingMethod switch
                {
                    InventoryCostingMethod.FIFO => ordered
                        .OrderByDescending(lot => lot.Id == hint.StockLotId)
                        .ThenBy(lot => lot.CreatedDate)
                        .ThenBy(lot => lot.Id),
                    InventoryCostingMethod.FEFO => ordered
                        .OrderByDescending(lot => lot.Id == hint.StockLotId)
                        .ThenBy(lot => lot.ExpiryDate == null ? 1 : 0)
                        .ThenBy(lot => lot.ExpiryDate)
                        .ThenBy(lot => lot.CreatedDate)
                        .ThenBy(lot => lot.Id),
                    _ => ordered
                        .OrderByDescending(lot => lot.Id == hint.StockLotId)
                        .ThenBy(lot => lot.ExpiryDate == null ? 1 : 0)
                        .ThenBy(lot => lot.ExpiryDate)
                        .ThenBy(lot => lot.CreatedDate)
                        .ThenBy(lot => lot.Id)
                };
            }

            return costingMethod switch
            {
                InventoryCostingMethod.FIFO => ordered
                    .OrderBy(lot => lot.CreatedDate)
                    .ThenBy(lot => lot.Id),
                InventoryCostingMethod.FEFO => ordered
                    .OrderBy(lot => lot.ExpiryDate == null ? 1 : 0)
                    .ThenBy(lot => lot.ExpiryDate)
                    .ThenBy(lot => lot.CreatedDate)
                    .ThenBy(lot => lot.Id),
                _ => ordered
                    .OrderBy(lot => lot.ExpiryDate == null ? 1 : 0)
                    .ThenBy(lot => lot.ExpiryDate)
                    .ThenBy(lot => lot.CreatedDate)
                    .ThenBy(lot => lot.Id)
            };
        }

        private async Task<InventoryCostingMethod> GetCurrentCostingMethodAsync()
        {
            if (_inventoryCostingSettingsService == null)
                return InventoryCostingMethod.WeightedAverage;

            return await _inventoryCostingSettingsService.GetCurrentMethodAsync();
        }

        private async Task<bool> IncludeExpiredLotsForLegacyClearanceAsync()
        {
            return _inventoryCostingSettingsService != null
                && await _inventoryCostingSettingsService.GetLegacyClearanceModeAsync();
        }

        private static decimal ConvertLotCostToRequestedUnit(StockLot lot, decimal requestedFactor)
        {
            var lotFactor = lot.QuantityPerUnitSnapshot > 0 ? lot.QuantityPerUnitSnapshot : 1m;
            var targetFactor = requestedFactor > 0 ? requestedFactor : 1m;
            var unitCost = lot.PurchaseAcquisitionCost.HasValue && lot.Quantity > 0m
                ? lot.PurchaseAcquisitionCost.Value / lot.Quantity : lot.PurchasePrice;
            return Math.Round((unitCost / lotFactor) * targetFactor, lot.PurchaseAcquisitionCost.HasValue ? 6 : 3);
        }

        private async Task SyncStockSummariesAsync(
            IGenericRepository<Stock> stockRepo,
            IGenericRepository<StockLot> lotRepo,
            IEnumerable<(int ProductId, int ProductUnitId)> touchedKeys,
            DateTime now,
            bool? includeExpiredLotsOverride = null)
        {
            var keys = touchedKeys
                .Distinct()
                .ToList();
            if (keys.Count == 0)
                return;

            var productIds = keys.Select(key => key.ProductId).Distinct().ToList();
            var productUnitIds = keys.Select(key => key.ProductUnitId).Distinct().ToList();
            var includeExpiredLots = includeExpiredLotsOverride
                ?? await IncludeExpiredLotsForLegacyClearanceAsync();
            var lotsQueryTiming = Stopwatch.StartNew();
            var lots = await lotRepo.GetAllAsQueryable()
                .Where(l => productIds.Contains(l.ProductId) &&
                            productUnitIds.Contains(l.ProductUnitId) &&
                            l.Status == BatchStatus.Active &&
                            (includeExpiredLots || !l.ExpiryDate.HasValue || l.ExpiryDate.Value >= now.Date) &&
                            l.RemainingQuantity > 0
                            )
                .ToListAsync();
            LogStockTiming("stock summary lots query", lotsQueryTiming, lotsQueryTiming);

            var stocksQueryTiming = Stopwatch.StartNew();
            var stocks = await stockRepo.GetAllAsQueryable()
                .Where(s => productIds.Contains(s.ProductId) &&
                            productUnitIds.Contains(s.ProductUnitId))
                .ToListAsync();
            LogStockTiming("stock summary records query", stocksQueryTiming, stocksQueryTiming);

            var recalculationTiming = Stopwatch.StartNew();
            var lotsByKey = lots
                .GroupBy(lot => (lot.ProductId, lot.ProductUnitId))
                .ToDictionary(group => group.Key, group => group.ToList());
            // Older data can contain multiple summary rows for the same product/unit,
            // especially when rows were created under different warehouses. The summary
            // synchronization key does not include warehouse, so choose the latest row
            // deterministically instead of crashing with a duplicate dictionary key.
            var stocksByKey = stocks
                .GroupBy(stock => (stock.ProductId, stock.ProductUnitId))
                .ToDictionary(
                    group => group.Key,
                    group => group
                        .OrderByDescending(stock => stock.UpdatedDate)
                        .ThenByDescending(stock => stock.Id)
                        .First());

            foreach (var key in keys)
            {
                lotsByKey.TryGetValue(key, out var keyLots);
                keyLots ??= new List<StockLot>();

                var currentLot = keyLots
                    .OrderByDescending(lot => lot.CreatedDate)
                    .FirstOrDefault();
                var summaryFactor = currentLot?.QuantityPerUnitSnapshot > 0
                    ? currentLot.QuantityPerUnitSnapshot
                    : 1m;
                var weightedPurchasePrice = CalculateWeightedAverageUnitCost(keyLots, summaryFactor);

                if (!stocksByKey.TryGetValue(key, out var stock))
                {
                    await stockRepo.AddAsync(new Stock
                    {
                        ProductId = key.ProductId,
                        ProductUnitId = key.ProductUnitId,
                        Quantity = keyLots.Sum(lot => lot.RemainingQuantity),
                        PurchasePrice = weightedPurchasePrice,
                        SalePrice = currentLot?.SalePrice ?? 0m,
                        CreatedDate = now,
                        UpdatedDate = now
                    });
                    continue;
                }

                stock.Quantity = keyLots.Sum(lot => lot.RemainingQuantity);
                stock.PurchasePrice = weightedPurchasePrice;
                stock.SalePrice = currentLot?.SalePrice ?? 0m;
                stock.UpdatedDate = now;
            }

            LogStockTiming("stock summary in-memory recalculation", recalculationTiming, recalculationTiming);
        }

        private async Task SyncStockSummaryAsync(
            IGenericRepository<Stock> stockRepo,
            IGenericRepository<StockLot> lotRepo,
            int productId,
            int productUnitId,
            DateTime now)
        {
            var includeExpiredLots = await IncludeExpiredLotsForLegacyClearanceAsync();
            var lots = await lotRepo.GetAllAsQueryable()
                .Where(l => l.ProductId == productId &&
                            l.ProductUnitId == productUnitId &&
                            l.Status == BatchStatus.Active &&
                            (includeExpiredLots || !l.ExpiryDate.HasValue || l.ExpiryDate.Value >= now.Date) &&
                            l.RemainingQuantity > 0
                            )
                .OrderBy(l => l.ExpiryDate == null ? 1 : 0)
                .ThenBy(l => l.ExpiryDate)
                .ThenBy(l => l.CreatedDate)
                .ToListAsync();

            var stock = stockRepo.GetAllAsQueryable()
                .FirstOrDefault(s => s.ProductId == productId && s.ProductUnitId == productUnitId);

            var currentLot = lots.OrderByDescending(l => l.CreatedDate).FirstOrDefault();
            var summaryFactor = currentLot?.QuantityPerUnitSnapshot > 0
                ? currentLot.QuantityPerUnitSnapshot
                : 1m;
            var weightedPurchasePrice = CalculateWeightedAverageUnitCost(lots, summaryFactor);
            if (stock == null)
            {
                stock = new Stock
                {
                    ProductId = productId,
                    ProductUnitId = productUnitId,
                    Quantity = lots.Sum(l => l.RemainingQuantity),
                    PurchasePrice = weightedPurchasePrice,
                    SalePrice = currentLot?.SalePrice ?? 0m,
                    CreatedDate = now,
                    UpdatedDate = now
                };
                await stockRepo.AddAsync(stock);
                return;
            }

            stock.Quantity = lots.Sum(l => l.RemainingQuantity);
            stock.PurchasePrice = weightedPurchasePrice;
            stock.SalePrice = currentLot?.SalePrice ?? 0m;
            stock.UpdatedDate = now;
            await stockRepo.UpdateAsync(stock);

        }

        public async Task RefreshAllStockSummariesAsync()
        {
            // This operation can outlive the settings dialog's scoped service
            // when the user closes the window while the full recalculation is
            // still running. Use a dedicated context/UOW for the whole job.
            if (_contextFactory != null)
            {
                await using var refreshContext = await _contextFactory.CreateDbContextAsync();
                refreshContext.Database.SetCommandTimeout(180);
                using var refreshUow = new UOW(refreshContext, _mapper);

                var includeExpiredLots = await refreshContext.AppSettings
                    .AsNoTracking()
                    .Where(setting => setting.Key == InventoryCostingSettingsService.LegacyClearanceModeKey)
                    .Select(setting => setting.Value)
                    .FirstOrDefaultAsync() is string enabledValue
                    && bool.TryParse(enabledValue, out var enabled)
                    && enabled;
                var lotRepo = refreshUow.GetRepository<StockLot>();
                var stockRepo = refreshUow.GetRepository<Stock>();
                var now = NowInJordan();
                var keys = await lotRepo.GetAllAsQueryable()
                    .Where(lot => lot.Status == BatchStatus.Active &&
                                  (lot.RemainingBaseQuantity > 0 || lot.RemainingQuantity > 0))
                    .Select(lot => new { lot.ProductId, lot.ProductUnitId })
                    .Distinct()
                    .ToListAsync();

                await SyncStockSummariesAsync(
                    stockRepo,
                    lotRepo,
                    keys.Select(key => (key.ProductId, key.ProductUnitId)),
                    now,
                    includeExpiredLots);
                await refreshUow.CommitAsync();
                return;
            }

            var lotRepoFallback = _uow.GetRepository<StockLot>();
            var stockRepoFallback = _uow.GetRepository<Stock>();
            var fallbackNow = NowInJordan();
            var keysFallback = await lotRepoFallback.GetAllAsQueryable()
                .Where(lot => lot.Status == BatchStatus.Active &&
                              (lot.RemainingBaseQuantity > 0 || lot.RemainingQuantity > 0))
                .Select(lot => new { lot.ProductId, lot.ProductUnitId })
                .Distinct()
                .ToListAsync();

            await SyncStockSummariesAsync(
                stockRepoFallback,
                lotRepoFallback,
                keysFallback.Select(key => (key.ProductId, key.ProductUnitId)),
                fallbackNow);
            await _uow.CommitAsync();
        }

        private async Task<bool> IsLotUsedAsync(StockLot lot)
        {
            if (lot.RemainingQuantity != lot.Quantity)
                return true;

            if (lot.Status != BatchStatus.Active)
                return true;

            var transactionRepo = _uow.GetRepository<StockTransaction>();
            var adjustmentRepo = _uow.GetRepository<StockAdjustment>();

            var transactionQuery = transactionRepo.GetAllAsQueryable();
            var hasTransactions = await transactionQuery
                .AnyAsync(x => x.StockLotId == lot.Id && x.BaseQuantity < 0);
            if (hasTransactions)
                return true;

            var adjustmentQuery = adjustmentRepo.GetAllAsQueryable();
            return await adjustmentQuery
                .AnyAsync(x => x.StockLotId == lot.Id || x.NewStockLotId == lot.Id);
        }

        private static StockLot CreateLinkedLot(
            StockLot sourceLot,
            decimal quantity,
            decimal quantityPerUnit,
            decimal purchasePrice,
            decimal salePrice,
            DateTime? expiryDate,
            string notes,
            DateTime now)
        {
            var baseQuantity = quantity * quantityPerUnit;
            return new StockLot
            {
                ProductId = sourceLot.ProductId,
                ProductUnitId = sourceLot.ProductUnitId,
                Quantity = quantity,
                RemainingQuantity = quantity,
                QuantityPerUnitSnapshot = quantityPerUnit,
                BaseQuantity = baseQuantity,
                RemainingBaseQuantity = baseQuantity,
                PurchasePrice = purchasePrice,
                SalePrice = salePrice,
                ExpiryDate = expiryDate,
                Notes = notes,
                Status = BatchStatus.Active,
                CreatedDate = now,
                UpdatedDate = now
            };
        }

        private static StockTransaction CreateTransaction(
            int productId,
            int productUnitId,
            StockLot stockLot,
            StockAdjustment adjustment,
            decimal quantity,
            decimal baseQuantity,
            decimal unitPrice,
            DateTime? expiryDate,
            TransactionType transactionType,
            DateTime transactionDate,
            string? referenceNumber,
            string? notes,
            int? userId,
            bool positiveMovement)
        {
            return new StockTransaction
            {
                ProductId = productId,
                ProductUnitId = productUnitId,
                StockLot = stockLot,
                StockAdjustment = adjustment,
                Quantity = quantity,
                QuantityPerUnitSnapshot = stockLot.QuantityPerUnitSnapshot > 0 ? stockLot.QuantityPerUnitSnapshot : 1m,
                BaseQuantity = baseQuantity,
                UnitPrice = unitPrice,
                ExpiryDate = expiryDate,
                TransactionType = transactionType,
                CasherId = userId,
                TransactionDate = transactionDate,
                Notes = notes,
                ReferenceNumber = referenceNumber ?? (positiveMovement ? "ADJ-IN" : "ADJ-OUT"),
                CreatedDate = adjustment.CreatedDate,
                UpdatedDate = adjustment.UpdatedDate
            };
        }

        private static async Task<string> BuildInsufficientStockMessageAsync(
            IGenericRepository<Product> productRepo,
            IGenericRepository<ProductUnit> productUnitRepo,
            IGenericRepository<Unit> unitRepo,
            int productId,
            int productUnitId,
            decimal availableQuantity)
        {
            var product = await productRepo.GetByIdAsync(productId);
            var productUnit = await productUnitRepo.GetByIdAsync(productUnitId);
            Unit? unit = null;

            if (productUnit != null && productUnit.UnitId > 0)
                unit = await unitRepo.GetByIdAsync(productUnit.UnitId);

            var productName = !string.IsNullOrWhiteSpace(product?.Name)
                ? product.Name
                : $"#{productId}";
            var unitName = !string.IsNullOrWhiteSpace(unit?.Name)
                ? unit.Name
                : $"#{productUnitId}";

            return availableQuantity > 0
                ? $"Insufficient stock for \"{productName}\" in unit \"{unitName}\". Available quantity: {availableQuantity:0.###}."
                : $"Stock not available for \"{productName}\" in unit \"{unitName}\".";
        }

        private static DateTime NowInJordan()
        {
            var jordanTime = TimeZoneInfo.FindSystemTimeZoneById("Jordan Standard Time");
            return TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, jordanTime);
        }
    }

    public interface IStockService : IGenericService<Stock, StockWriteDto, StockReadDto>
    {
        Task<Result> PostMovementAsync(StockMovementPostDto dto);
        Task<Result> PostMovementsAsync(
            IEnumerable<StockMovementPostDto> dtos,
            bool refreshCatalog = true,
            bool refreshStockSummary = true);
        Task RefreshStockSummariesAsync(IEnumerable<int> productIds, CancellationToken cancellationToken = default);
        Task RefreshAllStockSummariesAsync();
        Task<Result<List<StockLotAllocationDto>>> AllocateOutgoingAsync(IEnumerable<StockAllocationRequestDto> requests);
        Task<Result<decimal>> GetAvailableQuantityInUnitAsync(int productId, int productUnitId);
        Task<Result<List<StockAvailabilityDto>>> GetAvailableQuantitiesInUnitsAsync(IEnumerable<StockAllocationRequestDto> requests);
        Task<Result<PagedResult<PosBrowseItemDto>>> GetPosBrowsePageAsync(int pageNumber, int pageSize, string? searchText, int? subCategoryId);
        Task<Result<List<PosProductSearchResultDto>>> SearchPosProductsAsync(string searchText, int maxResults = 100, int? supplierId = null);
        Task<Result<List<PosProductSearchResultDto>>> SearchPosProductsAsync(string? productName, string? barcode, int maxResults = 100, int? supplierId = null, CancellationToken cancellationToken = default);
        Task<Result<List<PosProductSearchResultDto>>> GetPosProductCatalogAsync(CancellationToken cancellationToken = default);
        Task<Result<List<PosProductSearchResultDto>>> GetPosProductStockAsync(IEnumerable<int> productIds, CancellationToken cancellationToken = default);
        Task<Result<List<SubCategoryReadDto>>> GetPosBrowseSubCategoriesAsync();
        Task<Result<List<StockBatchLookupDto>>> GetBatchLookupAsync(int? productId = null);
        Task<Result<PagedResult<StockBatchLookupDto>>> GetBatchLookupPageAsync(int productId, int pageNumber = 1, int pageSize = 80, string? searchText = null);
        Task<Result<List<PosStockLotOptionDto>>> GetPosStockLotOptionsAsync(int productId, int productUnitId);
        Task<HashSet<int>> GetMultiLotProductIdsAsync();
        Task<Result<Dictionary<int, decimal>>> GetPurchaseLineSalePricesAsync(IEnumerable<int> sourcePurchaseLineIds);
        Task<bool> HasExpiredStockAsync(DateTime? asOfDate = null);
        Task<Result<StockLotUpdateDto>> UpdateBatchMetadataAsync(StockLotUpdateDto dto);
        Task<Result<StockAdjustmentWriteDto>> CreateAdjustmentAsync(StockAdjustmentWriteDto dto);
    }

    public class StockMovementPostDto
    {
        public int ProductId { get; set; }
        public int ProductUnitId { get; set; }
        public int? StockLotId { get; set; }
        public decimal Quantity { get; set; }
        public bool UsesNormalizedRetailQuantity { get; set; }
        public decimal QuantityPerUnitSnapshot { get; set; }
        public decimal BaseQuantity { get; set; }
        public decimal UnitPrice { get; set; }
        public decimal? PurchasePrice { get; set; }
        public decimal? SalePrice { get; set; }
        public DateTime? ExpiryDate { get; set; }
        public TransactionType TransactionType { get; set; }
        public int? InvoiceId { get; set; }
        public int? VoucherId { get; set; }
        public int? CasherId { get; set; }
        public int? CashierSessionId { get; set; }
        public int? CustomerId { get; set; }
        public DateTime TransactionDate { get; set; }
        public string? Notes { get; set; }
        public string? ReferenceNumber { get; set; }
        // Stock document (stock in / stock out) that created this movement.
        public int? StockDocumentId { get; set; }
        public decimal? PurchaseAcquisitionCost { get; set; }
        public int? SourcePurchaseLineId { get; set; }
        public bool UpdateCatalogAverageCost { get; set; }
        // POS sale return: the sale invoice whose stock is put back, and its document number.
        public int? ReturnOfInvoiceId { get; set; }
        public string? ReturnOfInvoiceNumber { get; set; }
        // POS sale return of a unit sold in pieces: pieces per unit and the refunded price of one piece.
        public decimal? RetailPartsPerUnit { get; set; }
        public decimal? RetailPiecePrice { get; set; }
    }

    public class StockAllocationRequestDto
    {
        public int RequestIndex { get; set; }
        public int ProductId { get; set; }
        public int ProductUnitId { get; set; }
        public decimal Quantity { get; set; }
        public bool UsesNormalizedRetailQuantity { get; set; }
        public int? PreferredStockLotId { get; set; }
    }

    public class StockAvailabilityDto
    {
        public int ProductId { get; set; }
        public int ProductUnitId { get; set; }
        public decimal AvailableQuantity { get; set; }
    }

    public class StockLotAllocationDto
    {
        public int RequestIndex { get; set; }
        public int StockLotId { get; set; }
        public int ProductId { get; set; }
        public int ProductUnitId { get; set; }
        public decimal Quantity { get; set; }
        public decimal QuantityPerUnitSnapshot { get; set; }
        public decimal BaseQuantity { get; set; }
        public decimal AvailableQuantityAfterAllocation { get; set; }
        public decimal PurchasePrice { get; set; }
        public bool HasAllocatedPurchaseCost { get; set; }
        public decimal SalePrice { get; set; }
        public DateTime? ExpiryDate { get; set; }
    }

    public class PosStockLotOptionDto
    {
        public int StockLotId { get; set; }
        public DateTime? ExpiryDate { get; set; }
        public decimal AvailableQuantity { get; set; }
        public decimal SalePrice { get; set; }
        public decimal QuantityPerUnitSnapshot { get; set; }
    }
}
