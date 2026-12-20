using Microsoft.EntityFrameworkCore;
using RaccoonWarehouse.Application.Service.FinancialTransactions;
using RaccoonWarehouse.Application.Service.Generic;
using RaccoonWarehouse.Application.Service.Invoices;
using RaccoonWarehouse.Application.Service.Products;
using RaccoonWarehouse.Application.Service.Stocks;
using RaccoonWarehouse.Core.Common;
using RaccoonWarehouse.Core.Interface;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.InvoiceLines.DTOs;
using RaccoonWarehouse.Domain.Invoices.DTOs;
using RaccoonWarehouse.Domain.Products;
using RaccoonWarehouse.Domain.ProductUnits;
using RaccoonWarehouse.Domain.Stock.DTOs;
using RaccoonWarehouse.Domain.Users;
using RaccoonWarehouse.Domain.Warehouses;
using RaccoonWarehouse.Domain.Units;

namespace RaccoonWarehouse.ImportTool;

internal sealed class PurchaseImportWorkflow
{
    private readonly ApplicationDbContext _db;
    private readonly IUOW _uow;
    private readonly IInvoiceService _invoices;
    private readonly IStockService _stock;
    private readonly IFinancialTransactionService _financial;
    private readonly IProductService _products;

    public PurchaseImportWorkflow(
        ApplicationDbContext db,
        IUOW uow,
        IInvoiceService invoices,
        IStockService stock,
        IFinancialTransactionService financial,
        IProductService products)
    {
        _db = db;
        _uow = uow;
        _invoices = invoices;
        _stock = stock;
        _financial = financial;
        _products = products;
    }

    public async Task<PurchaseExecutionReport> ExecuteAsync(PurchaseWorkbook workbook, bool allowSupplierUpdate, bool createMissing, int defaultSubCategoryId, int defaultUnitId)
    {
        var results = new List<PurchaseExecutionResult>();
        foreach (var invoiceRow in workbook.Invoices)
        {
            var lines = workbook.Lines
                .Where(line => string.Equals(line.InvoiceNumber, invoiceRow.InvoiceNumber, StringComparison.OrdinalIgnoreCase))
                .ToList();
            try
            {
                var result = await ExecuteInvoiceAsync(invoiceRow, lines, allowSupplierUpdate, createMissing, defaultSubCategoryId, defaultUnitId);
                results.Add(result);
            }
            catch (Exception exception)
            {
                _db.ChangeTracker.Clear();
                results.Add(new PurchaseExecutionResult(invoiceRow.InvoiceNumber, false, null, $"Unhandled execution error: {exception.Message}", lines.Count));
            }
        }

        return new PurchaseExecutionReport(results);
    }

    private async Task<PurchaseExecutionResult> ExecuteInvoiceAsync(
        PurchaseInvoiceRow invoiceRow,
        IReadOnlyList<PurchaseLineRow> lineRows,
        bool allowSupplierUpdate,
        bool createMissing,
        int defaultSubCategoryId,
        int defaultUnitId)
    {
        await using var transaction = await _uow.BeginTransactionAsync();
        var supplier = string.IsNullOrWhiteSpace(invoiceRow.Supplier)
            ? null
            : await FindOrCreateSupplierAsync(invoiceRow.Supplier, createMissing);
        var warehouse = await FindOrCreateWarehouseAsync(invoiceRow.Warehouse, createMissing);
        var products = await _db.Set<Product>().AsNoTracking()
            .Include(x => x.ProductUnits!).ThenInclude(x => x.Barcodes)
            .Include(x => x.ProductUnits!).ThenInclude(x => x.Unit)
            .Where(x => !x.IsDeleted)
            .ToListAsync();

        var lines = new List<InvoiceLineWriteDto>();
        foreach (var row in lineRows)
        {
            var (product, unit) = await ResolveOrCreateProductUnitAsync(products, row, supplier, createMissing, defaultSubCategoryId, defaultUnitId);
            lines.Add(new InvoiceLineWriteDto
            {
                ProductId = product.Id,
                ProductUnitId = unit.Id,
                Quantity = row.Quantity,
                FreeQuantity = row.FreeQuantity,
                QuantityPerUnitSnapshot = unit.QuantityPerUnit > 0m ? unit.QuantityPerUnit : 1m,
                BaseQuantity = row.Quantity * (unit.QuantityPerUnit > 0m ? unit.QuantityPerUnit : 1m),
                UnitPrice = row.PurchasePrice,
                UnitCost = row.PurchasePrice,
                SalePrice = row.SalePrice > 0m ? row.SalePrice : unit.SalePrice,
                LineDiscountAmount = row.DiscountAmount,
                TaxExempt = product.TaxExempt == true,
                TaxRate = row.TaxRate > 0m ? row.TaxRate : product.TaxRate ?? 0m,
                ExpiryDate = row.ExpiryDate!.Value,
                CreatedDate = DateTime.Now,
                UpdatedDate = DateTime.Now
            });
        }

        var paymentType = ParsePaymentType(invoiceRow.PaymentType);
        var total = lines.Sum(x => Math.Max(0m, x.Quantity * x.UnitPrice - x.LineDiscountAmount));
        var invoiceDto = new InvoiceWriteDto
        {
            InvoiceNumber = invoiceRow.InvoiceNumber.Trim(),
                SupplierId = supplier?.Id,
                SupplierName = supplier?.Name,
            WarehouseId = warehouse.Id,
            InvoiceType = InvoiceType.Purchase,
            Status = InvoiceStatus.Posted,
            PaymentType = paymentType,
            CostPriceIncludesTax = invoiceRow.CostPriceIncludesTax,
            DocumentDate = invoiceRow.DocumentDate ?? DateTime.Today,
            CreatedDate = invoiceRow.DocumentDate ?? DateTime.Now,
            UpdatedDate = DateTime.Now,
            TotalAmount = total,
            InvoiceLines = lines,
            Payments = new List<InvoicePaymentWriteDto>
            {
                new() { PaymentType = paymentType, Amount = total, CreatedDate = DateTime.Now, UpdatedDate = DateTime.Now }
            }
        };

        var invoiceResult = await _invoices.CreateAsync(invoiceDto);
        if (!invoiceResult.Success || invoiceResult.Data == null)
            return new PurchaseExecutionResult(invoiceRow.InvoiceNumber, false, null, invoiceResult.Message ?? "Invoice creation failed.", lines.Count);

        var movementResult = await _stock.PostMovementsAsync(BuildMovements(invoiceResult.Data, lines, invoiceRow));
        if (!movementResult.Success)
            return new PurchaseExecutionResult(invoiceRow.InvoiceNumber, false, invoiceResult.Data.Id, movementResult.Message ?? "Stock posting failed.", lines.Count);

        if (allowSupplierUpdate && supplier?.Role == UserRole.Supplier)
        {
            var supplierResult = await _products.AssignSupplierToProductsAsync(lines.Select(x => x.ProductId), supplier.Id);
            if (!supplierResult.Success)
                return new PurchaseExecutionResult(invoiceRow.InvoiceNumber, false, invoiceResult.Data.Id, supplierResult.Message ?? "Supplier assignment failed.", lines.Count);
        }

        if (paymentType != PaymentType.Credit)
        {
            var financialResult = await _financial.PostAsync(new RaccoonWarehouse.Domain.FinancialTransactions.DTOs.FinancialPostDto
            {
                Direction = TransactionDirection.Out,
                Method = MapPaymentMethod(paymentType),
                Amount = Math.Abs(invoiceResult.Data.TotalAmount),
                TransactionDate = invoiceRow.DocumentDate ?? DateTime.Now,
                SourceType = FinancialSourceType.PurchaseInvoice,
                SourceId = invoiceResult.Data.Id,
                SupplierId = supplier?.Id,
                Notes = $"Purchase invoice #{invoiceRow.InvoiceNumber}"
            });
            if (!financialResult.Success)
                return new PurchaseExecutionResult(invoiceRow.InvoiceNumber, false, invoiceResult.Data.Id, financialResult.Message ?? "Financial posting failed.", lines.Count);
        }

        await transaction.CommitAsync();
        return new PurchaseExecutionResult(invoiceRow.InvoiceNumber, true, invoiceResult.Data.Id, "Purchase invoice, stock, accounting and financial posting completed.", lines.Count);
    }

    private async Task<User> FindOrCreateSupplierAsync(string name, bool createMissing)
    {
        var supplier = (await _db.Set<User>().ToListAsync())
            .FirstOrDefault(x => string.Equals(x.Name.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase));
        if (supplier != null || !createMissing)
            return supplier ?? throw new InvalidOperationException($"Supplier '{name}' was not found.");

        var nextNumber = (await _db.Set<User>().MaxAsync(x => (int?)x.UserNumber) ?? 0) + 1;
        supplier = new User
        {
            UserNumber = nextNumber,
            Name = name.Trim(),
            PhoneNumber = string.Empty,
            Password = string.Empty,
            Role = UserRole.Supplier,
            CreditStatus = CreditStatus.Active,
            CreatedDate = DateTime.Now,
            UpdatedDate = DateTime.Now
        };
        await _db.Set<User>().AddAsync(supplier);
        await _db.SaveChangesAsync();
        return supplier;
    }

    private async Task<Warehouse> FindOrCreateWarehouseAsync(string name, bool createMissing)
    {
        var warehouse = (await _db.Set<Warehouse>().ToListAsync())
            .FirstOrDefault(x => string.Equals(x.Name.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase)
                              || string.Equals(x.Code?.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase));
        if (warehouse != null || !createMissing)
            return warehouse ?? throw new InvalidOperationException($"Warehouse '{name}' was not found.");

        warehouse = new Warehouse
        {
            Code = name.Trim(),
            Name = name.Trim(),
            Status = WarehouseStatus.active,
            CreatedDate = DateTime.Now,
            UpdatedDate = DateTime.Now
        };
        await _db.Set<Warehouse>().AddAsync(warehouse);
        await _db.SaveChangesAsync();
        return warehouse;
    }

    private async Task<(Product Product, ProductUnit Unit)> ResolveOrCreateProductUnitAsync(
        List<Product> products,
        PurchaseLineRow row,
        User? supplier,
        bool createMissing,
        int defaultSubCategoryId,
        int defaultUnitId)
    {
        var candidates = row.Barcodes.Count == 0 ? new[] { row.Barcode } : row.Barcodes;
        var matches = products.Where(product =>
            (product.ITEMCODE.HasValue && candidates.Any(candidate => NormalizeBarcode(candidate) == NormalizeBarcode(product.ITEMCODE.Value.ToString()))) ||
            product.ProductUnits!.Any(unit => candidates.Any(candidate => unit.AlternateBarcode == candidate.Trim() || unit.Barcodes.Any(x => x.NormalizedBarcode == NormalizeBarcode(candidate))))).ToList();
        if (matches.Count > 1)
            throw new InvalidOperationException($"Barcode '{row.Barcode}' resolves to more than one product.");

        if (matches.Count == 1)
        {
            var product = matches[0];
            var units = product.ProductUnits!.Where(unit =>
                (!string.IsNullOrWhiteSpace(row.Unit) && string.Equals(unit.Unit?.Name, row.Unit.Trim(), StringComparison.OrdinalIgnoreCase)) ||
                candidates.Any(candidate => unit.AlternateBarcode == candidate.Trim() || unit.Barcodes.Any(x => x.NormalizedBarcode == NormalizeBarcode(candidate)))).ToList();
            if (units.Count == 1)
                return (product, units[0]);
            if (!createMissing)
                throw new InvalidOperationException($"Unit '{row.Unit}' does not resolve to exactly one unit for barcode '{row.Barcode}'.");

            var unit = await CreateProductUnitAsync(product.Id, product, row, defaultUnitId);
            product.ProductUnits!.Add(unit);
            return (product, unit);
        }

        if (!createMissing || string.IsNullOrWhiteSpace(row.ProductName))
            throw new InvalidOperationException($"Barcode '{row.Barcode}' does not resolve to a product and PRODUCT_NAME is missing.");

        var productCode = long.TryParse(row.ProductCode, out var parsedCode) ? parsedCode : long.TryParse(row.Barcode, out var parsedBarcode) ? parsedBarcode : (long?)null;
        var createdProduct = new Product
        {
            Name = row.ProductName.Trim(),
            ITEMCODE = productCode,
            SubCategoryId = defaultSubCategoryId,
            SupplierId = supplier?.Id,
            Status = ProductStatus.InStock,
            TaxExempt = false,
            TaxRate = row.TaxRate > 0m ? row.TaxRate : 16m,
            CreatedDate = DateTime.Now,
            UpdatedDate = DateTime.Now
        };
        await _db.Set<Product>().AddAsync(createdProduct);
        await _db.SaveChangesAsync();
        var createdUnit = await CreateProductUnitAsync(createdProduct.Id, createdProduct, row, defaultUnitId);
        createdProduct.ProductUnits = new List<ProductUnit> { createdUnit };
        products.Add(createdProduct);
        return (createdProduct, createdUnit);
    }

    private async Task<ProductUnit> CreateProductUnitAsync(int productId, Product product, PurchaseLineRow row, int defaultUnitId)
    {
        var unitId = defaultUnitId;
        if (!string.IsNullOrWhiteSpace(row.Unit))
        {
            var namedUnit = await _db.Set<Unit>().FirstOrDefaultAsync(x => x.Name == row.Unit.Trim());
            if (namedUnit == null)
            {
                namedUnit = new Unit { Name = row.Unit.Trim(), CreatedDate = DateTime.Now, UpdatedDate = DateTime.Now };
                await _db.Set<Unit>().AddAsync(namedUnit);
                await _db.SaveChangesAsync();
            }
            unitId = namedUnit.Id;
        }
        if (!await _db.Set<Unit>().AnyAsync(x => x.Id == unitId))
            throw new InvalidOperationException($"Default unit id {unitId} was not found.");

        var unit = new ProductUnit
        {
            ProductId = productId,
            UnitId = unitId,
            AlternateBarcode = row.Barcode.Trim(),
            PurchasePrice = row.PurchasePrice,
            SalePrice = row.SalePrice > 0m ? row.SalePrice : row.PurchasePrice,
            UnTaxedPrice = row.PurchasePrice,
            QuantityPerUnit = 1m,
            IsBaseUnit = true,
            IsDefaultSaleUnit = true,
            IsDefaultPurchaseUnit = true,
            CreatedDate = DateTime.Now,
            UpdatedDate = DateTime.Now
        };
        foreach (var barcode in row.Barcodes.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var trimmed = barcode.Trim();
            var normalized = NormalizeBarcode(trimmed);
            if (string.IsNullOrWhiteSpace(trimmed) || await _db.Set<ProductUnitBarcode>().AnyAsync(x => x.NormalizedBarcode == normalized))
                continue;
            unit.Barcodes.Add(new ProductUnitBarcode { Barcode = trimmed, NormalizedBarcode = normalized, CreatedDate = DateTime.Now, UpdatedDate = DateTime.Now });
        }
        await _db.Set<ProductUnit>().AddAsync(unit);
        await _db.SaveChangesAsync();
        return unit;
    }

    private static (Product Product, ProductUnit Unit) ResolveProductUnit(IReadOnlyList<Product> products, PurchaseLineRow row)
    {
        var candidates = row.Barcodes.Count == 0 ? new[] { row.Barcode } : row.Barcodes;
        var matches = products.Where(product =>
            (product.ITEMCODE.HasValue && candidates.Any(candidate => NormalizeBarcode(candidate) == NormalizeBarcode(product.ITEMCODE.Value.ToString()))) ||
            product.ProductUnits!.Any(unit => candidates.Any(candidate => unit.AlternateBarcode == candidate.Trim() || unit.Barcodes.Any(x => x.NormalizedBarcode == NormalizeBarcode(candidate))))).ToList();
        if (matches.Count != 1)
            throw new InvalidOperationException($"Barcode '{row.Barcode}' does not resolve to exactly one product.");

        var product = matches[0];
        var units = product.ProductUnits!.Where(unit =>
            (!string.IsNullOrWhiteSpace(row.Unit) && string.Equals(unit.Unit?.Name, row.Unit.Trim(), StringComparison.OrdinalIgnoreCase)) ||
            candidates.Any(candidate => unit.AlternateBarcode == candidate.Trim() || unit.Barcodes.Any(x => x.NormalizedBarcode == NormalizeBarcode(candidate)))).ToList();
        if (units.Count != 1)
            throw new InvalidOperationException($"Unit '{row.Unit}' does not resolve to exactly one unit for barcode '{row.Barcode}'.");
        return (product, units[0]);
    }

    private static IEnumerable<StockMovementPostDto> BuildMovements(InvoiceWriteDto invoice, IReadOnlyList<InvoiceLineWriteDto> lines, PurchaseInvoiceRow row)
    {
        foreach (var line in lines)
        {
            var factor = line.QuantityPerUnitSnapshot > 0m ? line.QuantityPerUnitSnapshot : 1m;
            var salePrice = line.SalePrice > 0m ? line.SalePrice : line.UnitPrice;
            if (line.Quantity > 0)
                yield return new StockMovementPostDto
                {
                    ProductId = line.ProductId,
                    ProductUnitId = line.ProductUnitId,
                    Quantity = line.Quantity,
                    QuantityPerUnitSnapshot = factor,
                    BaseQuantity = line.Quantity * factor,
                    UnitPrice = line.UnitPrice,
                    PurchasePrice = line.UnitCost,
                    SalePrice = salePrice,
                    ExpiryDate = line.ExpiryDate,
                    TransactionType = TransactionType.Purchase,
                    UpdateCatalogAverageCost = true,
                    InvoiceId = invoice.Id,
                    TransactionDate = row.DocumentDate ?? DateTime.Now,
                    ReferenceNumber = invoice.InvoiceNumber,
                    Notes = $"Purchase invoice #{invoice.InvoiceNumber}"
                };
            if (line.FreeQuantity > 0)
                yield return new StockMovementPostDto
                {
                    ProductId = line.ProductId,
                    ProductUnitId = line.ProductUnitId,
                    Quantity = line.FreeQuantity,
                    QuantityPerUnitSnapshot = factor,
                    BaseQuantity = line.FreeQuantity * factor,
                    UnitPrice = 0m,
                    PurchasePrice = 0m,
                    SalePrice = salePrice,
                    ExpiryDate = line.ExpiryDate,
                    TransactionType = TransactionType.Purchase,
                    UpdateCatalogAverageCost = false,
                    InvoiceId = invoice.Id,
                    TransactionDate = row.DocumentDate ?? DateTime.Now,
                    ReferenceNumber = invoice.InvoiceNumber,
                    Notes = $"Purchase invoice #{invoice.InvoiceNumber} - free quantity"
                };
        }
    }

    private static PaymentType ParsePaymentType(string value)
        => Enum.TryParse<PaymentType>(value.Trim(), true, out var parsed) ? parsed : throw new InvalidOperationException($"Unsupported payment type '{value}'.");

    private static PaymentMethod MapPaymentMethod(PaymentType paymentType)
        => paymentType switch
        {
            PaymentType.Cash => PaymentMethod.Cash,
            PaymentType.Debit => PaymentMethod.BankTransfer,
            PaymentType.Check => PaymentMethod.Check,
            PaymentType.MobilePayment => PaymentMethod.MobilePayment,
            PaymentType.Credit => PaymentMethod.Credit,
            PaymentType.Master => PaymentMethod.Master,
            PaymentType.Visa => PaymentMethod.Visa,
            _ => PaymentMethod.Cash
        };

    private static string NormalizeBarcode(string value)
        => new string((value ?? string.Empty).Where(char.IsLetterOrDigit).ToArray()).TrimStart('0') switch
        {
            "" => "0",
            var normalized => normalized
        };
}

internal sealed record PurchaseExecutionResult(string InvoiceNumber, bool Success, int? InvoiceId, string Message, int LineCount);

internal sealed class PurchaseExecutionReport(IReadOnlyList<PurchaseExecutionResult> results)
{
    public IReadOnlyList<PurchaseExecutionResult> Results { get; } = results;
    public int SuccessCount => Results.Count(x => x.Success);
    public int FailureCount => Results.Count(x => !x.Success);
}
