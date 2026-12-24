using RaccoonWarehouse.Domain.Products;
using System.Globalization;
using System.Linq;

namespace RaccoonWarehouse.Application.Service.Products
{
    /// <summary>
    /// Shared item-barcode lookup used by every search screen: main ITEMCODE (exact or partial),
    /// unit AlternateBarcode (normalized or as typed) and any extra unit barcode (ProductUnitBarcodes).
    /// Scanner prefixes / GS1 are stripped first via <see cref="BarcodeLookup.Normalize"/>.
    /// </summary>
    public static class ProductBarcodeQuery
    {
        public static IQueryable<int>? MatchingProductIds(IQueryable<Product> products, string? barcode)
        {
            var raw = barcode?.Trim();
            if (string.IsNullOrWhiteSpace(raw))
                return null;

            var normalized = BarcodeLookup.Normalize(raw);
            if (string.IsNullOrWhiteSpace(normalized))
                return null;

            var hasNumeric = long.TryParse(normalized, NumberStyles.Integer, CultureInfo.InvariantCulture, out var numeric);

            return products
                .Where(product =>
                    (hasNumeric && product.ITEMCODE == numeric) ||
                    product.ITEMCODE.ToString().Contains(normalized) ||
                    product.ProductUnits!.Any(unit =>
                        unit.AlternateBarcode == normalized ||
                        unit.AlternateBarcode == raw ||
                        unit.Barcodes.Any(entry => entry.NormalizedBarcode == normalized)))
                .Select(product => product.Id);
        }
    }
}
