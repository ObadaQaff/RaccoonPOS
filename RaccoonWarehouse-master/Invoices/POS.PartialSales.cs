using Microsoft.Extensions.DependencyInjection;
using RaccoonWarehouse.Application.Service.Products;
using RaccoonWarehouse.Application.Service.ProductUnits;
using RaccoonWarehouse.Application.Service.Sales;
using RaccoonWarehouse.Domain.InvoiceLines.DTOs;
using RaccoonWarehouse.Domain.Products.DTOs;
using RaccoonWarehouse.Domain.ProductUnits.DTOs;
using RaccoonWarehouse.Helpers.Localization;
using System.Globalization;
using System.Windows;
using MessageBox = RaccoonWarehouse.Common.Diagnostics.LoggedMessageBox;

namespace RaccoonWarehouse.Invoices;

public partial class POS
{
    private readonly Dictionary<int, int> _partialSaleRefreshVersions = new();
    private readonly HashSet<int> _pendingPartialSaleProducts = new();
    private bool _partialSaleSetupOpen;
    private bool _partialSaleResolutionInProgress;
    private bool _partialSaleWindowClosed;
    private sealed record PartialSaleResolution(
        bool Success,
        decimal Quantity,
        decimal FullPackageQuantity = 0m,
        decimal RemainderQuantity = 0m);

    private void PartialSaleUnitsChanged(int productId, IReadOnlyList<ProductUnitReadDto>? units)
    {
        if (_partialSaleWindowClosed)
            return;
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(() => PartialSaleUnitsChanged(productId, units)));
            return;
        }
        var version = _partialSaleRefreshVersions.GetValueOrDefault(productId) + 1;
        _partialSaleRefreshVersions[productId] = version;
        if (units != null)
        {
            ApplyPartialSaleCatalogUnits(productId, units);
            return;
        }

        // Refresh after a product edit, outside quantity entry and on an
        // independent DbContext. Until it completes, stale data is not used.
        _pendingPartialSaleProducts.Add(productId);
        ProductSearchWindow.InvalidateCachedProductUnits(productId);
        _hydratedProducts.Remove(productId);
        _hydratedProductUnits.Remove(productId);
        _ = RefreshPartialSaleCatalogUnitsAsync(productId, version);
    }

    private async Task RefreshPartialSaleCatalogUnitsAsync(int productId, int version)
    {
        try
        {
            using var scope = _serviceProvider.CreateScope();
            var service = scope.ServiceProvider.GetRequiredService<IProductService>();
            var result = await service.GetByIdWithUnitsAsync(productId);
            if (_partialSaleWindowClosed || _partialSaleRefreshVersions.GetValueOrDefault(productId) != version)
                return;
            if (result.Success && result.Data?.ProductUnits != null)
                ApplyPartialSaleCatalogUnits(productId, result.Data.ProductUnits.ToList());
            else
                ProductSearchWindow.InvalidateCatalogCache();
        }
        catch (Exception exception)
        {
            System.Diagnostics.Debug.WriteLine(exception);
            if (!_partialSaleWindowClosed && _partialSaleRefreshVersions.GetValueOrDefault(productId) == version)
                ProductSearchWindow.InvalidateCatalogCache();
            // Keep this entry pending so a failed refresh cannot enable a sale
            // using an obsolete AllowFractionalSale flag.
        }
    }

    private void ApplyPartialSaleCatalogUnits(int productId, IReadOnlyList<ProductUnitReadDto> units)
    {
        ProductSearchWindow.UpdateCachedProductUnits(productId, units);
        _hydratedProductUnits[productId] = units.ToList();
        if (_hydratedProducts.TryGetValue(productId, out var product))
            product.ProductUnits = units.ToList();
        foreach (var row in _invoiceLines.Where(row => row.ProductId == productId))
        {
            if (row.SelectedProduct != null)
                row.SelectedProduct.ProductUnits = units.ToList();
        }
        foreach (var item in Products.Where(item => item.Id == productId))
            item.ProductUnits = units.ToList();
        _pendingPartialSaleProducts.Remove(productId);
    }

    private void ShowPartialSaleCatalogNotReady()
        => MessageBox.Show(this,
            UiText.T("إعدادات وحدات الصنف قيد التحديث أو غير متاحة. أعد فتح بحث الأصناف ثم حاول مجدداً.",
                "Product unit settings are updating or unavailable. Reopen product search and try again."),
            UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);

    // Partial sale (a decimal quantity = pieces of a pack) is offered to pharmacies only.
    // True when the quantity was refused and the cashier was told why; the caller keeps the old quantity.
    // No owner window on purpose: this also runs while the product search window is in front.
    private static bool RefusePartialQuantityWhenNotOffered(decimal quantity)
    {
        if (RaccoonWarehouse.Domain.Settings.BusinessProfile.OffersPartialSale ||
            quantity == decimal.Truncate(quantity))
            return false;

        MessageBox.Show(
            UiText.T("الكمية لازم تكون عدداً صحيحاً. البيع بأجزاء العبوة غير مفعّل في هذا النشاط؛ اختر الوحدة الأصغر من عمود الوحدة.",
                "Enter a whole quantity. Selling parts of a pack is off for this activity; choose the smaller unit in the unit column."),
            UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
        return true;
    }

    private async Task<PartialSaleResolution> ResolvePartialSaleAsync(InvoiceLineWriteDto line, decimal input)
    {
        if (_partialSaleResolutionInProgress)
            return new(false, input);

        _partialSaleResolutionInProgress = true;
        try
        {
            return await ResolvePartialSaleCoreAsync(line, input);
        }
        finally
        {
            _partialSaleResolutionInProgress = false;
        }
    }

    private async Task<PartialSaleResolution> ResolvePartialSaleCoreAsync(InvoiceLineWriteDto line, decimal input)
    {
        if (input <= 0m)
            return new(false, input);
        if (input == decimal.Truncate(input))
            return new(true, input);
        // Partial sale is off for this activity: stop here, before any setup dialog or database write.
        if (RefusePartialQuantityWhenNotOffered(input))
            return new(false, input);
        if (_partialSaleSetupOpen)
            return new(false, input);

        // The full catalog is indexed once when loaded. No product, unit or
        // stock query is made here to decide whether the shortcut is allowed.
        if (!TryGetPartialSaleUnits(line, out var units))
        {
            ShowPartialSaleCatalogNotReady();
            return new(false, input);
        }
        var source = units.FirstOrDefault(unit => unit.Id == line.ProductUnitId);
        if (source == null)
        {
            ShowPartialSaleCatalogNotReady();
            return new(false, input);
        }
        if (_pendingPartialSaleProducts.Contains(line.ProductId) ||
            source.FractionalSalePrice == null || source.FractionalSaleCost == null)
        {
            // A product editor may have updated the unit in another window or
            // process while POS still holds the previous catalog snapshot.
            // Refresh before falling back to normal-price-per-part arithmetic.
            var refreshVersion = _partialSaleRefreshVersions.GetValueOrDefault(line.ProductId) + 1;
            _partialSaleRefreshVersions[line.ProductId] = refreshVersion;
            _pendingPartialSaleProducts.Add(line.ProductId);
            await RefreshPartialSaleCatalogUnitsAsync(line.ProductId, refreshVersion);

            if (!TryGetPartialSaleUnits(line, out units) ||
                _pendingPartialSaleProducts.Contains(line.ProductId))
            {
                ShowPartialSaleCatalogNotReady();
                return new(false, input);
            }

            source = units.FirstOrDefault(unit => unit.Id == line.ProductUnitId);
            if (source == null)
            {
                ShowPartialSaleCatalogNotReady();
                return new(false, input);
            }
        }
        else
        {
            _pendingPartialSaleProducts.Remove(line.ProductId);
        }
        if (ProductUnitService.IsTapeUnitName(source.Unit?.Name))
        {
            MessageBox.Show(this,
                UiText.T("البيع الجزئي غير مسموح لهذه الوحدة. فعّل خيار بيع جزئي من بطاقة الصنف.",
                    "Partial sale is not available for the Tape unit."),
                UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return new(false, input);
        }
        if (source.QuantityPerUnit <= 0m)
        {
            ShowPartialSaleCatalogNotReady();
            return new(false, input);
        }
        var hasValidParts = source.FractionalPartsPerUnit >= 2m &&
                            source.FractionalPartsPerUnit == decimal.Truncate(source.FractionalPartsPerUnit);
        var fractionalSalePrice = source.FractionalSalePrice;
        var fractionalSaleCost = source.FractionalSaleCost;
        if (!source.AllowFractionalSale || fractionalSalePrice == null || fractionalSaleCost == null)
        {
            var invoiceBeforeSetup = _currentInvoice;
            var resetVersionBeforeSetup = _posResetVersion;
            _partialSaleSetupOpen = true;
            try
            {
                var dialog = new FractionalSaleConfigurationWindow(line.ProductName ?? line.SelectedProduct?.Name ?? "",
                    source.Unit?.Name ?? line.UnitNameSnapshot ?? "", source.SalePrice, source.PurchasePrice,
                    source.FractionalPartsPerUnit)
                { Owner = this };
                if (dialog.ShowDialog() != true)
                    return new(false, input);

                using var scope = _serviceProvider.CreateScope();
                var service = scope.ServiceProvider.GetRequiredService<IProductUnitService>();
                RaccoonWarehouse.Core.Common.Result<List<ProductUnitReadDto>> result;
                var wasEnabled = IsEnabled;
                try
                {
                    IsEnabled = false;
                    _loading.Show();
                    result = await service.ConfigureFractionalSaleAsync(
                        source.Id, dialog.PartsPerUnit, dialog.FractionalSalePrice, dialog.FractionalSaleCost);
                }
                finally
                {
                    _loading.Hide();
                    if (!_partialSaleWindowClosed)
                        IsEnabled = wasEnabled;
                }
                if (_partialSaleWindowClosed || _posResetVersion != resetVersionBeforeSetup ||
                    !ReferenceEquals(_currentInvoice, invoiceBeforeSetup))
                    return new(false, input);
                if (!result.Success || result.Data == null)
                {
                    MessageBox.Show(this, result.Message ?? UiText.T("تعذر حفظ إعدادات الشريط.", "Could not save tape settings."),
                        UiText.T("خطأ", "Error"), MessageBoxButton.OK, MessageBoxImage.Warning);
                    return new(false, input);
                }
                ApplyPartialSaleCatalogUnits(line.ProductId, result.Data);
                units = result.Data;
                source = units.First(unit => unit.Id == source.Id);
                fractionalSalePrice = source.FractionalSalePrice;
                fractionalSaleCost = source.FractionalSaleCost;
            }
            catch (Exception exception)
            {
                System.Diagnostics.Debug.WriteLine(exception);
                MessageBox.Show(this, UiText.T("تعذر حفظ إعدادات الشريط.", "Could not save tape settings."),
                    UiText.T("خطأ", "Error"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return new(false, input);
            }
            finally
            {
                _partialSaleSetupOpen = false;
            }
        }

        if (fractionalSalePrice == null || fractionalSaleCost == null ||
            fractionalSalePrice <= 0m || fractionalSaleCost < 0m ||
            source.FractionalPartsPerUnit < 2m ||
            source.FractionalPartsPerUnit != decimal.Truncate(source.FractionalPartsPerUnit))
        {
            ShowPartialSaleCatalogNotReady();
            return new(false, input);
        }
        var parts = source.FractionalPartsPerUnit;
        if (parts < 2m || !ProductUnitService.TrySplitPartialQuantity(
                input, parts, out var fullPackages, out var remainderPieces))
        {
            ShowInvalidPartialSaleQuantity();
            return new(false, input);
        }

        var remainderQuantity = ProductUnitService.ComposeNormalizedRetailQuantity(0m, remainderPieces);
        var normalizedQuantity = ProductUnitService.ComposeNormalizedRetailQuantity(fullPackages, remainderPieces);

        // Keep the main unit on the invoice row. The decimal input is a shortcut
        // for a partial quantity, while the conversion metadata is used to
        // calculate base quantity, price, and cost. The normalized quantity
        // can contain complete units plus a remainder, such as 1.001.
        var oldPercentage = line.LineDiscountIsPercentage ? line.LineDiscountPercent : 0m;
        var product = line.SelectedProduct ?? new ProductReadDto { Id = line.ProductId, Name = line.ProductName };
        product.ProductUnits = units.ToList();
        line.SelectedProduct = product;
        // The partial-sale unit list comes straight from the database and has no display
        // barcode for migrated items; keep the one the line already shows.
        var previousUnit = line.ProductUnit;
        var resolvedUnit = MapProductUnit(source);
        if (previousUnit != null && previousUnit.Id == resolvedUnit.Id)
        {
            if (string.IsNullOrWhiteSpace(resolvedUnit.AlternateBarcode))
                resolvedUnit.AlternateBarcode = previousUnit.AlternateBarcode;
            if (resolvedUnit.AlternateBarcodes.Count == 0 && previousUnit.AlternateBarcodes?.Count > 0)
                resolvedUnit.AlternateBarcodes = previousUnit.AlternateBarcodes.ToList();
        }

        line.ProductUnitId = source.Id;
        line.ProductUnit = resolvedUnit;
        line.UnitNameSnapshot = source.Unit?.Name ?? line.UnitNameSnapshot;
        line.QuantityPerUnitSnapshot = source.QuantityPerUnit;
        line.Quantity = normalizedQuantity;
        if (remainderPieces <= 0m)
        {
            line.Quantity = fullPackages;
            line.BaseQuantity = fullPackages * source.QuantityPerUnit;
            PosPerformanceLogger.WriteQuantityTrace("pos.normalized", line.ProductId, source.Id,
                line.Quantity, line.BaseQuantity, source.QuantityPerUnit,
                $"invoice_number={_currentInvoice?.InvoiceNumber}\tinput={input}\tinput_scale={(decimal.GetBits(input)[3] >> 16) & 0xFF}\tparts_per_unit={source.FractionalPartsPerUnit}\twhole={fullPackages}\tremainder_pieces={remainderPieces}");
            line.UnitPrice = source.SalePrice;
            line.UnitCost = source.PurchasePrice;
            line.PartialSaleResolved = false;
            RecalculateLineFromCurrentValues(line);
            return new(true, fullPackages, fullPackages, 0m);
        }

        if (!ProductUnitService.TryConvertNormalizedRetailQuantityToBaseQuantity(
                normalizedQuantity,
                source.FractionalPartsPerUnit,
                source.QuantityPerUnit,
                out var baseQuantity))
        {
            ShowInvalidPartialSaleQuantity();
            return new(false, input);
        }
        line.BaseQuantity = baseQuantity;
        PosPerformanceLogger.WriteQuantityTrace("pos.normalized", line.ProductId, source.Id,
            line.Quantity, baseQuantity, source.QuantityPerUnit,
            $"invoice_number={_currentInvoice?.InvoiceNumber}\tinput={input}\tinput_scale={(decimal.GetBits(input)[3] >> 16) & 0xFF}\tparts_per_unit={source.FractionalPartsPerUnit}\twhole={fullPackages}\tremainder_pieces={remainderPieces}");
        // Persist equivalent values because invoice and stock layers calculate
        // totals as Quantity * UnitPrice. The equivalent value includes both
        // complete packages and the remaining pieces.
        var mixedSaleTotal = fullPackages * source.SalePrice +
                             fractionalSalePrice.Value * remainderPieces;
        var mixedCostTotal = fullPackages * source.PurchasePrice +
                             fractionalSaleCost.Value * remainderPieces;
        line.UnitPrice = mixedSaleTotal / normalizedQuantity;
        line.UnitCost = mixedCostTotal / normalizedQuantity;
        line.PartialSaleResolved = true;
        if (line.LineDiscountIsPercentage && !_invoiceDiscountRows.ContainsKey(line))
            line.LineDiscountAmount = Math.Round(mixedSaleTotal * oldPercentage / 100m,
                3, MidpointRounding.AwayFromZero);
        _hydratedProducts[line.ProductId] = product;
        _hydratedProductUnits[line.ProductId] = units.ToList();
        RecalculateLineFromCurrentValues(line);
        return new(true, normalizedQuantity, fullPackages, remainderQuantity);
    }

    private static bool TryGetPartialSaleUnits(
        InvoiceLineWriteDto line,
        out IReadOnlyList<ProductUnitReadDto> units)
    {
        if (ProductSearchWindow.TryGetCachedProductUnits(line.ProductId, out units))
            return true;

        // The shared catalog cache is an optimization, not the source of
        // truth for a line that was already added to the invoice. Product
        // selection hydrates the same unit metadata onto SelectedProduct, so
        // use it while the shared cache is unavailable or refreshing.
        if (line.SelectedProduct?.ProductUnits is { Count: > 0 } selectedUnits)
        {
            units = selectedUnits.ToList();
            return true;
        }

        units = Array.Empty<ProductUnitReadDto>();
        return false;
    }

    private void ShowInvalidPartialSaleQuantity()
        => MessageBox.Show(this,
            UiText.T("أدخل 0.001 لشريط واحد أو 0.010 لعشرة أشرطة. استخدم ثلاثة منازل عشرية للكمية الجزئية.",
                "Enter 0.001 for one piece or 0.010 for ten pieces. Use three decimal places for partial quantities."),
            UiText.T("كمية غير صالحة", "Invalid quantity"), MessageBoxButton.OK, MessageBoxImage.Warning);
}
