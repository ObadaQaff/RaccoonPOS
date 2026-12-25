using Microsoft.EntityFrameworkCore;
using RaccoonWarehouse.Core.Interface;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.InvoiceLines;
using RaccoonWarehouse.Domain.Invoices;
using RaccoonWarehouse.Domain.Products;
using RaccoonWarehouse.Domain.ProductUnits;
using RaccoonWarehouse.Domain.Reports.Products.Dtos;
using RaccoonWarehouse.Domain.Reports.Products.Filters;
using RaccoonWarehouse.Domain.Reports.Stocks.Dtos;
using RaccoonWarehouse.Domain.Reports.Stocks.Filters;
using RaccoonWarehouse.Domain.Stock;
using RaccoonWarehouse.Domain.Stock.DTOs;
using RaccoonWarehouse.Domain.StockAdjustments;
using RaccoonWarehouse.Domain.StockDocuments;
using RaccoonWarehouse.Domain.Stock.Filters;
using RaccoonWarehouse.Domain.StockItems;
using RaccoonWarehouse.Domain.StockLots;
using RaccoonWarehouse.Domain.StockTransactions;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace RaccoonWarehouse.Application.Service.Stocks
{
    public class StockReportService : IStockReportService
    {
        private readonly IUOW _uow;

        public StockReportService(IUOW uow)
        {
            _uow = uow;
        }

        /// <summary>
        /// Product ids whose main barcode (ITEMCODE, exact or partial), unit alternate barcode,
        /// or any extra unit barcode (ProductUnitBarcodes) matches the scanned/typed text.
        /// Scanner prefixes / GS1 are stripped first (same rules as the POS).
        /// </summary>
        public async Task<HashSet<int>> FindProductIdsByBarcodeAsync(string? barcode)
        {
            var query = BuildBarcodeProductIdsQuery(barcode);
            if (query == null)
                return new HashSet<int>();

            var ids = await query.ToListAsync();
            return ids.ToHashSet();
        }

        private IQueryable<int>? BuildBarcodeProductIdsQuery(string? barcode)
            => RaccoonWarehouse.Application.Service.Products.ProductBarcodeQuery
                .MatchingProductIds(_uow.GetRepository<Product>().AsQueryable().AsNoTracking(), barcode);

        public async Task<List<CurrentStockDto>> GetCurrentStockAsync(string? searchText = null, DateTime? asOfDate = null, int? supplierId = null)
        {
            if (asOfDate.HasValue)
            {
                var balanceRows = await GetStockBalanceByDateAsync(asOfDate.Value);
                var currentPriceRows = await GetCurrentStockAsync(null, null, supplierId);
                var currentPricesByProduct = currentPriceRows
                    .GroupBy(x => x.ProductId)
                    .ToDictionary(group => group.Key, group => group.First());
                var normalizedDateSearch = string.IsNullOrWhiteSpace(searchText) ? null : searchText.Trim();
                var dateSearchProductIds = normalizedDateSearch == null
                    ? new HashSet<int>()
                    : await FindProductIdsByBarcodeAsync(normalizedDateSearch);
                return balanceRows
                    .Where(x => (!supplierId.HasValue || supplierId.Value <= 0 || x.SupplierId == supplierId.Value) &&
                                (normalizedDateSearch == null ||
                                (x.ProductName?.Contains(normalizedDateSearch, StringComparison.OrdinalIgnoreCase) ?? false) ||
                                dateSearchProductIds.Contains(x.ProductId) ||
                                (x.ITEMCODE?.Contains(normalizedDateSearch, StringComparison.OrdinalIgnoreCase) ?? false)))
                    .Select(x => new CurrentStockDto
                    {
                        ProductId = x.ProductId,
                        ProductName = x.ProductName,
                        SupplierId = x.SupplierId,
                        SupplierName = x.SupplierName,
                        ITEMCODE = x.ITEMCODE ?? string.Empty,
                        UnitName = x.UnitName,
                        Quantity = x.Quantity,
                        MinimumQuantity = x.MinimumQuantity,
                        PurchasePrice = currentPricesByProduct.TryGetValue(x.ProductId, out var currentPrice)
                            ? currentPrice.PurchasePrice
                            : 0m,
                        SalePrice = currentPricesByProduct.TryGetValue(x.ProductId, out currentPrice)
                            ? currentPrice.SalePrice
                            : 0m,
                        TaxRate = currentPricesByProduct.TryGetValue(x.ProductId, out currentPrice)
                            ? currentPrice.TaxRate
                            : null,
                        NearestExpiryDate = x.NearestExpiryDate,
                        Lots = currentPricesByProduct.TryGetValue(x.ProductId, out currentPrice)
                            ? currentPrice.Lots
                            : new List<CurrentStockLotDto>()
                    })
                    .OrderBy(x => x.ProductName)
                    .ToList();
            }
            var repo = _uow.GetRepository<Stock>();

            IQueryable<Stock> query = repo.AsQueryable()
                .AsNoTracking()
                .Include(s => s.Product)
                    .ThenInclude(p => p.Supplier)
                .Include(s => s.Product)
                    .ThenInclude(p => p.ProductUnits)
                        .ThenInclude(pu => pu.Unit)
                .Include(s => s.ProductUnit)
                    .ThenInclude(pu => pu.Unit);

            var normalizedSearch = string.IsNullOrWhiteSpace(searchText)
                ? null
                : searchText.Trim();

            if (supplierId.HasValue && supplierId.Value > 0)
                query = query.Where(s => s.Product.SupplierId == supplierId.Value);

            if (!string.IsNullOrWhiteSpace(normalizedSearch))
            {
                var barcodeProductIds = BuildBarcodeProductIdsQuery(normalizedSearch);
                query = barcodeProductIds == null
                    ? query.Where(s =>
                        s.Product != null &&
                        s.Product.Name != null && s.Product.Name.Contains(normalizedSearch))
                    : query.Where(s =>
                        s.Product != null &&
                        ((s.Product.Name != null && s.Product.Name.Contains(normalizedSearch)) ||
                         barcodeProductIds.Contains(s.ProductId)));
            }

            var stocks = LatestStockSummaryRows(await query.ToListAsync());
            var nearestLots = await GetNearestLotsByProductAsync();
            var fallbackBarcodes = await GetFallbackBarcodesByProductAsync();
            var currentLotsByProduct = await GetCurrentLotsByProductAsync(stocks.Select(stock => stock.ProductId).Distinct().ToList());

            return stocks
                .GroupBy(s => s.ProductId)
                .Select(group =>
                {
                    var sample = group.First();
                    var saleUnit = GetSaleUnit(sample.Product, sample.ProductUnit);
                    var saleUnitStock = saleUnit == null
                        ? null
                        : group.FirstOrDefault(stock => stock.ProductUnitId == saleUnit.Id);
                    saleUnitStock ??= sample;
                    var nearestLot = nearestLots.TryGetValue(group.Key, out var lot) ? lot : null;
                    var totalBaseQuantity = group.Sum(GetNormalizedStockQuantity);
                    var saleUnitFactor = GetUnitFactor(saleUnit);
                    // Owner decision: this report is shown in the base (smallest) unit. Every number of a
                    // row is in the unit printed beside it: quantities are pieces divided by the display
                    // unit's factor (1 for a piece unit), and prices are converted to that same unit.
                    var displayUnit = GetBaseUnit(sample.Product, sample.ProductUnit);
                    var displayUnitFactor = GetUnitFactor(displayUnit);
                    // The prices below are read per sale unit, as before; they are converted to the
                    // display unit, so quantity x price gives the same stock value as before. Multiply
                    // first and divide last: dividing first (1 / 12) loses precision in decimal.
                    var priceUnitDivisor = saleUnitFactor > 0 ? saleUnitFactor : displayUnitFactor;
                    var currentLots = currentLotsByProduct.TryGetValue(group.Key, out var lots)
                        ? lots.Select(currentLot => new CurrentStockLotDto
                        {
                            StockLotId = currentLot.Id,
                            CurrentQuantity = GetEffectiveRemainingBaseQuantity(currentLot) / displayUnitFactor,
                            // A lot's sale price is per the lot's own unit; show it per display unit.
                            SalePrice = currentLot.SalePrice * displayUnitFactor
                                / (currentLot.QuantityPerUnitSnapshot > 0m ? currentLot.QuantityPerUnitSnapshot : 1m),
                            ExpiryDate = currentLot.ExpiryDate
                        }).ToList()
                        : new List<CurrentStockLotDto>();

                    return new CurrentStockDto
                    {
                        ProductId = group.Key,
                        ProductName = sample.Product?.Name,
                        SupplierId = sample.Product?.SupplierId,
                        SupplierName = sample.Product?.Supplier?.Name,
                        ITEMCODE = GetDisplayBarcode(sample.Product, fallbackBarcodes),
                        UnitName = displayUnit?.Unit?.Name ?? sample.ProductUnit?.Unit?.Name,
                        Quantity = displayUnitFactor > 0 ? totalBaseQuantity / displayUnitFactor : totalBaseQuantity,
                        MinimumQuantity = sample.Product?.MiniQuantity is decimal minimumQuantity
                            ? (displayUnitFactor > 0 ? minimumQuantity / displayUnitFactor : minimumQuantity)
                            : null,
                        // The price source is the one POS uses: the sale unit's stock snapshot
                        // price, falling back to the product-unit price (not the nearest lot's
                        // price). It is then converted to the display unit, so for a product
                        // sold by a larger unit (a carton of 12) this column is the price of one
                        // piece and no longer equals the POS display price. That is intended:
                        // the owner chose to see this report in the base unit.
                        PurchasePrice = (saleUnitStock.PurchasePrice > 0m
                            ? saleUnitStock.PurchasePrice
                            : saleUnit?.PurchasePrice ?? saleUnitStock.ProductUnit?.PurchasePrice ?? 0m) * displayUnitFactor / priceUnitDivisor,
                        SalePrice = (saleUnitStock.SalePrice > 0m
                            ? saleUnitStock.SalePrice
                            : saleUnit?.SalePrice ?? saleUnitStock.ProductUnit?.SalePrice ?? 0m) * displayUnitFactor / priceUnitDivisor,
                        TaxRate = sample.Product?.TaxRate,
                        NearestExpiryDate = nearestLot?.ExpiryDate,
                        Lots = currentLots
                    };
                })
                .OrderBy(x => x.ProductName)
                .ToList();
        }

        public async Task<List<StockMovementDto>> GetStockMovementsAsync(DateTime? from, DateTime? to, int? productId = null, int? supplierId = null, StockMovementSource source = StockMovementSource.All, string? productSearchText = null, string? productNameSearchText = null, string? productBarcodeSearchText = null)
        {
            var transactionRepo = _uow.GetRepository<StockTransaction>();

            IQueryable<StockTransaction> query = transactionRepo.AsQueryable()
                .AsNoTracking();

            if (from.HasValue)
                query = query.Where(x => x.TransactionDate >= from.Value);

            if (to.HasValue)
                query = query.Where(x => x.TransactionDate <= to.Value);

            if (productId.HasValue && productId.Value > 0)
                query = query.Where(x => x.ProductId == productId.Value);

            if (string.IsNullOrWhiteSpace(productNameSearchText) &&
                string.IsNullOrWhiteSpace(productBarcodeSearchText) &&
                !string.IsNullOrWhiteSpace(productSearchText))
            {
                productNameSearchText = productSearchText;
            }

            if (!string.IsNullOrWhiteSpace(productNameSearchText))
            {
                var nameTerms = productNameSearchText
                    .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

                foreach (var nameTerm in nameTerms)
                {
                    query = query.Where(x => x.Product.Name != null && x.Product.Name.Contains(nameTerm));
                }
            }

            if (!string.IsNullOrWhiteSpace(productBarcodeSearchText))
            {
                var barcodeTerms = productBarcodeSearchText
                    .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

                foreach (var barcodeTerm in barcodeTerms)
                {
                    // Main, alternate and extra unit barcodes (normalized like the POS).
                    var barcodeProductIds = BuildBarcodeProductIdsQuery(barcodeTerm);
                    if (barcodeProductIds != null)
                        query = query.Where(x => barcodeProductIds.Contains(x.ProductId));
                }
            }

            if (supplierId.HasValue && supplierId.Value > 0)
                query = query.Where(x => x.Product.SupplierId == supplierId.Value);

            query = ApplyMovementSourceFilter(query, source);

            var rows = await query
                .OrderByDescending(x => x.TransactionDate)
                .Select(x => new
                {
                    StockItemId = x.Id,
                    StockDocumentId = x.InvoiceId ?? x.VoucherId ?? x.StockId ?? 0,
                    LinkedStockDocumentId = x.StockDocumentId,
                    x.Notes,
                    x.InvoiceId,
                    Date = x.TransactionDate,
                    InvoiceNumber = x.Invoice != null ? x.Invoice.InvoiceNumber : null,
                    InvoiceType = x.Invoice != null ? (InvoiceType?)x.Invoice.InvoiceType : null,
                    VoucherNumber = x.Voucher != null ? x.Voucher.VoucherNumber : null,
                    HasVoucher = x.VoucherId.HasValue,
                    x.StockId,
                    x.TransactionType,
                    ProductId = x.ProductId,
                    ProductName = x.Product.Name,
                    SupplierId = x.Product.SupplierId,
                    SupplierName = x.Product.Supplier != null ? x.Product.Supplier.Name : null,
                    BaseUnitName = x.Product.ProductUnits!
                        .Where(pu => pu.IsBaseUnit)
                        .Select(pu => pu.Unit != null ? pu.Unit.Name : null)
                        .FirstOrDefault(),
                    ProductUnitName = x.ProductUnit.Unit != null ? x.ProductUnit.Unit.Name : null,
                    Quantity = x.BaseQuantity != 0
                        ? x.BaseQuantity
                        : x.Quantity * (x.QuantityPerUnitSnapshot > 0
                            ? x.QuantityPerUnitSnapshot
                            : (x.ProductUnit.QuantityPerUnit > 0 ? x.ProductUnit.QuantityPerUnit : 1m)),
                    PurchasePrice = x.StockLot != null
                        ? (x.StockLot.PurchaseAcquisitionCost.HasValue && x.StockLot.BaseQuantity > 0m
                            ? x.StockLot.PurchaseAcquisitionCost.Value / x.StockLot.BaseQuantity
                            : x.StockLot.PurchasePrice)
                        : x.ProductUnit.PurchasePrice,
                    SalePrice = x.UnitPrice,
                    ExpiryDate = x.ExpiryDate,
                    BatchStatus = x.StockLot != null ? (BatchStatus?)x.StockLot.Status : null,
                    Reference = x.ReferenceNumber,
                    CreatedBy = x.Casher != null ? x.Casher.Name : (x.Customer != null ? x.Customer.Name : string.Empty)
                })
                .ToListAsync();

            // Walk the complete product history backwards from the current lot balance.
            // This gives the balance immediately after every movement, including rows
            // outside the selected report date range.
            var productIds = rows.Select(x => x.ProductId).Distinct().ToList();
            var currentQuantities = await GetCurrentQuantitiesByProductAsync(productIds);
            var availableAfterMovement = new Dictionary<int, decimal>();
            if (productIds.Count > 0)
            {
                var lotBalances = await _uow.GetRepository<StockLot>().AsQueryable()
                    .AsNoTracking()
                    .Where(x => productIds.Contains(x.ProductId) && x.RemainingBaseQuantity > 0)
                    .GroupBy(x => x.ProductId)
                    .Select(group => new { ProductId = group.Key, Quantity = group.Sum(x => x.RemainingBaseQuantity) })
                    .ToDictionaryAsync(x => x.ProductId, x => x.Quantity);

                var history = await transactionRepo.AsQueryable()
                    .AsNoTracking()
                    .Where(x => productIds.Contains(x.ProductId))
                    .OrderByDescending(x => x.TransactionDate)
                    .ThenByDescending(x => x.Id)
                    .Select(x => new
                    {
                        x.Id,
                        x.ProductId,
                        Quantity = x.BaseQuantity != 0
                            ? x.BaseQuantity
                            : x.Quantity * (x.QuantityPerUnitSnapshot > 0
                                ? x.QuantityPerUnitSnapshot
                                : (x.ProductUnit.QuantityPerUnit > 0 ? x.ProductUnit.QuantityPerUnit : 1m))
                    })
                    .ToListAsync();

                foreach (var movement in history)
                {
                    var available = lotBalances.TryGetValue(movement.ProductId, out var balance) ? balance : 0m;
                    availableAfterMovement[movement.Id] = available;
                    lotBalances[movement.ProductId] = available - movement.Quantity;
                }
            }

            // Stock in / stock out documents: new movements carry StockDocumentId, older ones only
            // name the document in their notes ("Stock in document #NUM", "Reverse stock out document #NUM").
            var linkedDocumentIds = rows
                .Where(x => x.LinkedStockDocumentId > 0)
                .Select(x => x.LinkedStockDocumentId!.Value)
                .Distinct()
                .ToList();
            var noteDocumentNumbers = rows
                .Where(x => !(x.LinkedStockDocumentId > 0) && !(x.InvoiceId > 0) && !x.HasVoucher)
                .Select(x => StockDocumentNoteRegex.Match(x.Notes ?? string.Empty))
                .Where(match => match.Success)
                .Select(match => match.Groups["number"].Value)
                .Distinct()
                .ToList();

            var stockDocumentsById = new Dictionary<int, (StockVoucherType Type, string DocumentNumber)>();
            var stockDocumentsByKey = new Dictionary<string, (int Id, string DocumentNumber)>(StringComparer.OrdinalIgnoreCase);
            if (linkedDocumentIds.Count > 0 || noteDocumentNumbers.Count > 0)
            {
                var stockDocuments = await _uow.GetRepository<StockDocument>().AsQueryable()
                    .AsNoTracking()
                    .Where(d => linkedDocumentIds.Contains(d.Id) || noteDocumentNumbers.Contains(d.DocumentNumber))
                    .Select(d => new { d.Id, d.Type, d.DocumentNumber })
                    .ToListAsync();

                foreach (var document in stockDocuments)
                {
                    stockDocumentsById[document.Id] = (document.Type, document.DocumentNumber);
                    stockDocumentsByKey.TryAdd(BuildStockDocumentKey(document.Type, document.DocumentNumber), (document.Id, document.DocumentNumber));
                }
            }

            (int Id, StockVoucherType Type, string DocumentNumber)? ResolveStockDocument(int? linkedId, int? invoiceId, bool hasVoucher, string? notes)
            {
                if (linkedId > 0)
                    return stockDocumentsById.TryGetValue(linkedId!.Value, out var byId)
                        ? (linkedId.Value, byId.Type, byId.DocumentNumber)
                        : null;

                if (invoiceId > 0 || hasVoucher)
                    return null;

                var match = StockDocumentNoteRegex.Match(notes ?? string.Empty);
                if (!match.Success)
                    return null;

                var type = string.Equals(match.Groups["type"].Value, "in", StringComparison.OrdinalIgnoreCase)
                    ? StockVoucherType.In
                    : StockVoucherType.Out;
                return stockDocumentsByKey.TryGetValue(BuildStockDocumentKey(type, match.Groups["number"].Value), out var byKey)
                    ? (byKey.Id, type, byKey.DocumentNumber)
                    : null;
            }

            var resolvedStockDocuments = rows.ToDictionary(
                x => x.StockItemId,
                x => ResolveStockDocument(x.LinkedStockDocumentId, x.InvoiceId, x.HasVoucher, x.Notes));

            return rows
                .Select(x => new StockMovementDto
                {
                    StockItemId = x.StockItemId,
                    StockDocumentId = resolvedStockDocuments[x.StockItemId]?.Id ?? x.StockDocumentId,
                    Date = x.Date,
                    DocumentNumber = x.InvoiceNumber ?? x.VoucherNumber ?? resolvedStockDocuments[x.StockItemId]?.DocumentNumber
                        ?? (x.StockId.HasValue ? $"STK-{x.StockId}" : string.Empty),
                    DocumentType = resolvedStockDocuments[x.StockItemId].HasValue
                        ? ResolveStockDocumentType(resolvedStockDocuments[x.StockItemId]!.Value.Type, x.Notes)
                        : ResolveDocumentType(x.InvoiceType, x.TransactionType, x.HasVoucher, x.StockId.HasValue),
                    ProductId = x.ProductId,
                    ProductName = x.ProductName,
                    SupplierId = x.SupplierId,
                    SupplierName = x.SupplierName,
                    UnitName = x.BaseUnitName ?? x.ProductUnitName,
                    Quantity = x.Quantity,
                    CurrentQuantity = currentQuantities.TryGetValue(x.ProductId, out var currentQuantity)
                        ? currentQuantity
                        : 0m,
                    AvailableQuantityAfterMovement = availableAfterMovement.TryGetValue(x.StockItemId, out var available)
                        ? available
                        : null,
                    PurchasePrice = x.PurchasePrice,
                    SalePrice = x.SalePrice,
                    ExpiryDate = x.ExpiryDate,
                    BatchStatus = x.BatchStatus?.ToString(),
                    Reference = x.Reference,
                    CreatedBy = x.CreatedBy
                })
                .ToList();
        }

        public async Task<List<LowStockDto>> GetLowStockAsync(int? supplierId = null)
        {
            var repo = _uow.GetRepository<Stock>();

            var stocks = await repo.AsQueryable()
                .Include(s => s.Product)
                    .ThenInclude(p => p.Supplier)
                .Include(s => s.Product)
                    .ThenInclude(p => p.ProductUnits)
                        .ThenInclude(pu => pu.Unit)
                .Include(s => s.ProductUnit)
                    .ThenInclude(pu => pu.Unit)
                .Where(s => s.Product.MiniQuantity > 0 &&
                            (!supplierId.HasValue || supplierId.Value <= 0 || s.Product.SupplierId == supplierId.Value))
                .ToListAsync();
            stocks = LatestStockSummaryRows(stocks);
            var nearestLots = await GetNearestLotsByProductAsync();

            var fallbackBarcodes = await GetFallbackBarcodesByProductAsync();
            // Products with a minimum that never got a stock summary row have zero stock.
            var stockRows = repo.AsQueryable();
            var neverStocked = await _uow.GetRepository<Product>().AsQueryable()
                .AsNoTracking()
                .Include(p => p.Supplier)
                .Include(p => p.ProductUnits)
                    .ThenInclude(pu => pu.Unit)
                .Where(p => p.MiniQuantity > 0 &&
                            (!supplierId.HasValue || supplierId.Value <= 0 || p.SupplierId == supplierId.Value) &&
                            !stockRows.Any(s => s.ProductId == p.Id))
                .ToListAsync();

            var neverStockedRows = neverStocked.Select(product => new LowStockDto
            {
                ProductId = product.Id,
                ProductName = product.Name,
                SupplierId = product.SupplierId,
                SupplierName = product.Supplier?.Name,
                ITEMCODE = GetDisplayBarcode(product, fallbackBarcodes),
                UnitName = GetBaseUnit(product)?.Unit?.Name,
                CurrentQuantity = 0m,
                MinimumQuantity = product.MiniQuantity ?? 0m,
                NearestExpiryDate = null
            });

            return stocks
                .GroupBy(s => s.ProductId)
                .Select(group =>
                {
                    var sample = group.First();
                    var nearestLot = nearestLots.TryGetValue(group.Key, out var lot) ? lot : null;
                    return new LowStockDto
                    {
                        ProductId = group.Key,
                        ProductName = sample.Product?.Name,
                        SupplierId = sample.Product?.SupplierId,
                        SupplierName = sample.Product?.Supplier?.Name,
                        ITEMCODE = GetDisplayBarcode(sample.Product, fallbackBarcodes),
                        UnitName = GetBaseUnit(sample.Product, sample.ProductUnit)?.Unit?.Name ?? sample.ProductUnit?.Unit?.Name,
                        CurrentQuantity = group.Sum(GetNormalizedStockQuantity),
                        MinimumQuantity = sample.Product?.MiniQuantity ?? 0m,
                        NearestExpiryDate = nearestLot?.ExpiryDate
                    };
                })
                .Where(x => x.MinimumQuantity > 0 && x.CurrentQuantity <= x.MinimumQuantity)
                .Concat(neverStockedRows)
                .OrderBy(x => x.ProductName)
                .ToList();
        }

        /// <summary>
        /// Older data can hold several Stock summary rows for one product/unit (e.g. under
        /// different warehouses). Stock sync keeps only the newest row current, so reports
        /// must count that row alone instead of summing stale duplicates.
        /// </summary>
        private static List<Stock> LatestStockSummaryRows(IEnumerable<Stock> stocks)
            => stocks
                .GroupBy(s => (s.ProductId, s.ProductUnitId))
                .Select(g => g.OrderByDescending(s => s.UpdatedDate).ThenByDescending(s => s.Id).First())
                .ToList();

        public async Task<List<StockBalanceByDateDto>> GetStockBalanceByDateAsync(DateTime date, bool includeInvoices = true)
        {
            var end = date.Date.AddDays(1).AddTicks(-1);
            var transactionRepo = _uow.GetRepository<StockTransaction>();
            var nearestLots = await GetNearestLotsByProductAsync();
            IQueryable<StockTransaction> query = transactionRepo.AsQueryable()
                .Include(x => x.Product)
                    .ThenInclude(p => p.Supplier)
                .Include(x => x.Product)
                    .ThenInclude(p => p.ProductUnits)
                        .ThenInclude(pu => pu.Unit)
                .Include(x => x.ProductUnit)
                    .ThenInclude(pu => pu.Unit)
                .Where(x => x.TransactionDate <= end);

            if (!includeInvoices)
                query = query.Where(x => x.InvoiceId == null);

            var transactions = await query.ToListAsync();

            var fallbackBarcodes = await GetFallbackBarcodesByProductAsync();
            var dict = new Dictionary<int, StockBalanceByDateDto>();

            foreach (var item in transactions)
            {
                if (!dict.TryGetValue(item.ProductId, out var row))
                {
                    var baseUnit = GetBaseUnit(item.Product, item.ProductUnit);
                    row = new StockBalanceByDateDto
                    {
                        ProductId = item.ProductId,
                        ProductUnitId = baseUnit?.Id ?? item.ProductUnitId,
                        ProductName = item.Product?.Name,
                        SupplierId = item.Product?.SupplierId,
                        SupplierName = item.Product?.Supplier?.Name,
                        ITEMCODE = GetDisplayBarcode(item.Product, fallbackBarcodes),
                        UnitName = baseUnit?.Unit?.Name ?? item.ProductUnit?.Unit?.Name,
                        MinimumQuantity = item.Product?.MiniQuantity ?? 0m
                    };
                    dict[item.ProductId] = row;
                }

                row.Quantity += item.BaseQuantity != 0
                    ? item.BaseQuantity
                    : item.Quantity * GetUnitFactor(item.ProductUnit, item.QuantityPerUnitSnapshot);
            }

            foreach (var row in dict.Values)
            {
                row.NearestExpiryDate = nearestLots.TryGetValue(row.ProductId, out var lot) ? lot.ExpiryDate : null;
                row.StatusText = (row.MinimumQuantity > 0 && row.Quantity <= row.MinimumQuantity)
                    ? "تحت الحد الأدنى"
                    : "طبيعي";
            }

            return dict.Values
                .OrderBy(x => x.ProductName)
                .ThenBy(x => x.UnitName)
                .ToList();
        }

        public async Task<List<InventoryMovementSummaryRowDto>> GetInventoryMovementSummaryAsync(InventoryMovementSummaryFilterDto filter)
        {
            if (filter.From > filter.To)
                throw new ArgumentException("Invalid date range");

            var from = filter.From.Date;
            var to = filter.To.Date.AddDays(1).AddTicks(-1);

            var fallbackBarcodes = await GetFallbackBarcodesByProductAsync();
            var dict = new Dictionary<int, InventoryMovementSummaryRowDto>();
            var transactionRepo = _uow.GetRepository<StockTransaction>();
            var transactionsQ = transactionRepo.AsQueryable()
                .AsNoTracking()
                .Where(x => x.TransactionDate >= from && x.TransactionDate <= to);

            if (!filter.IncludeInvoices)
                transactionsQ = transactionsQ.Where(x => x.InvoiceId == null);

            if (filter.ProductId.HasValue)
                transactionsQ = transactionsQ.Where(x => x.ProductId == filter.ProductId.Value);

            var productNameSearchText = filter.ProductNameSearchText;
            var productBarcodeSearchText = filter.ProductBarcodeSearchText;
            if (string.IsNullOrWhiteSpace(productNameSearchText) &&
                string.IsNullOrWhiteSpace(productBarcodeSearchText) &&
                !string.IsNullOrWhiteSpace(filter.ProductSearchText))
            {
                productNameSearchText = filter.ProductSearchText;
            }

            if (!string.IsNullOrWhiteSpace(productNameSearchText))
            {
                var nameTerms = productNameSearchText
                    .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

                foreach (var nameTerm in nameTerms)
                {
                    transactionsQ = transactionsQ.Where(x => x.Product.Name != null && x.Product.Name.Contains(nameTerm));
                }
            }

            if (!string.IsNullOrWhiteSpace(productBarcodeSearchText))
            {
                var barcodeTerms = productBarcodeSearchText
                    .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

                foreach (var barcodeTerm in barcodeTerms)
                {
                    // Main, alternate and extra unit barcodes (normalized like the POS).
                    var barcodeProductIds = BuildBarcodeProductIdsQuery(barcodeTerm);
                    if (barcodeProductIds != null)
                        transactionsQ = transactionsQ.Where(x => barcodeProductIds.Contains(x.ProductId));
                }
            }

            if (filter.SupplierId.HasValue && filter.SupplierId.Value > 0)
                transactionsQ = transactionsQ.Where(x => x.Product.SupplierId == filter.SupplierId.Value);

            transactionsQ = ApplyMovementSourceFilter(transactionsQ, filter.Source);

            var transactions = await transactionsQ
                .Select(x => new
                {
                    x.ProductId,
                    BaseUnitId = x.Product.ProductUnits!
                        .Where(pu => pu.IsBaseUnit)
                        .Select(pu => (int?)pu.Id)
                        .FirstOrDefault(),
                    x.ProductUnitId,
                    ProductName = x.Product.Name,
                    SupplierId = x.Product.SupplierId,
                    SupplierName = x.Product.Supplier != null ? x.Product.Supplier.Name : null,
                    ItemCode = x.Product.ITEMCODE,
                    BaseUnitName = x.Product.ProductUnits!
                        .Where(pu => pu.IsBaseUnit)
                        .Select(pu => pu.Unit != null ? pu.Unit.Name : null)
                        .FirstOrDefault(),
                    ProductUnitName = x.ProductUnit.Unit != null ? x.ProductUnit.Unit.Name : null,
                    MinimumQuantity = x.Product.MiniQuantity,
                    Quantity = x.BaseQuantity != 0
                        ? x.BaseQuantity
                        : x.Quantity * (x.QuantityPerUnitSnapshot > 0
                            ? x.QuantityPerUnitSnapshot
                            : (x.ProductUnit.QuantityPerUnit > 0 ? x.ProductUnit.QuantityPerUnit : 1m))
                })
                .ToListAsync();

            foreach (var item in transactions)
            {
                if (!dict.TryGetValue(item.ProductId, out var row))
                {
                    row = new InventoryMovementSummaryRowDto
                    {
                        ProductId = item.ProductId,
                        ProductUnitId = item.BaseUnitId ?? item.ProductUnitId,
                        ProductName = item.ProductName,
                        SupplierId = item.SupplierId,
                        SupplierName = item.SupplierName,
                        ITEMCODE = GetDisplayBarcode(item.ProductId, item.ItemCode, fallbackBarcodes),
                        UnitName = item.BaseUnitName ?? item.ProductUnitName,
                        MinimumQuantity = item.MinimumQuantity ?? 0m
                    };
                    dict[item.ProductId] = row;
                }

                var signed = item.Quantity;

                if (signed >= 0)
                    row.InQty += signed;
                else
                    row.OutQty += -signed;
            }

            var currentQuantities = await GetCurrentQuantitiesByProductAsync(dict.Keys.ToList());
            foreach (var row in dict.Values)
            {
                row.CurrentQuantity = currentQuantities.TryGetValue(row.ProductId, out var currentQuantity)
                    ? currentQuantity
                    : 0m;
                row.StatusText = (row.MinimumQuantity > 0 && row.NetQty <= row.MinimumQuantity)
                    ? "قريب/تحت الحد"
                    : "طبيعي";
            }

            return dict.Values
                .OrderBy(x => x.ProductName)
                .ThenBy(x => x.UnitName)
                .ToList();
        }

        private async Task<Dictionary<int, decimal>> GetCurrentQuantitiesByProductAsync(IReadOnlyCollection<int> productIds)
        {
            if (productIds.Count == 0)
                return new Dictionary<int, decimal>();

            var stockRows = await _uow.GetRepository<Stock>().AsQueryable()
                .AsNoTracking()
                .Where(x => productIds.Contains(x.ProductId))
                .Select(x => new
                {
                    x.ProductId,
                    x.Quantity,
                    QuantityPerUnit = x.ProductUnit != null && x.ProductUnit.QuantityPerUnit > 0
                        ? x.ProductUnit.QuantityPerUnit
                        : 1m
                })
                .ToListAsync();

            return stockRows
                .GroupBy(x => x.ProductId)
                .ToDictionary(
                    group => group.Key,
                    group => group.Sum(x => x.Quantity * x.QuantityPerUnit));
        }

        public async Task<List<ProductProfitRowDto>> GetProductProfitAsync(ProductProfitFilterDto filter)
        {
            if (filter.From > filter.To)
                throw new ArgumentException("Invalid date range");

            var from = filter.From.Date;
            var to = filter.To.Date.AddDays(1).AddTicks(-1);

            var lineRepo = _uow.GetRepository<InvoiceLine>();
            var linesQ = lineRepo.GetAllAsQueryable()
                .Include(l => l.Invoice)
                .Include(l => l.Product)
                    .ThenInclude(p => p.ProductUnits)
                        .ThenInclude(pu => pu.Unit)
                .Include(l => l.ProductUnit)
                    .ThenInclude(pu => pu.Unit)
                .Where(l => l.Invoice != null &&
                            l.Invoice.CreatedDate >= from &&
                            l.Invoice.CreatedDate <= to);

            if (filter.ProductId.HasValue)
                linesQ = linesQ.Where(l => l.ProductId == filter.ProductId.Value);
            if (filter.SupplierId.HasValue && filter.SupplierId.Value > 0)
                linesQ = linesQ.Where(l => l.Product != null && l.Product.SupplierId == filter.SupplierId.Value);
            // Profit must be based on financially valid documents only.
            // Draft, held, cancelled, unknown, and in-process documents must not affect P&L.
            linesQ = linesQ.Where(l =>
                l.Invoice!.InvoiceType != InvoiceType.EndpointOrder
                    ? (l.Invoice.Status == null ||
                       l.Invoice.Status == InvoiceStatus.Completed ||
                       l.Invoice.Status == InvoiceStatus.Posted ||
                       l.Invoice.Status == InvoiceStatus.Returned)
                    : (l.Invoice.Status == InvoiceStatus.Completed ||
                       l.Invoice.Status == InvoiceStatus.Posted));

            if (!filter.IncludeReturns)
                linesQ = linesQ.Where(l => l.Invoice!.InvoiceType == InvoiceType.Sale);

            var lines = await linesQ.ToListAsync();
            var fallbackBarcodes = await GetFallbackBarcodesByProductAsync();
            var dict = new Dictionary<string, ProductProfitRowDto>();

            foreach (var line in lines)
            {
                var sign = line.Invoice?.InvoiceType == InvoiceType.Return ? -1m : 1m;
                var invoiceSubTotal = line.Invoice?.SubTotal ?? 0m;
                var invoiceDiscount = line.Invoice?.DiscountAmount ?? 0m;
                var allocatedDiscount = 0m;

                if (invoiceSubTotal > 0 && invoiceDiscount > 0)
                    allocatedDiscount = (line.LineSubTotal / invoiceSubTotal) * invoiceDiscount;

                var key = filter.GroupByUnit
                    ? $"{line.ProductId}:{line.ProductUnitId}"
                    : $"{line.ProductId}";

                if (!dict.TryGetValue(key, out var row))
                {
                    var baseUnit = GetBaseUnit(line.Product, line.ProductUnit);
                    row = new ProductProfitRowDto
                    {
                        ProductId = line.ProductId,
                        ProductName = line.Product?.Name,
                        ITEMCODE = GetDisplayBarcode(line.Product, fallbackBarcodes),
                        SupplierId = line.Product?.SupplierId,
                        SupplierName = line.Product?.Supplier?.Name,
                        UnitName = filter.GroupByUnit
                            ? line.ProductUnit?.Unit?.Name
                            : baseUnit?.Unit?.Name
                    };
                    dict[key] = row;
                }

                row.SalesQty += sign * (filter.GroupByUnit ? line.Quantity : GetNormalizedInvoiceLineQuantity(line));
                row.SubTotal += sign * line.LineSubTotal;
                row.Discount += sign * (line.LineDiscountAmount + allocatedDiscount);
                row.NetSales += sign * (line.LineSubTotal - allocatedDiscount);
                row.Tax += sign * line.TaxAmount;
                row.COGS += sign * (line.Quantity * line.UnitCost);
            }

            foreach (var row in dict.Values)
            {
                row.GrossProfit = row.NetSales - row.COGS;
                row.Margin = row.NetSales == 0 ? 0 : Math.Round((row.GrossProfit / row.NetSales) * 100m, 2);
            }

            return dict.Values
                .OrderByDescending(x => x.GrossProfit)
                .ToList();
        }

        public async Task<List<InactiveProductRowDto>> GetInactiveProductsAsync(InactiveProductsFilterDto filter)
        {
            var today = filter.AsOfDate?.Date ?? DateTime.Today;
            var cutoffDate = today.AddDays(-filter.DaysWithoutMovement);

            var productRepo = _uow.GetRepository<Product>();
            var stockRepo = _uow.GetRepository<Stock>();
            var transactionRepo = _uow.GetRepository<StockTransaction>();

            var products = await productRepo.GetAllAsQueryable().ToListAsync();

            var stockMovements = await transactionRepo.GetAllAsQueryable()
                .GroupBy(x => x.ProductId)
                .Select(g => new
                {
                    ProductId = g.Key,
                    LastDate = g.Max(x => x.TransactionDate)
                })
                .ToListAsync();

            var stocks = await stockRepo.GetAllAsQueryable()
                .Include(x => x.ProductUnit)
                .GroupBy(x => x.ProductId)
                .Select(g => new
                {
                    ProductId = g.Key,
                    Qty = g.Sum(x => x.Quantity * (x.ProductUnit != null && x.ProductUnit.QuantityPerUnit > 0 ? x.ProductUnit.QuantityPerUnit : 1m))
                })
                .ToListAsync();

            var stockDict = stocks.ToDictionary(x => x.ProductId, x => x.Qty);
            var fallbackBarcodes = await GetFallbackBarcodesByProductAsync();
            var result = new List<InactiveProductRowDto>();

            foreach (var product in products)
            {
                var lastStockDate = stockMovements.FirstOrDefault(x => x.ProductId == product.Id)?.LastDate;
                var lastMovement = lastStockDate;

                if (lastMovement != null && lastMovement > cutoffDate)
                    continue;

                var currentStock = stockDict.TryGetValue(product.Id, out var qty) ? qty : 0m;
                if (filter.IncludeZeroStockOnly && currentStock > 0)
                    continue;

                result.Add(new InactiveProductRowDto
                {
                    ProductId = product.Id,
                    ProductName = product.Name,
                    ITEMCODE = GetDisplayBarcode(product, fallbackBarcodes),
                    CurrentStock = currentStock,
                    MinimumQuantity = product.MiniQuantity ?? 0,
                    LastMovementDate = lastMovement,
                    DaysSinceLastMovement = lastMovement == null ? 999 : (today - lastMovement.Value).Days
                });
            }

            return result
                .OrderByDescending(x => x.DaysSinceLastMovement)
                .ToList();
        }

        public async Task<List<StockValuationRowDto>> GetStockValuationAsync(int? supplierId = null)
        {
            var repo = _uow.GetRepository<Stock>();

            var stocks = await repo.AsQueryable()
                .Include(s => s.Product)
                    .ThenInclude(p => p.ProductUnits)
                        .ThenInclude(pu => pu.Unit)
                .Include(s => s.Product)
                    .ThenInclude(p => p.Supplier)
                .Include(s => s.ProductUnit)
                    .ThenInclude(pu => pu.Unit)
                .Where(s => !supplierId.HasValue || supplierId.Value <= 0 || s.Product.SupplierId == supplierId.Value)
                .ToListAsync();
            var nearestLots = await GetNearestLotsByProductAsync();

            var fallbackBarcodes = await GetFallbackBarcodesByProductAsync();
            return stocks
                .GroupBy(s => s.ProductId)
                .Select(group =>
                {
                    var sample = group.First();
                    var baseUnit = GetBaseUnit(sample.Product, sample.ProductUnit);
                    var quantity = group.Sum(GetNormalizedStockQuantity);
                    var totalValue = group.Sum(stock => stock.Quantity * stock.PurchasePrice);
                    var unitCost = quantity > 0
                        ? Math.Round(totalValue / quantity, 3)
                        : GetBaseUnitCost(sample.Product, sample.ProductUnit);
                    var nearestLot = nearestLots.TryGetValue(group.Key, out var lot) ? lot : null;

                    return new StockValuationRowDto
                    {
                        ProductId = group.Key,
                        ITEMCODE = GetDisplayBarcode(sample.Product, fallbackBarcodes),
                        ProductName = sample.Product?.Name,
                        SupplierId = sample.Product?.SupplierId,
                        SupplierName = sample.Product?.Supplier?.Name,
                        UnitName = baseUnit?.Unit?.Name ?? sample.ProductUnit?.Unit?.Name,
                        Quantity = quantity,
                        UnitCost = unitCost,
                        TotalValue = totalValue,
                        MinimumQuantity = sample.Product?.MiniQuantity ?? 0m,
                        NearestExpiryDate = nearestLot?.ExpiryDate
                    };
                })
                .OrderByDescending(x => x.TotalValue)
                .ThenBy(x => x.ProductName)
                .ToList();
        }

        public async Task<List<ExpiringStockRowDto>> GetExpiringStockAsync(int daysAhead = 90, int? supplierId = null)
        {
            var today = DateTime.Today;
            var until = today.AddDays(Math.Max(0, daysAhead));
            var lots = await _uow.GetRepository<StockLot>().AsQueryable()
                .AsNoTracking()
                .Include(x => x.Product).ThenInclude(x => x!.Supplier)
                .Include(x => x.ProductUnit).ThenInclude(x => x!.Unit)
                .Where(x => x.RemainingBaseQuantity > 0 && x.ExpiryDate.HasValue &&
                            x.ExpiryDate.Value.Date <= until &&
                            (!supplierId.HasValue || supplierId.Value <= 0 || x.Product!.SupplierId == supplierId.Value))
                .OrderBy(x => x.ExpiryDate)
                .Select(x => new ExpiringStockRowDto
                {
                    ProductId = x.ProductId,
                    ProductName = x.Product!.Name,
                    ITEMCODE = x.Product.ITEMCODE.ToString(),
                    SupplierId = x.Product.SupplierId,
                    SupplierName = x.Product.Supplier != null ? x.Product.Supplier.Name : null,
                    UnitName = x.ProductUnit != null && x.ProductUnit.Unit != null ? x.ProductUnit.Unit.Name : null,
                    RemainingQuantity = x.RemainingBaseQuantity,
                    PurchasePrice = x.PurchaseAcquisitionCost.HasValue && x.BaseQuantity > 0m
                        ? x.PurchaseAcquisitionCost.Value / x.BaseQuantity : x.PurchasePrice,
                    TotalCost = x.PurchaseAcquisitionCost.HasValue && x.BaseQuantity > 0m
                        ? x.RemainingBaseQuantity * x.PurchaseAcquisitionCost.Value / x.BaseQuantity
                        : x.RemainingBaseQuantity * x.PurchasePrice,
                    ExpiryDate = x.ExpiryDate!.Value,
                    DaysRemaining = EF.Functions.DateDiffDay(today, x.ExpiryDate.Value)
                })
                .ToListAsync();

            var fallbackBarcodes = await GetFallbackBarcodesByProductAsync();
            foreach (var lot in lots)
            {
                if (string.IsNullOrWhiteSpace(lot.ITEMCODE) &&
                    fallbackBarcodes.TryGetValue(lot.ProductId, out var fallbackBarcode))
                    lot.ITEMCODE = fallbackBarcode;
            }

            return lots;
        }

        public async Task<List<StockVarianceRowDto>> GetStockVarianceAsync()
        {
            var repo = _uow.GetRepository<Stock>();

            var stocks = await repo.AsQueryable()
                .Include(s => s.Product)
                    .ThenInclude(p => p.ProductUnits)
                        .ThenInclude(pu => pu.Unit)
                .Include(s => s.ProductUnit)
                    .ThenInclude(pu => pu.Unit)
                .Where(s => s.Product != null)
                .ToListAsync();

            var fallbackBarcodes = await GetFallbackBarcodesByProductAsync();
            return stocks
                .GroupBy(s => s.ProductId)
                .Select(group =>
                {
                    var sample = group.First();
                    var baseUnit = GetBaseUnit(sample.Product, sample.ProductUnit);
                    var currentQty = group.Sum(GetNormalizedStockQuantity);
                    var minQty = sample.Product?.MiniQuantity ?? 0m;
                    var variance = currentQty - minQty;

                    return new StockVarianceRowDto
                    {
                        ProductId = group.Key,
                        ITEMCODE = GetDisplayBarcode(sample.Product, fallbackBarcodes),
                        ProductName = sample.Product?.Name,
                        SupplierId = sample.Product?.SupplierId,
                        SupplierName = sample.Product?.Supplier?.Name,
                        UnitName = baseUnit?.Unit?.Name ?? sample.ProductUnit?.Unit?.Name,
                        CurrentQuantity = currentQty,
                        MinimumQuantity = minQty,
                        VarianceQuantity = variance,
                        StatusText = variance < 0 ? "عجز" : variance == 0 ? "متوازن" : "فائض"
                    };
                })
                .OrderBy(x => x.StatusText)
                .ThenBy(x => x.ProductName)
                .ToList();
        }

        public async Task<List<StockAdjustmentRowDto>> GetStockAdjustmentsAsync(DateTime? from, DateTime? to)
        {
            var transactionRepo = _uow.GetRepository<StockTransaction>();

            IQueryable<StockTransaction> query = transactionRepo.AsQueryable()
                .Include(x => x.Product)
                    .ThenInclude(p => p.ProductUnits)
                        .ThenInclude(pu => pu.Unit)
                .Include(x => x.ProductUnit)
                    .ThenInclude(pu => pu.Unit)
                .Include(x => x.StockLot)
                .Include(x => x.StockAdjustment)
                .Include(x => x.Casher)
                .Where(x => x.TransactionType == TransactionType.Adjustment);

            if (from.HasValue)
                query = query.Where(x => x.TransactionDate >= from.Value);

            if (to.HasValue)
                query = query.Where(x => x.TransactionDate <= to.Value);

            var fallbackBarcodes = await GetFallbackBarcodesByProductAsync();
            return (await query.ToListAsync())
                .Select(x => new StockAdjustmentRowDto
                {
                    TransactionId = x.Id,
                    TransactionDate = x.TransactionDate,
                    ProductId = x.ProductId,
                    ITEMCODE = GetDisplayBarcode(x.Product, fallbackBarcodes),
                    ProductName = x.Product?.Name,
                    UnitName = GetBaseUnit(x.Product, x.ProductUnit)?.Unit?.Name ?? x.ProductUnit?.Unit?.Name,
                    Quantity = x.BaseQuantity != 0 ? x.BaseQuantity : x.Quantity * GetUnitFactor(x.ProductUnit, x.QuantityPerUnitSnapshot),
                    UnitPrice = x.UnitPrice,
                    AdjustmentType = x.StockAdjustment?.AdjustmentType.ToString() ?? "Adjustment",
                    BatchAction = x.StockLot?.Status.ToString() ?? string.Empty,
                    Notes = x.Notes,
                    CreatedBy = x.Casher?.Name ?? string.Empty,
                    SourceReference = x.ReferenceNumber ?? (x.StockId.HasValue ? $"STK-{x.StockId}" : (x.InvoiceId.HasValue ? $"INV-{x.InvoiceId}" : $"TRX-{x.Id}"))
                })
                .OrderByDescending(x => x.TransactionDate)
                .ToList();
        }

        public async Task<List<PriceListRowDto>> GetPriceListAsync()
        {
            var productRepo = _uow.GetRepository<Product>();
            var lotLookup = await GetNearestLotsByProductUnitAsync();
            var stockLookup = await _uow.GetRepository<Stock>().GetAllAsQueryable()
                .AsNoTracking()
                .ToDictionaryAsync(stock => (stock.ProductId, stock.ProductUnitId));
            var products = await productRepo.GetAllAsQueryable()
                .Include(p => p.ProductUnits)
                    .ThenInclude(pu => pu.Unit)
                .ToListAsync();

            var fallbackBarcodes = await GetFallbackBarcodesByProductAsync();
            return products
                .SelectMany(product => (product.ProductUnits ?? new List<ProductUnit>())
                    .Select(unit =>
                    {
                        lotLookup.TryGetValue((product.Id, unit.Id), out var lot);
                        stockLookup.TryGetValue((product.Id, unit.Id), out var stock);
                        return new PriceListRowDto
                        {
                            ProductId = product.Id,
                            ItemID = GetDisplayBarcode(product, fallbackBarcodes),
                            ItemName = product.Name,
                            Barcode = GetDisplayBarcode(product, fallbackBarcodes),
                            UnitName = unit.Unit?.Name ?? string.Empty,
                            PurchasePrice = stock?.PurchasePrice ?? unit.PurchasePrice,
                            SalePrice = lot?.SalePrice ?? unit.SalePrice,
                            ExpiryDate = lot?.ExpiryDate,
                            IsDefaultSaleUnit = unit.IsDefaultSaleUnit,
                            IsDefaultPurchaseUnit = unit.IsDefaultPurchaseUnit
                        };
                    }))
                .OrderBy(x => x.ItemName)
                .ThenByDescending(x => x.IsDefaultSaleUnit)
                .ThenBy(x => x.UnitName)
                .ToList();
        }

        public async Task<List<ItemCostDetailRowDto>> GetItemCostDetailsAsync()
        {
            var stocks = await GetStockValuationAsync();

            return stocks
                .Select(x => new ItemCostDetailRowDto
                {
                    ProductId = x.ProductId,
                    ItemID = x.ITEMCODE,
                    ItemName = x.ProductName ?? string.Empty,
                    Barcode = x.ITEMCODE,
                    UnitName = x.UnitName ?? string.Empty,
                    Quantity = x.Quantity,
                    Cost = x.UnitCost,
                    Total = x.TotalValue,
                    MinimumQuantity = x.MinimumQuantity
                })
                .OrderByDescending(x => x.Total)
                .ThenBy(x => x.ItemName)
                .ToList();
        }

        // Report quantities are counted in pieces (quantity x quantity-per-unit), so the unit printed
        // beside them must be the unit whose quantity-per-unit is 1. The base-unit mark alone is not
        // enough: a product card can carry it on a larger unit (a carton of 12), and the reports then
        // printed "carton" beside a piece count.
        private static ProductUnit? GetBaseUnit(Product? product, ProductUnit? fallbackUnit = null)
        {
            var units = product?.ProductUnits;
            var markedUnit = ProductUnitSelector.GetBaseUnit(units);
            if (markedUnit != null && GetUnitFactor(markedUnit) == 1m)
                return markedUnit;

            var pieceUnit = units?.FirstOrDefault(unit => GetUnitFactor(unit) == 1m);
            return pieceUnit ?? markedUnit ?? fallbackUnit;
        }

        private static ProductUnit? GetSaleUnit(Product? product, ProductUnit? fallbackUnit = null)
        {
            return ProductUnitSelector.GetDefaultSaleUnit(product?.ProductUnits) ?? fallbackUnit;
        }

        // Main barcode first; when the product has none, fall back to the barcode found by
        // GetFallbackBarcodesByProductAsync (unit alternate barcode, then extra unit barcodes).
        private static string GetDisplayBarcode(Product? product, IReadOnlyDictionary<int, string> fallbackBarcodes)
            => product == null
                ? string.Empty
                : GetDisplayBarcode(product.Id, product.ITEMCODE, fallbackBarcodes);

        private static string GetDisplayBarcode(int productId, long? itemCode, IReadOnlyDictionary<int, string> fallbackBarcodes)
        {
            if (itemCode.HasValue)
                return itemCode.Value.ToString();

            return fallbackBarcodes.TryGetValue(productId, out var barcode) ? barcode : string.Empty;
        }

        // Fallback barcode per product that has no main barcode (ITEMCODE): a unit's
        // AlternateBarcode first, then the first extra barcode (ProductUnitBarcodes).
        // Migrated items keep their barcodes only in ProductUnitBarcodes.
        private async Task<Dictionary<int, string>> GetFallbackBarcodesByProductAsync()
        {
            var rows = await _uow.GetRepository<Product>().AsQueryable()
                .AsNoTracking()
                .Where(product => product.ITEMCODE == null)
                .Select(product => new
                {
                    product.Id,
                    Alternate = product.ProductUnits!
                        .Where(unit => unit.AlternateBarcode != null && unit.AlternateBarcode != "")
                        .OrderBy(unit => unit.Id)
                        .Select(unit => unit.AlternateBarcode)
                        .FirstOrDefault(),
                    Extra = product.ProductUnits!
                        .SelectMany(unit => unit.Barcodes)
                        .Where(extra => extra.Barcode != "")
                        .OrderBy(extra => extra.Id)
                        .Select(extra => extra.Barcode)
                        .FirstOrDefault()
                })
                .ToListAsync();

            var result = new Dictionary<int, string>();
            foreach (var row in rows)
            {
                var barcode = string.IsNullOrWhiteSpace(row.Alternate) ? row.Extra : row.Alternate;
                if (!string.IsNullOrWhiteSpace(barcode))
                    result[row.Id] = barcode.Trim();
            }

            return result;
        }

        private async Task<Dictionary<int, StockLot>> GetNearestLotsByProductAsync()
        {
            var lotRepo = _uow.GetRepository<StockLot>();
            var lots = await lotRepo.GetAllAsQueryable()
                .Where(l => l.RemainingQuantity > 0)
                .Select(l => new StockLot
                {
                    Id = l.Id,
                    ProductId = l.ProductId,
                    ProductUnitId = l.ProductUnitId,
                    RemainingQuantity = l.RemainingQuantity,
                    ExpiryDate = l.ExpiryDate,
                    CreatedDate = l.CreatedDate
                })
                .ToListAsync();

            return lots
                .GroupBy(l => l.ProductId)
                .ToDictionary(
                    g => g.Key,
                    g => g.OrderBy(l => l.ExpiryDate == null ? 1 : 0)
                        .ThenBy(l => l.ExpiryDate)
                        .ThenBy(l => l.CreatedDate)
                        .First());
        }

        private async Task<Dictionary<int, List<StockLot>>> GetCurrentLotsByProductAsync(IReadOnlyCollection<int> productIds)
        {
            var lotRepo = _uow.GetRepository<StockLot>();
            var lots = await lotRepo.GetAllAsQueryable()
                .AsNoTracking()
                .Where(l => productIds.Contains(l.ProductId) &&
                            l.Status == BatchStatus.Active &&
                            (l.RemainingBaseQuantity > 0 || l.RemainingQuantity > 0))
                .Select(l => new StockLot
                {
                    Id = l.Id,
                    ProductId = l.ProductId,
                    ProductUnitId = l.ProductUnitId,
                    RemainingQuantity = l.RemainingQuantity,
                    QuantityPerUnitSnapshot = l.QuantityPerUnitSnapshot,
                    RemainingBaseQuantity = l.RemainingBaseQuantity,
                    SalePrice = l.SalePrice,
                    ExpiryDate = l.ExpiryDate,
                    CreatedDate = l.CreatedDate
                })
                .ToListAsync();

            return lots
                .GroupBy(l => l.ProductId)
                .ToDictionary(
                    group => group.Key,
                    group => group
                        .OrderBy(l => l.ExpiryDate == null ? 1 : 0)
                        .ThenBy(l => l.ExpiryDate)
                        .ThenBy(l => l.CreatedDate)
                        .ToList());
        }

        private async Task<Dictionary<(int ProductId, int ProductUnitId), StockLot>> GetNearestLotsByProductUnitAsync()
        {
            var lotRepo = _uow.GetRepository<StockLot>();
            var lots = await lotRepo.GetAllAsQueryable()
                .Where(l => l.RemainingQuantity > 0)
                .Select(l => new StockLot
                {
                    Id = l.Id,
                    ProductId = l.ProductId,
                    ProductUnitId = l.ProductUnitId,
                    RemainingQuantity = l.RemainingQuantity,
                    ExpiryDate = l.ExpiryDate,
                    CreatedDate = l.CreatedDate
                })
                .ToListAsync();

            return lots
                .GroupBy(l => (l.ProductId, l.ProductUnitId))
                .ToDictionary(
                    g => g.Key,
                    g => g.OrderBy(l => l.ExpiryDate == null ? 1 : 0)
                        .ThenBy(l => l.ExpiryDate)
                        .ThenBy(l => l.CreatedDate)
                        .First());
        }

        private static decimal GetUnitFactor(ProductUnit? unit, decimal snapshotFactor = 0m)
        {
            if (snapshotFactor > 0)
                return snapshotFactor;

            if (unit?.QuantityPerUnit > 0)
                return unit.QuantityPerUnit;

            return 1m;
        }

        private static decimal GetEffectiveRemainingBaseQuantity(StockLot lot)
        {
            if (lot.RemainingBaseQuantity > 0m)
                return lot.RemainingBaseQuantity;

            var factor = lot.QuantityPerUnitSnapshot > 0m ? lot.QuantityPerUnitSnapshot : 1m;
            return lot.RemainingQuantity * factor;
        }

        private static decimal GetNormalizedStockQuantity(Stock stock)
        {
            return stock.Quantity * GetUnitFactor(stock.ProductUnit);
        }

        private static decimal GetNormalizedInvoiceLineQuantity(InvoiceLine line)
        {
            var factor = GetUnitFactor(line.ProductUnit, line.QuantityPerUnitSnapshot);
            return line.BaseQuantity > 0 ? line.BaseQuantity : line.Quantity * factor;
        }

        private static decimal GetBaseUnitCost(Product? product, ProductUnit? fallbackUnit = null)
        {
            var baseUnit = GetBaseUnit(product, fallbackUnit);

            if (baseUnit?.PurchasePrice > 0)
                return baseUnit.PurchasePrice;

            if (fallbackUnit?.PurchasePrice > 0)
            {
                var factor = GetUnitFactor(fallbackUnit);
                return factor > 0 ? fallbackUnit.PurchasePrice / factor : fallbackUnit.PurchasePrice;
            }

            return 0m;
        }

        private static IQueryable<StockTransaction> ApplyMovementSourceFilter(
            IQueryable<StockTransaction> query,
            StockMovementSource source)
        {
            return source switch
            {
                StockMovementSource.Sale => query.Where(x => x.Invoice != null && x.Invoice.InvoiceType == InvoiceType.Sale),
                StockMovementSource.Return => query.Where(x => x.Invoice != null && x.Invoice.InvoiceType == InvoiceType.Return),
                StockMovementSource.Purchase => query.Where(x => x.Invoice != null && x.Invoice.InvoiceType == InvoiceType.Purchase),
                StockMovementSource.PurchaseReturn => query.Where(x => x.Invoice != null && x.Invoice.InvoiceType == InvoiceType.PurchaseReturn),
                // Stock documents are recognised by StockDocumentId (new movements) or by the
                // document name in their notes (movements saved before StockDocumentId was filled).
                StockMovementSource.StockIn => query.Where(x => x.InvoiceId == null && x.VoucherId == null &&
                    (x.StockId.HasValue || x.StockDocumentId != null || (x.Notes != null && x.Notes.Contains("Stock in document #"))) &&
                    x.TransactionType == TransactionType.Purchase),
                StockMovementSource.StockOut => query.Where(x => x.InvoiceId == null && x.VoucherId == null &&
                    (x.StockId.HasValue || x.StockDocumentId != null || (x.Notes != null && x.Notes.Contains("stock out document #"))) &&
                    x.TransactionType != TransactionType.Purchase),
                StockMovementSource.Adjustment => query.Where(x => x.StockAdjustmentId.HasValue ||
                    (x.InvoiceId == null && x.VoucherId == null && !x.StockId.HasValue && x.TransactionType == TransactionType.Adjustment &&
                     x.StockDocumentId == null && (x.Notes == null || !x.Notes.Contains("stock out document #")))),
                StockMovementSource.Damage => query.Where(x => x.TransactionType == TransactionType.Damage),
                StockMovementSource.Voucher => query.Where(x => x.VoucherId.HasValue),
                _ => query
            };
        }

        private static readonly Regex StockDocumentNoteRegex = new(
            @"stock (?<type>in|out) document #(?<number>[^\s|]+)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static string BuildStockDocumentKey(StockVoucherType type, string documentNumber)
            => $"{(int)type}|{documentNumber.Trim()}";

        private static string ResolveStockDocumentType(StockVoucherType type, string? notes)
        {
            if (type == StockVoucherType.In)
                return "Stock In";

            return notes?.StartsWith("Reverse", StringComparison.OrdinalIgnoreCase) == true
                ? "Stock Out Reversal"
                : "Stock Out";
        }

        private static string ResolveDocumentType(InvoiceType? invoiceType, TransactionType transactionType, bool hasVoucher, bool hasStockDocument)
        {
            if (invoiceType.HasValue)
                return invoiceType.Value.ToString();

            if (hasVoucher)
                return "Voucher";

            if (hasStockDocument)
                return transactionType == TransactionType.Purchase ? "Stock In" : "Stock Out";

            return transactionType.ToString();
        }

    }

    public interface IStockReportService
    {
        Task<List<CurrentStockDto>> GetCurrentStockAsync(string? searchText = null, DateTime? asOfDate = null, int? supplierId = null);
        Task<List<StockMovementDto>> GetStockMovementsAsync(DateTime? from, DateTime? to, int? productId = null, int? supplierId = null, StockMovementSource source = StockMovementSource.All, string? productSearchText = null, string? productNameSearchText = null, string? productBarcodeSearchText = null);
        Task<List<LowStockDto>> GetLowStockAsync(int? supplierId = null);
        Task<List<StockBalanceByDateDto>> GetStockBalanceByDateAsync(DateTime date, bool includeInvoices = true);
        Task<List<InventoryMovementSummaryRowDto>> GetInventoryMovementSummaryAsync(InventoryMovementSummaryFilterDto filter);
        Task<List<ProductProfitRowDto>> GetProductProfitAsync(ProductProfitFilterDto filter);
        Task<List<InactiveProductRowDto>> GetInactiveProductsAsync(InactiveProductsFilterDto filter);
        Task<List<StockValuationRowDto>> GetStockValuationAsync(int? supplierId = null);
        Task<List<ExpiringStockRowDto>> GetExpiringStockAsync(int daysAhead = 90, int? supplierId = null);
        Task<List<StockVarianceRowDto>> GetStockVarianceAsync();
        Task<List<StockAdjustmentRowDto>> GetStockAdjustmentsAsync(DateTime? from, DateTime? to);
        Task<List<PriceListRowDto>> GetPriceListAsync();
        Task<List<ItemCostDetailRowDto>> GetItemCostDetailsAsync();
        Task<HashSet<int>> FindProductIdsByBarcodeAsync(string? barcode);
    }
}
