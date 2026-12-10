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
}

public sealed class InventoryCostingSettingsService : IInventoryCostingSettingsService
{
    public const string InventoryCostingMethodKey = "InventoryCostingMethod";
    public const string InventoryAccountingBasisKey = "InventoryAccountingBasis";
    public const string PerpetualInventoryAccountingBasis = "Perpetual";
    public const string LegacyClearanceModeKey = "LegacyStockClearanceMode";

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

    public async Task<InventoryCostingMethod> GetCurrentMethodAsync()
    {
        await EnsureDefaultsAsync();

        var value = await _dbContext.AppSettings
            .Where(x => x.Key == InventoryCostingMethodKey)
            .Select(x => x.Value)
            .FirstOrDefaultAsync();

        return Enum.TryParse<InventoryCostingMethod>(value, true, out var method)
            && Enum.IsDefined(method)
            ? method
            : InventoryCostingMethod.WeightedAverage;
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

        return Result<InventoryCostingMethod>.Ok(method, "Inventory costing method saved.");
    }

    public async Task<bool> GetLegacyClearanceModeAsync()
    {
        await EnsureLegacyClearanceDefaultAsync();

        var value = await _dbContext.AppSettings
            .Where(x => x.Key == LegacyClearanceModeKey)
            .Select(x => x.Value)
            .FirstOrDefaultAsync();

        return bool.TryParse(value, out var enabled) && enabled;
    }

    public async Task<Result<bool>> SetLegacyClearanceModeAsync(bool enabled)
    {
        await EnsureLegacyClearanceDefaultAsync();

        var setting = await _dbContext.AppSettings
            .FirstAsync(x => x.Key == LegacyClearanceModeKey);

        setting.Value = enabled.ToString();
        setting.UpdatedDate = DateTime.Now;
        await _dbContext.SaveChangesAsync();

        return Result<bool>.Ok(enabled, "Legacy stock clearance mode saved.");
    }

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
