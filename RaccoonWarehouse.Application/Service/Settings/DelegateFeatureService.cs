using Microsoft.EntityFrameworkCore;
using RaccoonWarehouse.Core.Common;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Domain.Delegates.DTOs;
using RaccoonWarehouse.Domain.Settings;
using System.Globalization;

namespace RaccoonWarehouse.Application.Service.Settings
{
    public interface IDelegateFeatureService
    {
        Task<bool> IsEnabledAsync();
        Task<Result<bool>> SetEnabledAsync(bool enabled);
        Task EnsureDefaultsAsync();
        Task<DelegateSystemSettings> GetSettingsAsync();
        Task<Result<bool>> SaveSettingsAsync(DelegateSystemSettings settings);
    }

    public class DelegateFeatureService : IDelegateFeatureService
    {
        public const string EnableDelegateSystemKey = "EnableDelegateSystem";
        public const string AllowPreSaleKey = "Delegates.AllowPreSale";
        public const string AllowVanSaleKey = "Delegates.AllowVanSale";
        public const string OrderApprovalModeKey = "Delegates.OrderApprovalMode";
        public const string DefaultMaxDiscountKey = "Delegates.DefaultMaxDiscountPercent";
        public const string DefaultCustodyLimitKey = "Delegates.DefaultCashCustodyLimit";

        private readonly ApplicationDbContext _dbContext;

        public DelegateFeatureService(ApplicationDbContext dbContext)
        {
            _dbContext = dbContext;
        }

        public async Task EnsureDefaultsAsync()
        {
            var setting = await _dbContext.AppSettings
                .FirstOrDefaultAsync(x => x.Key == EnableDelegateSystemKey);

            if (setting != null)
                return;

            _dbContext.AppSettings.Add(new AppSetting
            {
                Key = EnableDelegateSystemKey,
                Value = bool.FalseString,
                Description = "Enable or disable the delegate business module.",
                CreatedDate = DateTime.Now,
                UpdatedDate = DateTime.Now
            });

            await _dbContext.SaveChangesAsync();
        }

        public async Task<bool> IsEnabledAsync()
        {
            await EnsureDefaultsAsync();

            var value = await _dbContext.AppSettings
                .Where(x => x.Key == EnableDelegateSystemKey)
                .Select(x => x.Value)
                .FirstOrDefaultAsync();

            return bool.TryParse(value, out var enabled) && enabled;
        }

        public async Task<Result<bool>> SetEnabledAsync(bool enabled)
        {
            await EnsureDefaultsAsync();

            var setting = await _dbContext.AppSettings
                .FirstAsync(x => x.Key == EnableDelegateSystemKey);

            setting.Value = enabled.ToString();
            setting.UpdatedDate = DateTime.Now;

            await _dbContext.SaveChangesAsync();
            return Result<bool>.Ok(enabled, enabled ? "Delegate system enabled." : "Delegate system disabled.");
        }

        public async Task<DelegateSystemSettings> GetSettingsAsync()
        {
            await EnsureDefaultsAsync();
            var keys = new[] { EnableDelegateSystemKey, AllowPreSaleKey, AllowVanSaleKey, OrderApprovalModeKey, DefaultMaxDiscountKey, DefaultCustodyLimitKey };
            var map = await _dbContext.AppSettings.AsNoTracking()
                .Where(x => keys.Contains(x.Key))
                .ToDictionaryAsync(x => x.Key, x => x.Value);

            bool B(string k, bool d) => map.TryGetValue(k, out var v) && bool.TryParse(v, out var b) ? b : d;
            decimal D(string k) => map.TryGetValue(k, out var v) && decimal.TryParse(v, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : 0m;
            var mode = map.TryGetValue(OrderApprovalModeKey, out var m) && int.TryParse(m, out var i) && Enum.IsDefined(typeof(DelegateOrderApprovalMode), i)
                ? (DelegateOrderApprovalMode)i
                : DelegateOrderApprovalMode.Manual;

            return new DelegateSystemSettings
            {
                Enabled = B(EnableDelegateSystemKey, false),
                AllowPreSale = B(AllowPreSaleKey, true),
                AllowVanSale = B(AllowVanSaleKey, true),
                OrderApprovalMode = mode,
                DefaultMaxDiscountPercent = D(DefaultMaxDiscountKey),
                DefaultCashCustodyLimit = D(DefaultCustodyLimitKey)
            };
        }

        public async Task<Result<bool>> SaveSettingsAsync(DelegateSystemSettings s)
        {
            if (s.DefaultMaxDiscountPercent is < 0 or > 100)
                return Result<bool>.Fail("نسبة الخصم الافتراضية يجب أن تكون بين 0 و 100.");
            if (s.DefaultCashCustodyLimit < 0)
                return Result<bool>.Fail("سقف العهدة الافتراضي لا يمكن أن يكون سالباً.");
            if (!s.AllowPreSale && !s.AllowVanSale)
                return Result<bool>.Fail("فعّل نوع بيع واحد على الأقل.");

            await EnsureDefaultsAsync();
            await UpsertAsync(EnableDelegateSystemKey, s.Enabled.ToString());
            await UpsertAsync(AllowPreSaleKey, s.AllowPreSale.ToString());
            await UpsertAsync(AllowVanSaleKey, s.AllowVanSale.ToString());
            await UpsertAsync(OrderApprovalModeKey, ((int)s.OrderApprovalMode).ToString(CultureInfo.InvariantCulture));
            await UpsertAsync(DefaultMaxDiscountKey, s.DefaultMaxDiscountPercent.ToString(CultureInfo.InvariantCulture));
            await UpsertAsync(DefaultCustodyLimitKey, s.DefaultCashCustodyLimit.ToString(CultureInfo.InvariantCulture));
            await _dbContext.SaveChangesAsync();
            return Result<bool>.Ok(true, "تم حفظ إعدادات نظام المندوبين.");
        }

        private async Task UpsertAsync(string key, string value)
        {
            var row = await _dbContext.AppSettings.FirstOrDefaultAsync(x => x.Key == key);
            if (row == null)
            {
                _dbContext.AppSettings.Add(new AppSetting { Key = key, Value = value, CreatedDate = DateTime.Now, UpdatedDate = DateTime.Now });
                return;
            }

            row.Value = value;
            row.UpdatedDate = DateTime.Now;
        }
    }
}
