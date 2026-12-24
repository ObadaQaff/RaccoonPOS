using Microsoft.EntityFrameworkCore;
using RaccoonWarehouse.Core.Common;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.Settings;

namespace RaccoonWarehouse.Application.Service.Settings;

public interface IInventoryCostingSettingsService
{
    Task EnsureDefaultsAsync();
    Task<InventoryCostingMethod> GetCurrentMethodAsync();
    Task<string> GetAccountingBasisAsync();
    Task<Result<InventoryCostingMethod>> SetCurrentMethodAsync(InventoryCostingMethod method);
    Task<bool> GetLegacyClearanceModeAsync();
    Task<Result<bool>> SetLegacyClearanceModeAsync(bool enabled);
    Task<SalePriceSource> GetSalePriceSourceAsync();
    Task<Result<SalePriceSource>> SetSalePriceSourceAsync(SalePriceSource source);
    Task<PosLotSelectionMode> GetPosLotSelectionModeAsync();
    Task<Result<PosLotSelectionMode>> SetPosLotSelectionModeAsync(PosLotSelectionMode mode);
    Task LoadPosPoliciesAsync();
}

public sealed class InventoryCostingSettingsService : IInventoryCostingSettingsService
{
    public const string InventoryCostingMethodKey = "InventoryCostingMethod";
    public const string InventoryAccountingBasisKey = "InventoryAccountingBasis";
    public const string PerpetualInventoryAccountingBasis = "Perpetual";
    public const string LegacyClearanceModeKey = "LegacyStockClearanceMode";
    public const string SalePriceSourceKey = "PosSalePriceSource";
    public const string PosLotSelectionModeKey = "PosLotSelectionMode";

    private readonly ApplicationDbContext _dbContext;

    public InventoryCostingSettingsService(ApplicationDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task EnsureDefaultsAsync()
    {
        var setting = await _dbContext.AppSettings
            .FirstOrDefaultAsync(x => x.Key == InventoryCostingMethodKey);

        if (setting == null)
        {
            _dbContext.AppSettings.Add(new AppSetting
            {
                Key = InventoryCostingMethodKey,
                Value = InventoryCostingMethod.WeightedAverage.ToString(),
                Description = "Controls how future inventory issues are costed.",
                CreatedDate = DateTime.Now,
                UpdatedDate = DateTime.Now
            });
        }

        var accountingBasis = await _dbContext.AppSettings
            .FirstOrDefaultAsync(x => x.Key == InventoryAccountingBasisKey);

        if (accountingBasis == null)
        {
            _dbContext.AppSettings.Add(new AppSetting
            {
                Key = InventoryAccountingBasisKey,
                Value = PerpetualInventoryAccountingBasis,
                Description = "Inventory is accounted for using perpetual inventory: cost of goods sold and inventory are posted with each sale.",
                CreatedDate = DateTime.Now,
                UpdatedDate = DateTime.Now
            });
        }

        await _dbContext.SaveChangesAsync();
    }

    public async Task<string> GetAccountingBasisAsync()
    {
        await EnsureDefaultsAsync();

        return await _dbContext.AppSettings
            .Where(x => x.Key == InventoryAccountingBasisKey)
            .Select(x => x.Value)
            .FirstOrDefaultAsync() ?? PerpetualInventoryAccountingBasis;
    }

    private sealed record CostingMethodCacheEntry(InventoryCostingMethod Method, DateTime CachedAtUtc);
    private static readonly TimeSpan CostingMethodCacheLifetime = TimeSpan.FromSeconds(60);
    private static CostingMethodCacheEntry? _costingMethodCache;

    public async Task<InventoryCostingMethod> GetCurrentMethodAsync()
    {
        var cached = _costingMethodCache;
        if (cached != null && DateTime.UtcNow - cached.CachedAtUtc < CostingMethodCacheLifetime)
            return cached.Method;

        var value = await _dbContext.AppSettings
            .Where(x => x.Key == InventoryCostingMethodKey)
            .Select(x => x.Value)
            .FirstOrDefaultAsync();
        if (value == null)
            await EnsureDefaultsAsync(); // only when the setting is missing

        var method = Enum.TryParse<InventoryCostingMethod>(value, true, out var parsed) && Enum.IsDefined(parsed)
            ? parsed
            : InventoryCostingMethod.WeightedAverage;
        _costingMethodCache = new CostingMethodCacheEntry(method, DateTime.UtcNow);
        return method;
    }

    public async Task<Result<InventoryCostingMethod>> SetCurrentMethodAsync(InventoryCostingMethod method)
    {
        if (!Enum.IsDefined(method))
            return Result<InventoryCostingMethod>.Fail("The selected inventory costing method is not supported.");

        await EnsureDefaultsAsync();

        var setting = await _dbContext.AppSettings
            .FirstAsync(x => x.Key == InventoryCostingMethodKey);

        setting.Value = method.ToString();
        setting.UpdatedDate = DateTime.Now;

        await _dbContext.SaveChangesAsync();
        _costingMethodCache = new CostingMethodCacheEntry(method, DateTime.UtcNow);

        return Result<InventoryCostingMethod>.Ok(method, "Inventory costing method saved.");
    }

    private sealed record LegacyClearanceCacheEntry(bool Enabled, DateTime CachedAtUtc);
    private static readonly TimeSpan LegacyClearanceCacheLifetime = TimeSpan.FromSeconds(60);
    private static LegacyClearanceCacheEntry? _legacyClearanceCache;

    public async Task<bool> GetLegacyClearanceModeAsync()
    {
        var cached = _legacyClearanceCache;
        if (cached != null && DateTime.UtcNow - cached.CachedAtUtc < LegacyClearanceCacheLifetime)
            return cached.Enabled;

        var value = await _dbContext.AppSettings
            .Where(x => x.Key == LegacyClearanceModeKey)
            .Select(x => x.Value)
            .FirstOrDefaultAsync();
        if (value == null)
        {
            await EnsureLegacyClearanceDefaultAsync();
            value = bool.FalseString;
        }

        var enabled = bool.TryParse(value, out var parsed) && parsed;
        _legacyClearanceCache = new LegacyClearanceCacheEntry(enabled, DateTime.UtcNow);
        return enabled;
    }

    public async Task<Result<bool>> SetLegacyClearanceModeAsync(bool enabled)
    {
        await EnsureLegacyClearanceDefaultAsync();

        var setting = await _dbContext.AppSettings
            .FirstAsync(x => x.Key == LegacyClearanceModeKey);

        setting.Value = enabled.ToString();
        setting.UpdatedDate = DateTime.Now;
        await _dbContext.SaveChangesAsync();
        _legacyClearanceCache = new LegacyClearanceCacheEntry(enabled, DateTime.UtcNow);

        return Result<bool>.Ok(enabled, "Legacy stock clearance mode saved.");
    }

    /// <summary>Reads the sale price source and applies it to this running program.</summary>
    public async Task<SalePriceSource> GetSalePriceSourceAsync()
    {
        var value = await _dbContext.AppSettings
            .Where(x => x.Key == SalePriceSourceKey)
            .Select(x => x.Value)
            .FirstOrDefaultAsync();

        // No saved value means the behaviour before this setting: the lot price.
        var source = Enum.TryParse<SalePriceSource>(value, true, out var parsed) && Enum.IsDefined(parsed)
            ? parsed
            : SalePriceSource.StockLot;
        SalePricePolicy.Current = source;
        return source;
    }

    public async Task<Result<SalePriceSource>> SetSalePriceSourceAsync(SalePriceSource source)
    {
        if (!Enum.IsDefined(source))
            return Result<SalePriceSource>.Fail("The selected sale price source is not supported.");

        var setting = await _dbContext.AppSettings
            .FirstOrDefaultAsync(x => x.Key == SalePriceSourceKey);
        if (setting == null)
        {
            _dbContext.AppSettings.Add(new AppSetting
            {
                Key = SalePriceSourceKey,
                Value = source.ToString(),
                Description = "Where the POS takes the sale price from: the stock lot or the product card.",
                CreatedDate = DateTime.Now,
                UpdatedDate = DateTime.Now
            });
        }
        else
        {
            setting.Value = source.ToString();
            setting.UpdatedDate = DateTime.Now;
        }

        await _dbContext.SaveChangesAsync();
        SalePricePolicy.Current = source;

        return Result<SalePriceSource>.Ok(source, "Sale price source saved.");
    }

    /// <summary>Reads who chooses the lot in the POS and applies it to this running program.</summary>
    public async Task<PosLotSelectionMode> GetPosLotSelectionModeAsync()
    {
        var value = await _dbContext.AppSettings
            .Where(x => x.Key == PosLotSelectionModeKey)
            .Select(x => x.Value)
            .FirstOrDefaultAsync();

        var mode = ParsePosLotSelectionMode(value);
        PosLotSelectionPolicy.Current = mode;
        return mode;
    }

    public async Task<Result<PosLotSelectionMode>> SetPosLotSelectionModeAsync(PosLotSelectionMode mode)
    {
        if (!Enum.IsDefined(mode))
            return Result<PosLotSelectionMode>.Fail("The selected lot selection mode is not supported.");

        var setting = await _dbContext.AppSettings
            .FirstOrDefaultAsync(x => x.Key == PosLotSelectionModeKey);
        if (setting == null)
        {
            _dbContext.AppSettings.Add(new AppSetting
            {
                Key = PosLotSelectionModeKey,
                Value = mode.ToString(),
                Description = "Who chooses the stock lot in the POS: the cashier in the lot window, or the program automatically.",
                CreatedDate = DateTime.Now,
                UpdatedDate = DateTime.Now
            });
        }
        else
        {
            setting.Value = mode.ToString();
            setting.UpdatedDate = DateTime.Now;
        }

        await _dbContext.SaveChangesAsync();
        PosLotSelectionPolicy.Current = mode;

        return Result<PosLotSelectionMode>.Ok(mode, "Lot selection mode saved.");
    }

    /// <summary>One query for the POS: the sale price source and who chooses the lot.</summary>
    public async Task LoadPosPoliciesAsync()
    {
        var values = await _dbContext.AppSettings
            .Where(x => x.Key == SalePriceSourceKey || x.Key == PosLotSelectionModeKey)
            .Select(x => new { x.Key, x.Value })
            .ToListAsync();

        var priceSource = values.FirstOrDefault(x => x.Key == SalePriceSourceKey)?.Value;
        SalePricePolicy.Current = Enum.TryParse<SalePriceSource>(priceSource, true, out var parsedSource) && Enum.IsDefined(parsedSource)
            ? parsedSource
            : SalePriceSource.StockLot;
        PosLotSelectionPolicy.Current = ParsePosLotSelectionMode(
            values.FirstOrDefault(x => x.Key == PosLotSelectionModeKey)?.Value);
    }

    // No saved value means the behaviour before this setting: the cashier chooses.
    private static PosLotSelectionMode ParsePosLotSelectionMode(string? value) =>
        Enum.TryParse<PosLotSelectionMode>(value, true, out var parsed) && Enum.IsDefined(parsed)
            ? parsed
            : PosLotSelectionMode.AskCashier;

    private async Task EnsureLegacyClearanceDefaultAsync()
    {
        var setting = await _dbContext.AppSettings
            .FirstOrDefaultAsync(x => x.Key == LegacyClearanceModeKey);

        if (setting != null)
            return;

        _dbContext.AppSettings.Add(new AppSetting
        {
            Key = LegacyClearanceModeKey,
            Value = bool.FalseString,
            Description = "Temporarily allows legacy stock clearance sales from expired lots.",
            CreatedDate = DateTime.Now,
            UpdatedDate = DateTime.Now
        });

        await _dbContext.SaveChangesAsync();
    }
}
