using System.Linq.Expressions;
using System.Windows.Controls;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.InvoiceLines.DTOs;
using RaccoonWarehouse.Domain.Products.DTOs;
using RaccoonWarehouse.Domain.ProductUnits;
using RaccoonWarehouse.Domain.ProductUnits.DTOs;
using RaccoonWarehouse.Domain.Stock;
using RaccoonWarehouse.Domain.Stock.DTOs;
using RaccoonWarehouse.Domain.Units.DTOs;
using RaccoonWarehouse.Helpers.Localization;

namespace RaccoonWarehouse.Invoices;

public partial class POS
{
    private void RecalculateLineFromCurrentValues(InvoiceLineWriteDto line)
    {
        if (line.Quantity == 0)
            return;

        var grossLineTotal = line.Quantity * line.UnitPrice;
        var lineDiscount = Math.Clamp(line.LineDiscountAmount, 0m, Math.Abs(grossLineTotal));
        line.LineDiscountAmount = Math.Round(lineDiscount, 3, MidpointRounding.AwayFromZero);
        if (line.LineDiscountIsPercentage && grossLineTotal > 0m)
        {
            line.LineDiscountPercent = Math.Round(
                line.LineDiscountAmount / grossLineTotal * 100m,
                3, MidpointRounding.AwayFromZero);
            line.LineDiscountInput = $"{line.LineDiscountPercent:0.######}%";
        }
        var lineTotal = grossLineTotal - line.LineDiscountAmount;
        var costTotal = line.Quantity * line.UnitCost;
        var product = FindProductForLine(line);
        var taxExempt = product?.TaxExempt ?? line.TaxExempt;
        var taxRate = taxExempt ? 0m : Math.Max(0m, product?.TaxRate ?? line.TaxRate);
        var divisor = 1m + taxRate / 100m;
        var lineSubTotal = taxExempt || divisor <= 0m
            ? lineTotal
            : Math.Round(lineTotal / divisor, 3);

        line.TaxExempt = taxExempt;
        line.TaxRate = taxRate;
        line.LineSubTotal = lineSubTotal;
        line.TaxAmount = Math.Round(lineTotal - lineSubTotal, 3);
        line.ProfitBeforeTax = lineSubTotal - costTotal;
        line.Profit = line.ProfitBeforeTax;
        var quantityPerUnit = line.QuantityPerUnitSnapshot > 0 ? line.QuantityPerUnitSnapshot : 1m;
        var fractionalUnit = product?.ProductUnits?.FirstOrDefault(unit => unit.Id == line.ProductUnitId);
        // A returned retail line carries the same W.PPP notation as the sale, with a minus sign.
        var isReturnedRetailLine = line.Quantity < 0m &&
            _currentInvoice.InvoiceType is InvoiceType.Return or InvoiceType.Exchange;
        if ((line.PartialSaleResolved || isReturnedRetailLine) && fractionalUnit?.AllowFractionalSale == true &&
            fractionalUnit.FractionalPartsPerUnit >= 2m &&
            fractionalUnit.FractionalPartsPerUnit == decimal.Truncate(fractionalUnit.FractionalPartsPerUnit) &&
            line.Quantity != decimal.Truncate(line.Quantity))
        {
            var absoluteQuantity = Math.Abs(line.Quantity);
            var wholeUnits = decimal.Truncate(absoluteQuantity);
            var partsSold = wholeUnits * fractionalUnit.FractionalPartsPerUnit +
                            (absoluteQuantity - wholeUnits) * 1000m;
            var baseQuantity = Math.Round(
                partsSold / fractionalUnit.FractionalPartsPerUnit * quantityPerUnit,
                6, MidpointRounding.AwayFromZero);
            line.BaseQuantity = line.Quantity < 0m ? -baseQuantity : baseQuantity;
        }
        else
        {
            // Normal base-unit and whole-quantity sales keep the existing behavior.
            line.BaseQuantity = line.Quantity * quantityPerUnit;
        }
    }

    private ProductReadDto? FindProductForLine(InvoiceLineWriteDto line)
    {
        if (line.SelectedProduct != null)
            return line.SelectedProduct;

        return Products.FirstOrDefault(p => p.Id == line.ProductId);
    }

    private static InvoiceLineWriteDto CloneLineSnapshot(InvoiceLineWriteDto source, decimal quantity, string? originalInvoiceId = null)
    {
        var divisor = source.Quantity == 0 ? 1 : Math.Abs(source.Quantity);

        return new InvoiceLineWriteDto
        {
            ProductId = source.ProductId,
            ProductName = source.ProductName,
            ProductUnitId = source.ProductUnitId,
            // Unit settings travel with the copy so its base quantity can be recalculated.
            ProductUnit = source.ProductUnit,
            SelectedProduct = source.SelectedProduct,
            QuantityPerUnitSnapshot = source.QuantityPerUnitSnapshot,
            RetailPartsPerUnitSnapshot = source.RetailPartsPerUnitSnapshot,
            RetailPiecePriceSnapshot = source.RetailPiecePriceSnapshot,
            RetailPieceCostSnapshot = source.RetailPieceCostSnapshot,
            BaseQuantity = (source.BaseQuantity / divisor) * quantity,
            UnitPrice = source.UnitPrice,
            UnitCost = source.UnitCost,
            PurchaseAcquisitionCost = source.PurchaseAcquisitionCost.HasValue
                ? Math.Abs(quantity) * source.UnitCost : null,
            AvailableQuantitySnapshot = source.AvailableQuantitySnapshot,
            UnitNameSnapshot = source.UnitNameSnapshot,
            TaxExempt = source.TaxExempt,
            TaxRate = source.TaxRate,
            // A return puts stock back with the sale's expiry date.
            ExpiryDate = source.ExpiryDate,
            Quantity = quantity,
            LineDiscountAmount = source.Quantity == 0m
                ? 0m
                : Math.Round(source.LineDiscountAmount / divisor * Math.Abs(quantity), 3, MidpointRounding.AwayFromZero),
            LineDiscountIsPercentage = source.LineDiscountIsPercentage,
            LineSubTotal = (source.LineSubTotal / divisor) * quantity,
            TaxAmount = (source.TaxAmount / divisor) * quantity,
            ProfitBeforeTax = (source.ProfitBeforeTax / divisor) * quantity,
            Profit = (source.Profit / divisor) * quantity,
            OriginalInvoiceId = originalInvoiceId ?? source.OriginalInvoiceId
        };
    }

    private decimal GetDefaultSalePrice(InvoiceLineWriteDto line)
    {
        var stockPrice = _stockLookup.TryGetValue((line.ProductId, line.ProductUnitId), out var stock)
            ? stock.SalePrice
            : 0m;

        var product = FindProductForLine(line);
        var unit = product?.ProductUnits?.FirstOrDefault(u => u.Id == line.ProductUnitId)
                   ?? ProductUnitSelector.GetDefaultSaleUnit(product?.ProductUnits);

        if (unit != null)
            return SalePricePolicy.Pick(stockPrice, unit.SalePrice);

        return stockPrice > 0m ? stockPrice : line.UnitPrice;
    }

    private void ResetPriceBelowCost(InvoiceLineWriteDto line, decimal enteredPrice, TextBox? editor = null)
    {
        var defaultPrice = GetDefaultSalePrice(line);
        ShowPaymentValidationMessage(
            UiText.T(
                $"لا يمكن بيع الصنف {line.ProductName} بسعر أقل من التكلفة. السعر المدخل: {enteredPrice:0.000}، التكلفة: {line.UnitCost:0.000}. سيتم إعادة السعر الافتراضي: {defaultPrice:0.000}.",
                $"Cannot sell {line.ProductName} below cost. Entered price: {enteredPrice:0.000}, cost: {line.UnitCost:0.000}. The default price will be restored: {defaultPrice:0.000}."),
            UiText.T("تنبيه", "Notice"));

        line.UnitPrice = defaultPrice;
        if (editor != null)
            editor.Text = defaultPrice.ToString("0.000");
    }

    private async Task<List<StockReadDto>> GetAvailableStocksForProductAsync(int productId)
    {
        var result = await _stockService.GetAllWithFilteringAndIncludeAsync(
            s => s.ProductId == productId && s.Quantity > 0,
            new Expression<Func<Stock, object>>[]
            {
                s => s.Product,
                s => s.Product.SubCategory,
                s => s.Product.Brand,
                s => s.Product.ProductUnits,
                s => s.ProductUnit,
                s => s.ProductUnit.Unit
            });

        var stocks = result?.Data?
            .Where(stock => stock.Product != null && stock.ProductUnit != null && stock.Quantity > 0)
            .ToList()
            ?? new List<StockReadDto>();

        CacheStocks(stocks);
        return stocks;
    }

    private StockReadDto? ResolvePreferredStock(IEnumerable<StockReadDto> stocks, int? preferredUnitId = null)
    {
        var stockList = stocks?.Where(stock => stock.Quantity > 0).ToList() ?? new List<StockReadDto>();
        if (stockList.Count == 0)
            return null;

        if (preferredUnitId.HasValue)
        {
            var preferred = stockList.FirstOrDefault(stock => stock.ProductUnitId == preferredUnitId.Value);
            if (preferred != null)
                return preferred;
        }

        var product = stockList.First().Product;
        var defaultUnitId = ProductUnitSelector.GetDefaultSaleUnit(product?.ProductUnits)?.Id;
        if (defaultUnitId.HasValue)
        {
            var defaultStock = stockList.FirstOrDefault(stock => stock.ProductUnitId == defaultUnitId.Value);
            if (defaultStock != null)
                return defaultStock;
        }

        return stockList
            .OrderByDescending(stock => stock.Quantity)
            .ThenBy(stock => stock.ProductUnit?.Unit?.Name)
            .FirstOrDefault();
    }

    private void CacheStocks(IEnumerable<StockReadDto> stocks)
    {
        var groupedStocks = stocks
            .Where(s => s != null && s.ProductId > 0 && s.ProductUnitId > 0)
            .GroupBy(s => s.ProductId);

        foreach (var group in groupedStocks)
        {
            foreach (var stock in group)
            {
                _stockLookup[(stock.ProductId, stock.ProductUnitId)] = stock;

                var productUnit = stock.Product?.ProductUnits?.FirstOrDefault(unit => unit.Id == stock.ProductUnitId);
                if (productUnit != null)
                    productUnit.PurchasePrice = stock.PurchasePrice;
            }

            var firstStock = ResolvePreferredStock(group);
            if (firstStock?.Product != null)
            {
                firstStock.Product.CurrentSalePrice = firstStock.Product.DefaultSalePrice;
                firstStock.Product.CurrentPurchasePrice = firstStock.PurchasePrice;
            }
        }
    }

    private static bool HasHydratedUnits(ProductReadDto? product)
    {
        return product?.ProductUnits?.Any(unit => unit.Unit != null && !string.IsNullOrWhiteSpace(unit.Unit.Name)) == true;
    }

    private ProductReadDto? ResolveProductForUnits(int productId)
    {
        var product = Products.FirstOrDefault(p => p.Id == productId);
        if (HasHydratedUnits(product))
            return product;

        return null;
    }

    private async Task<ProductReadDto?> ResolveProductForUnitsAsync(int productId)
    {
        if (_hydratedProducts.TryGetValue(productId, out var hydratedProduct))
            return hydratedProduct;

        var cachedProduct = ResolveProductForUnits(productId);
        if (cachedProduct != null)
        {
            _hydratedProducts[productId] = cachedProduct;
            return cachedProduct;
        }

        if (productId <= 0)
            return null;

        try
        {
            var result = await _productService.GetByIdWithUnitsAsync(productId);
            var product = result?.Data;
            if (product == null)
                return null;

            _hydratedProducts[productId] = product;
            if (product.ProductUnits != null)
                _hydratedProductUnits[productId] = product.ProductUnits.ToList();
            return product;
        }
        catch
        {
            return null;
        }
    }

    private async Task<ProductReadDto?> ResolveProductWithUnitsAsync(ProductReadDto product)
    {
        if (product.Id <= 0)
            return product;

        var resolvedProduct = await ResolveProductForUnitsAsync(product.Id) ?? product;

        // Barcode search already resolved the display name from the POS stock search.
        // Preserve it when the hydration query returns an incomplete product projection.
        if (string.IsNullOrWhiteSpace(resolvedProduct.Name) && !string.IsNullOrWhiteSpace(product.Name))
            resolvedProduct.Name = product.Name;

        return resolvedProduct;
    }

    private async Task<List<ProductUnitWriteDto>> GetAvailableUnitsForProductAsync(int productId)
    {
        var product = await ResolveProductForUnitsAsync(productId);
        return product?.ProductUnits?
            .Select(MapProductUnit)
            .OrderByDescending(unit => unit.IsDefaultSaleUnit)
            .ThenBy(unit => unit.DisplayName)
            .ToList()
            ?? new List<ProductUnitWriteDto>();
    }

    private static ProductUnitWriteDto MapAvailableUnit(StockReadDto stock)
    {
        return new ProductUnitWriteDto
        {
            Id = stock.ProductUnitId,
            ProductId = stock.ProductId,
            UnitId = stock.ProductUnit?.UnitId ?? 0,
            Unit = stock.ProductUnit?.Unit == null
                ? null
                : new UnitWriteDto
                {
                    Id = stock.ProductUnit.Unit.Id,
                    Name = stock.ProductUnit.Unit.Name,
                    CreatedDate = stock.ProductUnit.Unit.CreatedDate,
                    UpdatedDate = stock.ProductUnit.Unit.UpdatedDate
                },
            QuantityPerUnit = stock.ProductUnit?.QuantityPerUnit ?? 1m,
            AllowFractionalSale = stock.ProductUnit?.AllowFractionalSale ?? false,
            FractionalPartsPerUnit = stock.ProductUnit?.FractionalPartsPerUnit ?? 0m,
            FractionalPartName = stock.ProductUnit?.FractionalPartName,
            FractionalSalePrice = stock.ProductUnit?.FractionalSalePrice,
            FractionalSaleCost = stock.ProductUnit?.FractionalSaleCost,
            PurchasePrice = stock.PurchasePrice,
            SalePrice = stock.SalePrice,
            IsDefaultSaleUnit = stock.ProductUnit?.IsDefaultSaleUnit ?? false,
            IsDefaultPurchaseUnit = stock.ProductUnit?.IsDefaultPurchaseUnit ?? false
        };
    }

    private static ProductUnitWriteDto MapProductUnit(ProductUnitReadDto unit)
    {
        return new ProductUnitWriteDto
        {
            Id = unit.Id,
            ProductId = unit.ProductId,
            AlternateBarcode = unit.AlternateBarcode,
            AlternateBarcodes = unit.AlternateBarcodes?.ToList() ?? new List<string>(),
            UnitId = unit.UnitId,
            Unit = unit.Unit == null
                ? null
                : new UnitWriteDto
                {
                    Id = unit.Unit.Id,
                    Name = unit.Unit.Name ?? string.Empty,
                    CreatedDate = unit.Unit.CreatedDate,
                    UpdatedDate = unit.Unit.UpdatedDate
                },
            QuantityPerUnit = unit.QuantityPerUnit,
            AllowFractionalSale = unit.AllowFractionalSale,
            FractionalPartsPerUnit = unit.FractionalPartsPerUnit,
            FractionalPartName = unit.FractionalPartName,
            FractionalSalePrice = unit.FractionalSalePrice,
            FractionalSaleCost = unit.FractionalSaleCost,
            PurchasePrice = unit.PurchasePrice,
            SalePrice = unit.SalePrice,
            IsBaseUnit = unit.IsBaseUnit,
            IsDefaultSaleUnit = unit.IsDefaultSaleUnit,
            IsDefaultPurchaseUnit = unit.IsDefaultPurchaseUnit
        };
    }
}
