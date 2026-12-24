using Microsoft.EntityFrameworkCore;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Domain.Announcements;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.Users;

namespace RaccoonWarehouse.Application.Service.Announcements
{
    public interface IAnnouncementService
    {
        /// <summary>Raised after an announcement is saved, deleted or read, so badges refresh.</summary>
        event EventHandler? Changed;

        /// <summary>Running announcements meant for the user, pinned first. Kept for 10 minutes unless refresh is true.</summary>
        Task<IReadOnlyList<AnnouncementItem>> GetForUserAsync(int userId, bool refresh = false, CancellationToken cancellationToken = default);
        Task<byte[]?> GetImageAsync(int announcementId, CancellationToken cancellationToken = default);
        /// <summary>The audio / video file. Large and slow: call it only when the user presses play.</summary>
        Task<byte[]?> GetMediaAsync(int announcementId, CancellationToken cancellationToken = default);
        /// <summary>Removes the audio / video files of announcements that ended more than MediaKeepDays ago.
        /// The text, the picture and the read records stay. Returns how many files were removed.</summary>
        Task<int> PurgeExpiredMediaAsync(CancellationToken cancellationToken = default);
        Task MarkReadAsync(int announcementId, int userId, string userName, CancellationToken cancellationToken = default);

        /// <summary>Every announcement that is not deleted, newest first (management screen).</summary>
        Task<IReadOnlyList<AnnouncementItem>> GetAllAsync(CancellationToken cancellationToken = default);
        Task<int> SaveAsync(AnnouncementEdit edit, int? userId, string userName, CancellationToken cancellationToken = default);
        Task DeleteAsync(int announcementId, CancellationToken cancellationToken = default);
        /// <summary>The staff the announcement is meant for, each with the time they read it (empty = not yet).</summary>
        Task<IReadOnlyList<AnnouncementAudienceUser>> GetAudienceAsync(int announcementId, CancellationToken cancellationToken = default);
        Task<AnnouncementOptions> GetOptionsAsync(CancellationToken cancellationToken = default);
    }

    public sealed class AnnouncementService(IDbContextFactory<ApplicationDbContext> contextFactory) : IAnnouncementService
    {
        public const int MaxImageBytes = 400 * 1024;
        public const int MaxAudioBytes = 2 * 1024 * 1024;
        public const int MaxVideoBytes = 25 * 1024 * 1024;
        public static readonly string[] AudioExtensions = { ".mp3", ".m4a", ".wav" };
        public static readonly string[] VideoExtensions = { ".mp4", ".mov" };
        /// <summary>A video file is heavy: its announcement must end, at most this many days after it starts.</summary>
        public const int MaxVideoDays = 30;
        /// <summary>The audio / video file is removed this many days after its announcement ended.</summary>
        public const int MediaKeepDays = 14;
        // A 10 MB file over the remote database needs far more than the usual 30 seconds.
        private const int MediaCommandSeconds = 300;
        private static readonly TimeSpan CacheLife = TimeSpan.FromMinutes(10);

        // One user is signed in at a time, so one cached list is enough.
        private readonly object _gate = new();
        private int _cachedUserId;
        private DateTime _cachedAt = DateTime.MinValue;
        private IReadOnlyList<AnnouncementItem> _cached = Array.Empty<AnnouncementItem>();
        private int _audienceUserId;
        private int? _branchId;
        private List<int> _groupIds = new();
        private bool _audienceLoaded;

        public event EventHandler? Changed;

        public async Task<IReadOnlyList<AnnouncementItem>> GetForUserAsync(int userId, bool refresh = false, CancellationToken cancellationToken = default)
        {
            var now = DateTime.Now;
            lock (_gate)
            {
                if (!refresh && _cachedUserId == userId && now - _cachedAt < CacheLife)
                    return _cached;
            }

            await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
            var (branchId, groupIds) = await LoadAudienceAsync(context, userId, cancellationToken);

            var items = await context.Announcements.AsNoTracking()
                .Where(a => !a.IsDeleted && a.StartDate <= now && (a.EndDate == null || a.EndDate >= now))
                .Where(a => a.Audience == AnnouncementAudience.Everyone
                    || (a.Audience == AnnouncementAudience.Branch && branchId != null && a.AudienceId == branchId)
                    || (a.Audience == AnnouncementAudience.PermissionGroup && a.AudienceId != null && groupIds.Contains(a.AudienceId.Value)))
                .OrderByDescending(a => a.IsPinned).ThenByDescending(a => a.StartDate)
                .Select(a => new AnnouncementItem
                {
                    Id = a.Id, Title = a.Title, Body = a.Body, Template = a.Template,
                    IsImportant = a.IsImportant, IsPinned = a.IsPinned, StartDate = a.StartDate, EndDate = a.EndDate,
                    Audience = a.Audience, AudienceId = a.AudienceId,
                    FeaturedEmployeeId = a.FeaturedEmployeeId, FeaturedName = a.FeaturedName,
                    HasImage = a.HasImage, ImageVersion = a.ImageVersion, CreatedByName = a.CreatedByName,
                    MediaKind = a.MediaKind, MediaVersion = a.MediaVersion, MediaExtension = a.MediaExtension,
                    MediaSeconds = a.MediaSeconds, MediaBytes = a.MediaBytes, MediaUrl = a.MediaUrl, MediaRotation = a.MediaRotation,
                    IsRead = context.AnnouncementReads.Any(r => r.AnnouncementId == a.Id && r.UserId == userId)
                })
                .ToListAsync(cancellationToken);

            lock (_gate)
            {
                _cachedUserId = userId;
                _cachedAt = now;
                _cached = items;
            }

            return items;
        }

        // The user's branch and permission groups do not change during a session, so they are read once.
        private async Task<(int? BranchId, List<int> GroupIds)> LoadAudienceAsync(ApplicationDbContext context, int userId, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                if (_audienceLoaded && _audienceUserId == userId)
                    return (_branchId, _groupIds);
            }

            var branchId = await context.Employees.AsNoTracking()
                .Where(e => e.UserId == userId)
                .Select(e => (int?)e.PrimaryBranchId)
                .FirstOrDefaultAsync(cancellationToken);
            var groupIds = await context.UserPermissionGroups.AsNoTracking()
                .Where(g => g.UserId == userId)
                .Select(g => g.PermissionGroupId)
                .ToListAsync(cancellationToken);

            lock (_gate)
            {
                _audienceUserId = userId;
                _branchId = branchId;
                _groupIds = groupIds;
                _audienceLoaded = true;
            }

            return (branchId, groupIds);
        }

        public async Task<byte[]?> GetImageAsync(int announcementId, CancellationToken cancellationToken = default)
        {
            await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
            return await context.AnnouncementImages.AsNoTracking()
                .Where(x => x.AnnouncementId == announcementId)
                .Select(x => x.Content)
                .FirstOrDefaultAsync(cancellationToken);
        }

        public async Task<byte[]?> GetMediaAsync(int announcementId, CancellationToken cancellationToken = default)
        {
            await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
            context.Database.SetCommandTimeout(MediaCommandSeconds);
            return await context.AnnouncementMedia.AsNoTracking()
                .Where(x => x.AnnouncementId == announcementId)
                .Select(x => x.Content)
                .FirstOrDefaultAsync(cancellationToken);
        }

        public async Task MarkReadAsync(int announcementId, int userId, string userName, CancellationToken cancellationToken = default)
        {
            await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
            if (!await context.AnnouncementReads.AnyAsync(r => r.AnnouncementId == announcementId && r.UserId == userId, cancellationToken))
            {
                context.AnnouncementReads.Add(new AnnouncementRead
                {
                    AnnouncementId = announcementId, UserId = userId, UserName = userName ?? string.Empty, ReadDate = DateTime.Now
                });
                try
                {
                    await context.SaveChangesAsync(cancellationToken);
                }
                catch (DbUpdateException)
                {
                    // The same user confirmed it from another window at the same moment; the row is already there.
                }
            }

            lock (_gate)
            {
                var item = _cachedUserId == userId ? _cached.FirstOrDefault(x => x.Id == announcementId) : null;
                if (item != null) item.IsRead = true;
            }

            Changed?.Invoke(this, EventArgs.Empty);
        }

        public async Task<IReadOnlyList<AnnouncementItem>> GetAllAsync(CancellationToken cancellationToken = default)
        {
            await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
            return await context.Announcements.AsNoTracking()
                .Where(a => !a.IsDeleted)
                .OrderByDescending(a => a.StartDate)
                .Select(a => new AnnouncementItem
                {
                    Id = a.Id, Title = a.Title, Body = a.Body, Template = a.Template,
                    IsImportant = a.IsImportant, IsPinned = a.IsPinned, StartDate = a.StartDate, EndDate = a.EndDate,
                    Audience = a.Audience, AudienceId = a.AudienceId,
                    FeaturedEmployeeId = a.FeaturedEmployeeId, FeaturedName = a.FeaturedName,
                    HasImage = a.HasImage, ImageVersion = a.ImageVersion, CreatedByName = a.CreatedByName,
                    MediaKind = a.MediaKind, MediaVersion = a.MediaVersion, MediaExtension = a.MediaExtension,
                    MediaSeconds = a.MediaSeconds, MediaBytes = a.MediaBytes, MediaUrl = a.MediaUrl, MediaRotation = a.MediaRotation,
                    ReadCount = context.AnnouncementReads.Count(r => r.AnnouncementId == a.Id)
                })
                .ToListAsync(cancellationToken);
        }

        public async Task<int> SaveAsync(AnnouncementEdit edit, int? userId, string userName, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(edit);
            if (string.IsNullOrWhiteSpace(edit.Title))
                throw new InvalidOperationException("عنوان الإعلان مطلوب.");
            if (edit.EndDate != null && edit.EndDate < edit.StartDate)
                throw new InvalidOperationException("تاريخ نهاية الإعلان قبل تاريخ بدايته.");
            if (edit.Audience != AnnouncementAudience.Everyone && edit.AudienceId == null)
                throw new InvalidOperationException("اختر الفرع أو المجموعة التي يظهر لها الإعلان.");
            if (edit.Image is { Length: > MaxImageBytes })
                throw new InvalidOperationException("حجم صورة الإعلان أكبر من المسموح.");

            var replaceMedia = edit.Media is { Length: > 0 };
            var mediaExtension = (edit.MediaExtension ?? string.Empty).Trim().ToLowerInvariant();
            if (replaceMedia)
            {
                if (edit.MediaKind == AnnouncementMediaKind.Audio)
                {
                    if (!AudioExtensions.Contains(mediaExtension))
                        throw new InvalidOperationException("صيغة الملف الصوتي غير مدعومة. استخدم mp3 أو m4a أو wav.");
                    if (edit.Media!.Length > MaxAudioBytes)
                        throw new InvalidOperationException("حجم الملف الصوتي أكبر من 2 ميجا.");
                }
                else if (edit.MediaKind == AnnouncementMediaKind.Video)
                {
                    if (!VideoExtensions.Contains(mediaExtension))
                        throw new InvalidOperationException("صيغة الفيديو غير مدعومة. استخدم mp4 أو mov.");
                    if (edit.Media!.Length > MaxVideoBytes)
                        throw new InvalidOperationException("حجم الفيديو أكبر من 25 ميجا. استخدم رابطاً للفيديو الطويل.");
                }
                else
                {
                    throw new InvalidOperationException("حدّد نوع المرفق: صوت أو فيديو.");
                }
            }

            var mediaUrl = string.IsNullOrWhiteSpace(edit.MediaUrl) ? null : edit.MediaUrl.Trim();
            if (mediaUrl != null
                && (mediaUrl.Length > 500
                    || !Uri.TryCreate(mediaUrl, UriKind.Absolute, out var parsedUrl)
                    || (parsedUrl.Scheme != Uri.UriSchemeHttp && parsedUrl.Scheme != Uri.UriSchemeHttps)))
                throw new InvalidOperationException("رابط الفيديو غير صحيح. يجب أن يبدأ بـ http أو https.");

            await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
            var now = DateTime.Now;
            Announcement row;
            if (edit.Id == 0)
            {
                row = new Announcement { CreatedDate = now, CreatedBy = userId, CreatedByName = userName ?? string.Empty };
                context.Announcements.Add(row);
            }
            else
            {
                row = await context.Announcements.FirstOrDefaultAsync(a => a.Id == edit.Id && !a.IsDeleted, cancellationToken)
                    ?? throw new InvalidOperationException("الإعلان غير موجود.");
            }

            row.Title = edit.Title.Trim();
            row.Body = string.IsNullOrWhiteSpace(edit.Body) ? null : edit.Body.Trim();
            row.Template = edit.Template;
            row.IsImportant = edit.IsImportant;
            row.IsPinned = edit.IsPinned;
            row.StartDate = edit.StartDate;
            row.EndDate = edit.EndDate;
            row.Audience = edit.Audience;
            row.AudienceId = edit.Audience == AnnouncementAudience.Everyone ? null : edit.AudienceId;
            row.FeaturedEmployeeId = edit.FeaturedEmployeeId;
            row.FeaturedName = string.IsNullOrWhiteSpace(edit.FeaturedName) ? null : edit.FeaturedName.Trim();
            row.UpdatedDate = now;
            row.MediaUrl = mediaUrl;
            if (edit.MediaRotation != null) row.MediaRotation = edit.MediaRotation.Value;
            if (replaceMedia || edit.RemoveMedia)
            {
                row.MediaKind = replaceMedia ? edit.MediaKind : AnnouncementMediaKind.None;
                row.MediaExtension = replaceMedia ? mediaExtension : null;
                row.MediaSeconds = replaceMedia ? edit.MediaSeconds : null;
                row.MediaBytes = replaceMedia ? edit.Media!.Length : 0;
                row.MediaVersion++;
            }

            // Checked on the row, so it also covers an older video kept while the dates are edited.
            if ((row.MediaKind == AnnouncementMediaKind.Video || AnnouncementMediaServer.IsHostedVideo(row.MediaUrl))
                && (row.EndDate == null || row.EndDate > row.StartDate.AddDays(MaxVideoDays + 1)))
                throw new InvalidOperationException(
                    $"الإعلان الذي فيه ملف فيديو يحتاج تاريخ نهاية خلال {MaxVideoDays} يوماً من بدايته، ليُمسح الملف بعدها ولا يملأ المساحة.");

            var replaceImage = edit.Image is { Length: > 0 };
            if (replaceImage || edit.RemoveImage)
            {
                row.HasImage = replaceImage;
                row.ImageVersion++;
            }

            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            await context.SaveChangesAsync(cancellationToken);

            if (replaceImage || edit.RemoveImage)
            {
                var image = await context.AnnouncementImages.FirstOrDefaultAsync(x => x.AnnouncementId == row.Id, cancellationToken);
                if (replaceImage)
                {
                    if (image == null)
                        context.AnnouncementImages.Add(new AnnouncementImage { AnnouncementId = row.Id, Content = edit.Image! });
                    else
                        image.Content = edit.Image!;
                }
                else if (image != null)
                {
                    context.AnnouncementImages.Remove(image);
                }

                await context.SaveChangesAsync(cancellationToken);
            }

            if (replaceMedia || edit.RemoveMedia)
            {
                if (replaceMedia)
                    context.Database.SetCommandTimeout(MediaCommandSeconds);
                var media = await context.AnnouncementMedia.FirstOrDefaultAsync(x => x.AnnouncementId == row.Id, cancellationToken);
                if (replaceMedia)
                {
                    if (media == null)
                        context.AnnouncementMedia.Add(new AnnouncementMedia { AnnouncementId = row.Id, Content = edit.Media! });
                    else
                        media.Content = edit.Media!;
                }
                else if (media != null)
                {
                    context.AnnouncementMedia.Remove(media);
                }

                await context.SaveChangesAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
            ClearCache();
            Changed?.Invoke(this, EventArgs.Empty);
            return row.Id;
        }

        // Hidden, not removed: the read records stay for the report.
        public async Task DeleteAsync(int announcementId, CancellationToken cancellationToken = default)
        {
            await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
            var row = await context.Announcements.FirstOrDefaultAsync(a => a.Id == announcementId, cancellationToken);
            if (row == null || row.IsDeleted)
                return;

            row.IsDeleted = true;
            row.UpdatedDate = DateTime.Now;
            // The file is the heavy part and nobody can open a deleted announcement: free the database space.
            row.MediaKind = AnnouncementMediaKind.None;
            row.MediaExtension = null;
            row.MediaSeconds = null;
            row.MediaBytes = 0;
            await context.SaveChangesAsync(cancellationToken);
            await context.AnnouncementMedia.Where(x => x.AnnouncementId == announcementId).ExecuteDeleteAsync(cancellationToken);
            ClearCache();
            Changed?.Invoke(this, EventArgs.Empty);
        }

        public async Task<int> PurgeExpiredMediaAsync(CancellationToken cancellationToken = default)
        {
            await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
            var limit = DateTime.Now.AddDays(-MediaKeepDays);
            var ids = await context.Announcements.AsNoTracking()
                .Where(a => a.MediaKind != AnnouncementMediaKind.None && a.EndDate != null && a.EndDate < limit)
                .Select(a => a.Id)
                .ToListAsync(cancellationToken);
            if (ids.Count == 0)
                return 0;

            await context.AnnouncementMedia.Where(m => ids.Contains(m.AnnouncementId)).ExecuteDeleteAsync(cancellationToken);
            await context.Announcements.Where(a => ids.Contains(a.Id)).ExecuteUpdateAsync(s => s
                .SetProperty(a => a.MediaKind, AnnouncementMediaKind.None)
                .SetProperty(a => a.MediaExtension, (string?)null)
                .SetProperty(a => a.MediaSeconds, (int?)null)
                .SetProperty(a => a.MediaBytes, 0)
                .SetProperty(a => a.MediaVersion, a => a.MediaVersion + 1), cancellationToken);
            ClearCache();
            return ids.Count;
        }

        // The roles that sign in to this application; customers, suppliers and delegates never see the board.
        private static readonly UserRole[] StaffRoles = { UserRole.Admin, UserRole.Casher, UserRole.Manager, UserRole.HR };

        public async Task<IReadOnlyList<AnnouncementAudienceUser>> GetAudienceAsync(int announcementId, CancellationToken cancellationToken = default)
        {
            await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
            var target = await context.Announcements.AsNoTracking()
                .Where(a => a.Id == announcementId)
                .Select(a => new { a.Audience, a.AudienceId })
                .FirstOrDefaultAsync(cancellationToken);
            if (target == null)
                return Array.Empty<AnnouncementAudienceUser>();

            var reads = await context.AnnouncementReads.AsNoTracking()
                .Where(r => r.AnnouncementId == announcementId)
                .Select(r => new { r.UserId, r.UserName, r.ReadDate })
                .ToListAsync(cancellationToken);

            var targetId = target.AudienceId;
            var users = context.Set<User>().AsNoTracking().Where(u => StaffRoles.Contains(u.Role));
            if (target.Audience == AnnouncementAudience.Branch)
                users = users.Where(u => context.Employees.Any(e => e.UserId == u.Id && e.PrimaryBranchId == targetId));
            else if (target.Audience == AnnouncementAudience.PermissionGroup)
                users = users.Where(u => context.UserPermissionGroups.Any(g => g.UserId == u.Id && g.PermissionGroupId == targetId));
            var audience = await users.Select(u => new { u.Id, u.Name }).ToListAsync(cancellationToken);

            var readByUser = reads.ToDictionary(r => r.UserId);
            var result = audience
                .Select(u => new AnnouncementAudienceUser(u.Id, u.Name, readByUser.TryGetValue(u.Id, out var read) ? read.ReadDate : null))
                .ToList();
            // Someone who read it and later left the audience (moved branch or group) still counts as a reader.
            var audienceIds = audience.Select(u => u.Id).ToHashSet();
            result.AddRange(reads.Where(r => !audienceIds.Contains(r.UserId))
                .Select(r => new AnnouncementAudienceUser(r.UserId, r.UserName, r.ReadDate)));
            return result;
        }

        public async Task<AnnouncementOptions> GetOptionsAsync(CancellationToken cancellationToken = default)
        {
            await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
            var branches = await context.Branches.AsNoTracking().Where(b => b.IsActive).OrderBy(b => b.Name)
                .Select(b => new AnnouncementOption(b.Id, b.Name)).ToListAsync(cancellationToken);
            var groups = await context.PermissionGroups.AsNoTracking().Where(g => g.IsActive).OrderBy(g => g.Name)
                .Select(g => new AnnouncementOption(g.Id, g.Name)).ToListAsync(cancellationToken);
            var employees = await context.Employees.AsNoTracking().Where(e => e.Status == EmployeeStatus.Active).OrderBy(e => e.FullName)
                .Select(e => new AnnouncementOption(e.Id, e.FullName)).ToListAsync(cancellationToken);
            return new AnnouncementOptions(branches, groups, employees);
        }

        private void ClearCache()
        {
            lock (_gate) _cachedAt = DateTime.MinValue;
        }
    }
}
