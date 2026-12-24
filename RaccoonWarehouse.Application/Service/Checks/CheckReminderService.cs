using System.Globalization;
using Microsoft.EntityFrameworkCore;
using RaccoonWarehouse.Application.Service.Settings;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Domain.Accounting.Enums;
using RaccoonWarehouse.Domain.Checks;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.Settings;

namespace RaccoonWarehouse.Application.Service.Checks
{
    public enum CheckDueGroup
    {
        None,
        Overdue,
        Today,
        Next7Days,
        Later,
        UnderCollection
    }

    /// <summary>Due-date rules shared by the checks screen and the reminders.</summary>
    public static class CheckReminderRules
    {
        /// <summary>Checks of returns and cancelled invoices are not collected or paid, so they are not followed up.</summary>
        public static bool IsFollowedUp(InvoiceType? invoiceType, InvoiceStatus? invoiceStatus)
            => invoiceType is not (InvoiceType.Return or InvoiceType.PurchaseReturn)
                && invoiceStatus != InvoiceStatus.Cancelled;

        public static CheckDueGroup GetDueGroup(CheckStatus status, DateTime dueDate, DateTime today)
        {
            if (status is CheckStatus.Cleared or CheckStatus.Bounced or CheckStatus.Cancelled)
                return CheckDueGroup.None;
            if (status == CheckStatus.Deposited)
                return CheckDueGroup.UnderCollection;

            var days = (dueDate.Date - today.Date).Days;
            if (days < 0) return CheckDueGroup.Overdue;
            if (days == 0) return CheckDueGroup.Today;
            return days <= 7 ? CheckDueGroup.Next7Days : CheckDueGroup.Later;
        }
    }

    /// <summary>Reminder settings (accounting settings screen). ShowAt null = right after sign-in.</summary>
    public sealed record CheckReminderSettings(
        bool Enabled = true,
        int IssuedDays = 3,
        int ReceivedDays = 1,
        int LateDepositDays = 5,
        TimeSpan? ShowAt = null);

    public sealed record CheckReminderTotal(int Count, decimal Amount);

    public sealed class CheckReminderSummary
    {
        public CheckReminderSettings Settings { get; init; } = new();
        public IReadOnlyList<int> CheckIds { get; init; } = Array.Empty<int>();
        public CheckReminderTotal IssuedOverdue { get; init; } = new(0, 0m);
        public CheckReminderTotal IssuedToday { get; init; } = new(0, 0m);
        public CheckReminderTotal IssuedSoon { get; init; } = new(0, 0m);
        public CheckReminderTotal ReceivedOverdue { get; init; } = new(0, 0m);
        public CheckReminderTotal ReceivedToday { get; init; } = new(0, 0m);
        public CheckReminderTotal ReceivedSoon { get; init; } = new(0, 0m);
        public CheckReminderTotal LateDeposits { get; init; } = new(0, 0m);
    }

    public interface ICheckReminderService
    {
        event EventHandler? SettingsChanged;
        Task<CheckReminderSettings> GetSettingsAsync(CancellationToken cancellationToken = default);
        Task SaveSettingsAsync(CheckReminderSettings settings, CancellationToken cancellationToken = default);

        /// <summary>Empty when reminders or the accounting module are turned off.</summary>
        Task<CheckReminderSummary> GetSummaryAsync(DateTime today, CancellationToken cancellationToken = default);
    }

    /// <summary>Finds the checks that need attention today (read-only) and keeps the reminder settings in AppSettings.</summary>
    public sealed class CheckReminderService(IDbContextFactory<ApplicationDbContext> contextFactory) : ICheckReminderService
    {
        private const string EnabledKey = "Checks.Reminder.Enabled";
        private const string IssuedDaysKey = "Checks.Reminder.IssuedDays";
        private const string ReceivedDaysKey = "Checks.Reminder.ReceivedDays";
        private const string LateDepositDaysKey = "Checks.Reminder.LateDepositDays";
        private const string ShowAtKey = "Checks.Reminder.ShowAt";
        private const string TimeFormat = @"hh\:mm";

        public event EventHandler? SettingsChanged;

        public async Task<CheckReminderSettings> GetSettingsAsync(CancellationToken cancellationToken = default)
        {
            await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
            return (await LoadSettingsAsync(context, cancellationToken)).Settings;
        }

        public async Task SaveSettingsAsync(CheckReminderSettings settings, CancellationToken cancellationToken = default)
        {
            var values = new Dictionary<string, string>
            {
                [EnabledKey] = settings.Enabled.ToString(),
                [IssuedDaysKey] = settings.IssuedDays.ToString(CultureInfo.InvariantCulture),
                [ReceivedDaysKey] = settings.ReceivedDays.ToString(CultureInfo.InvariantCulture),
                [LateDepositDaysKey] = settings.LateDepositDays.ToString(CultureInfo.InvariantCulture),
                [ShowAtKey] = settings.ShowAt?.ToString(TimeFormat, CultureInfo.InvariantCulture) ?? string.Empty
            };

            await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
            var keys = values.Keys.ToList();
            var existing = await context.AppSettings.Where(x => keys.Contains(x.Key)).ToListAsync(cancellationToken);
            foreach (var (key, value) in values)
            {
                var row = existing.FirstOrDefault(x => x.Key == key);
                if (row == null)
                {
                    row = new AppSetting { Key = key, Description = "Check due-date reminders.", CreatedDate = DateTime.Now };
                    context.AppSettings.Add(row);
                }

                row.Value = value;
                row.UpdatedDate = DateTime.Now;
            }

            await context.SaveChangesAsync(cancellationToken);
            SettingsChanged?.Invoke(this, EventArgs.Empty);
        }

        // One query: the reminder settings and the accounting on/off switch. Missing or invalid values use the defaults.
        private static async Task<(CheckReminderSettings Settings, bool AccountingEnabled)> LoadSettingsAsync(
            ApplicationDbContext context, CancellationToken cancellationToken)
        {
            var keys = new List<string>
            {
                EnabledKey, IssuedDaysKey, ReceivedDaysKey, LateDepositDaysKey, ShowAtKey,
                AccountingFeatureService.EnableAccountingSystemKey
            };
            var values = await context.AppSettings.AsNoTracking()
                .Where(x => keys.Contains(x.Key))
                .ToDictionaryAsync(x => x.Key, x => x.Value, cancellationToken);

            var defaults = new CheckReminderSettings();
            int Days(string key, int fallback)
                => int.TryParse(values.GetValueOrDefault(key), NumberStyles.None, CultureInfo.InvariantCulture, out var days) && days <= 365
                    ? days
                    : fallback;

            var settings = new CheckReminderSettings(
                !bool.TryParse(values.GetValueOrDefault(EnabledKey), out var enabled) || enabled,
                Days(IssuedDaysKey, defaults.IssuedDays),
                Days(ReceivedDaysKey, defaults.ReceivedDays),
                Days(LateDepositDaysKey, defaults.LateDepositDays),
                TimeSpan.TryParseExact(values.GetValueOrDefault(ShowAtKey), TimeFormat, CultureInfo.InvariantCulture, out var showAt)
                    ? showAt
                    : null);

            return (settings, bool.TryParse(values.GetValueOrDefault(AccountingFeatureService.EnableAccountingSystemKey), out var on) && on);
        }

        public async Task<CheckReminderSummary> GetSummaryAsync(DateTime today, CancellationToken cancellationToken = default)
        {
            today = today.Date;
            await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
            var (settings, accountingEnabled) = await LoadSettingsAsync(context, cancellationToken);
            if (!settings.Enabled || !accountingEnabled)
                return new CheckReminderSummary { Settings = settings };

            var until = today.AddDays(Math.Max(settings.IssuedDays, settings.ReceivedDays) + 1);
            var depositReference = $"Check.{CheckStatus.Deposited}";
            var rows = await context.Set<Check>()
                .AsNoTracking()
                .Where(x => x.Status != CheckStatus.Cleared
                    && x.Status != CheckStatus.Bounced
                    && x.Status != CheckStatus.Cancelled
                    && (x.Status == CheckStatus.Deposited || x.DueDate < until))
                .Select(x => new
                {
                    x.Id,
                    x.Status,
                    x.DueDate,
                    x.Amount,
                    x.UpdatedDate,
                    x.OpeningDirection,
                    InvoiceType = x.Invoice == null ? (InvoiceType?)null : x.Invoice.InvoiceType,
                    InvoiceStatus = x.Invoice == null ? null : x.Invoice.Status,
                    VoucherType = x.Voucher == null ? (VoucherType?)null : x.Voucher.VoucherType,
                    StockType = x.StockDocument == null ? (StockVoucherType?)null : x.StockDocument.Type,
                    DepositDate = context.JournalEntries
                        .Where(e => e.ReferenceType == depositReference
                            && e.ReferenceId == x.Id
                            && e.Status != JournalEntryStatus.Reversed)
                        .Max(e => (DateTime?)e.EntryDate)
                })
                .ToListAsync(cancellationToken);

            var due = rows
                .Where(x => CheckReminderRules.IsFollowedUp(x.InvoiceType, x.InvoiceStatus))
                .Select(x => new
                {
                    x.Id,
                    x.Amount,
                    IsIssued = CheckWorkflow.IsIssued(x.OpeningDirection, x.InvoiceType, x.VoucherType, x.StockType),
                    Group = CheckReminderRules.GetDueGroup(x.Status, x.DueDate, today),
                    Days = (x.DueDate.Date - today).Days,
                    DepositAge = (today - (x.DepositDate ?? x.UpdatedDate).Date).Days
                })
                .Where(x => x.Group switch
                {
                    CheckDueGroup.UnderCollection => x.DepositAge >= settings.LateDepositDays,
                    CheckDueGroup.Overdue or CheckDueGroup.Today => true,
                    _ => x.Days <= (x.IsIssued ? settings.IssuedDays : settings.ReceivedDays)
                })
                .ToList();

            CheckReminderTotal Total(bool issued, params CheckDueGroup[] groups)
            {
                var matches = due.Where(x => x.IsIssued == issued && groups.Contains(x.Group)).ToList();
                return new CheckReminderTotal(matches.Count, matches.Sum(x => x.Amount));
            }

            return new CheckReminderSummary
            {
                Settings = settings,
                CheckIds = due.Select(x => x.Id).ToList(),
                IssuedOverdue = Total(true, CheckDueGroup.Overdue),
                IssuedToday = Total(true, CheckDueGroup.Today),
                IssuedSoon = Total(true, CheckDueGroup.Next7Days, CheckDueGroup.Later),
                ReceivedOverdue = Total(false, CheckDueGroup.Overdue),
                ReceivedToday = Total(false, CheckDueGroup.Today),
                ReceivedSoon = Total(false, CheckDueGroup.Next7Days, CheckDueGroup.Later),
                LateDeposits = Total(false, CheckDueGroup.UnderCollection)
            };
        }
    }
}
