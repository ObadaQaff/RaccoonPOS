using Microsoft.EntityFrameworkCore;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Domain.Settings;

namespace RaccoonWarehouse.Application.Service.Settings
{
    public interface IBusinessProfileService
    {
        /// <summary>Reads the saved profile with one query into BusinessProfile. Missing rows mean Pharmacy.</summary>
        Task LoadAsync();

        Task SaveAsync(BusinessActivity activity, string? cashierTerm, string? purchaseForm);
    }

    public class BusinessProfileService : IBusinessProfileService
    {
        private readonly ApplicationDbContext _dbContext;

        public BusinessProfileService(ApplicationDbContext dbContext)
        {
            _dbContext = dbContext;
        }

        public async Task LoadAsync()
        {
            var rows = await _dbContext.AppSettings
                .AsNoTracking()
                .Where(x => x.Key == BusinessProfile.ActivityKey
                    || x.Key == BusinessProfile.CashierTermKey
                    || x.Key == BusinessProfile.PurchaseFormKey)
                .Select(x => new { x.Key, x.Value })
                .ToListAsync();

            var activityText = rows.FirstOrDefault(x => x.Key == BusinessProfile.ActivityKey)?.Value;
            var term = rows.FirstOrDefault(x => x.Key == BusinessProfile.CashierTermKey)?.Value;

            var activity = Enum.TryParse<BusinessActivity>(activityText, ignoreCase: true, out var parsed)
                           && Enum.IsDefined(parsed)
                ? parsed
                : BusinessActivity.Pharmacy;

            BusinessProfile.Load(activity, term);
            BusinessProfile.LoadPurchaseForm(rows.FirstOrDefault(x => x.Key == BusinessProfile.PurchaseFormKey)?.Value);
        }

        public async Task SaveAsync(BusinessActivity activity, string? cashierTerm, string? purchaseForm)
        {
            if (!BusinessProfile.IsValidCashierTerm(cashierTerm))
                throw new ArgumentException("The seller title must be one Arabic word of at most 20 letters.");

            await UpsertAsync(
                BusinessProfile.ActivityKey,
                activity.ToString(),
                "Business activity type: Pharmacy, Wholesale, Supermarket or DrugWarehouse.");
            await UpsertAsync(
                BusinessProfile.CashierTermKey,
                BusinessProfile.NormalizeCashierTerm(cashierTerm),
                "Custom word shown for the seller. Empty = the default of the activity.");

            var purchaseFormValue = BusinessProfile.TryParsePurchaseForm(purchaseForm, out var purchaseFormStyle)
                ? purchaseFormStyle.ToString()
                : string.Empty;
            await UpsertAsync(
                BusinessProfile.PurchaseFormKey,
                purchaseFormValue,
                "Purchase invoice form: Pharmacy or Wholesale. Empty = follow the business activity.");

            await _dbContext.SaveChangesAsync();
            BusinessProfile.Load(activity, cashierTerm);
            BusinessProfile.LoadPurchaseForm(purchaseFormValue);
        }

        private async Task UpsertAsync(string key, string value, string description)
        {
            var setting = await _dbContext.AppSettings.FirstOrDefaultAsync(x => x.Key == key);
            if (setting == null)
            {
                _dbContext.AppSettings.Add(new AppSetting
                {
                    Key = key,
                    Value = value,
                    Description = description,
                    CreatedDate = DateTime.Now,
                    UpdatedDate = DateTime.Now
                });
                return;
            }

            setting.Value = value;
            setting.UpdatedDate = DateTime.Now;
        }
    }
}
