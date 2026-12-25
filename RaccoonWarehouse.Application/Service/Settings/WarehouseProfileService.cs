using Microsoft.EntityFrameworkCore;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.Settings;
using RaccoonWarehouse.Domain.Warehouses;

namespace RaccoonWarehouse.Application.Service.Settings
{
    public sealed record WarehouseChoice(int Id, string Name);

    public interface IWarehouseProfileService
    {
        /// <summary>Reads the switch and resolves this computer's warehouse into WarehouseProfile.</summary>
        Task LoadAsync(int? deviceWarehouseId);

        /// <summary>Active warehouses that are not a sales rep's van, oldest first.</summary>
        Task<List<WarehouseChoice>> GetSelectableWarehousesAsync();

        Task SaveAsync(bool multiWarehouse, int? deviceWarehouseId);
    }

    public class WarehouseProfileService : IWarehouseProfileService
    {
        private readonly ApplicationDbContext _dbContext;

        public WarehouseProfileService(ApplicationDbContext dbContext)
        {
            _dbContext = dbContext;
        }

        public async Task LoadAsync(int? deviceWarehouseId)
        {
            var saved = await _dbContext.AppSettings
                .AsNoTracking()
                .Where(x => x.Key == WarehouseProfile.MultiWarehouseKey)
                .Select(x => x.Value)
                .FirstOrDefaultAsync();
            var multiWarehouse = string.Equals(saved?.Trim(), "true", StringComparison.OrdinalIgnoreCase);

            var warehouses = await GetSelectableWarehousesAsync();
            var current = multiWarehouse && deviceWarehouseId.HasValue
                ? warehouses.FirstOrDefault(x => x.Id == deviceWarehouseId.Value)
                : null;
            current ??= warehouses.FirstOrDefault();

            WarehouseProfile.Load(multiWarehouse, current?.Id, current?.Name);
        }

        public async Task<List<WarehouseChoice>> GetSelectableWarehousesAsync()
        {
            var warehouses = await _dbContext.Set<Warehouse>()
                .AsNoTracking()
                .Where(x => x.Status == WarehouseStatus.active)
                .OrderBy(x => x.Id)
                .Select(x => new WarehouseChoice(x.Id, x.Name))
                .ToListAsync();

            HashSet<int> vanIds;
            try
            {
                vanIds = (await _dbContext.Set<RaccoonWarehouse.Domain.Delegates.Delegate>()
                        .IgnoreQueryFilters()
                        .AsNoTracking()
                        .Where(x => x.VanWarehouseId != null)
                        .Select(x => x.VanWarehouseId!.Value)
                        .ToListAsync())
                    .ToHashSet();
            }
            catch (Exception)
            {
                // A database without the sales reps tables has no vans.
                vanIds = new HashSet<int>();
            }

            return warehouses.Where(x => !vanIds.Contains(x.Id)).ToList();
        }

        public async Task SaveAsync(bool multiWarehouse, int? deviceWarehouseId)
        {
            var value = multiWarehouse ? "true" : "false";
            var setting = await _dbContext.AppSettings.FirstOrDefaultAsync(x => x.Key == WarehouseProfile.MultiWarehouseKey);
            if (setting == null)
            {
                _dbContext.AppSettings.Add(new AppSetting
                {
                    Key = WarehouseProfile.MultiWarehouseKey,
                    Value = value,
                    Description = "true = the business works with more than one warehouse; warehouse fields are shown.",
                    CreatedDate = DateTime.Now,
                    UpdatedDate = DateTime.Now
                });
            }
            else
            {
                setting.Value = value;
                setting.UpdatedDate = DateTime.Now;
            }

            await _dbContext.SaveChangesAsync();
            await LoadAsync(deviceWarehouseId);
        }
    }
}
