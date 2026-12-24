using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Domain.Settings;

namespace RaccoonWarehouse.Application.Service.Announcements
{
    public sealed record AnnouncementMediaServerSettings(string Url, string Key)
    {
        public bool IsSet => Url.Length > 0 && Key.Length > 0;
    }

    public sealed record AnnouncementMediaUsage(int Files, long Bytes, long MaxFileBytes, long MaxTotalBytes);

    /// <summary>Keeps announcement videos on the dashboard server; the announcement stores only the link.</summary>
    public interface IAnnouncementMediaServer
    {
        Task<AnnouncementMediaServerSettings> GetSettingsAsync(bool refresh = false, CancellationToken cancellationToken = default);
        Task SaveSettingsAsync(string url, string key, CancellationToken cancellationToken = default);
        /// <summary>Asks the server with the given settings (or the saved ones). Throws with a readable message when refused.</summary>
        Task<AnnouncementMediaUsage> GetUsageAsync(AnnouncementMediaServerSettings? settings = null, CancellationToken cancellationToken = default);
        /// <summary>Uploads the file in parts and returns its public link. Progress is 0 to 100.</summary>
        Task<string> UploadAsync(string path, IProgress<double>? progress = null, CancellationToken cancellationToken = default);
        /// <summary>Removes a video this server keeps. Never throws: the server also cleans up by itself.</summary>
        Task DeleteAsync(string? link);
    }

    public sealed partial class AnnouncementMediaServer(IDbContextFactory<ApplicationDbContext> contextFactory) : IAnnouncementMediaServer
    {
        public const string UrlKey = "Announcements.MediaServerUrl";
        public const string KeyKey = "Announcements.MediaServerKey";
        public const long MaxBytes = 100L * 1024 * 1024;
        // Small parts: shared hosting refuses large requests, and the progress moves smoothly.
        private const int PartBytes = 4 * 1024 * 1024;
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(5) };
        private AnnouncementMediaServerSettings? _settings;

        [GeneratedRegex(@"/media/announcements/[0-9a-f]{32}\.(mp4|mov)$")]
        private static partial Regex HostedPath();

        /// <summary>True when the link is a video kept on the dashboard server.</summary>
        public static bool IsHostedVideo(string? link)
            => Uri.TryCreate(link, UriKind.Absolute, out var uri) && HostedPath().IsMatch(uri.AbsolutePath);

        private sealed record StartReply(string Name, string Url);
        private sealed record LengthReply(long Length);

        public async Task<AnnouncementMediaServerSettings> GetSettingsAsync(bool refresh = false, CancellationToken cancellationToken = default)
        {
            if (!refresh && _settings != null) return _settings;
            await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
            var rows = await context.AppSettings.AsNoTracking()
                .Where(x => x.Key == UrlKey || x.Key == KeyKey)
                .ToDictionaryAsync(x => x.Key, x => x.Value ?? string.Empty, cancellationToken);
            return _settings = new AnnouncementMediaServerSettings(
                rows.GetValueOrDefault(UrlKey, string.Empty), rows.GetValueOrDefault(KeyKey, string.Empty));
        }

        public async Task SaveSettingsAsync(string url, string key, CancellationToken cancellationToken = default)
        {
            await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
            foreach (var (name, value) in new[] { (UrlKey, Clean(url)), (KeyKey, (key ?? string.Empty).Trim()) })
            {
                var row = await context.AppSettings.FirstOrDefaultAsync(x => x.Key == name, cancellationToken);
                if (row == null)
                    context.AppSettings.Add(row = new AppSetting { Key = name, CreatedDate = DateTime.Now, Description = "Announcement videos on the dashboard server." });
                row.Value = value;
                row.UpdatedDate = DateTime.Now;
            }

            await context.SaveChangesAsync(cancellationToken);
            _settings = null;
        }

        private static string Clean(string? url) => (url ?? string.Empty).Trim().TrimEnd('/');

        public async Task<AnnouncementMediaUsage> GetUsageAsync(AnnouncementMediaServerSettings? settings = null, CancellationToken cancellationToken = default)
        {
            var server = settings == null ? await GetSettingsAsync(cancellationToken: cancellationToken) : settings with { Url = Clean(settings.Url) };
            using var reply = await Http.SendAsync(Request(HttpMethod.Get, server, "/usage"), cancellationToken);
            Ensure(reply);
            return await reply.Content.ReadFromJsonAsync<AnnouncementMediaUsage>(cancellationToken)
                ?? throw new InvalidOperationException("رد الداشبورد غير مفهوم.");
        }

        public async Task<string> UploadAsync(string path, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
        {
            var server = await GetSettingsAsync(cancellationToken: cancellationToken);
            await using var file = File.OpenRead(path);
            if (file.Length > MaxBytes)
                throw new InvalidOperationException("حجم الفيديو أكبر من 100 ميجا.");

            using var started = await Http.SendAsync(
                Request(HttpMethod.Post, server, "?extension=" + Path.GetExtension(path).ToLowerInvariant()), cancellationToken);
            Ensure(started);
            var start = await started.Content.ReadFromJsonAsync<StartReply>(cancellationToken)
                ?? throw new InvalidOperationException("رد الداشبورد غير مفهوم.");
            try
            {
                var buffer = new byte[PartBytes];
                long offset = 0;
                var conflicts = 0;
                while (offset < file.Length)
                {
                    file.Position = offset;
                    var read = await file.ReadAsync(buffer, cancellationToken);
                    var request = Request(HttpMethod.Put, server, "/" + start.Name + "?offset=" + offset);
                    request.Content = new ByteArrayContent(buffer, 0, read);
                    using var reply = await Http.SendAsync(request, cancellationToken);
                    // The server already has a different length (a part arrived but its answer was lost): continue from there.
                    if (reply.StatusCode == HttpStatusCode.Conflict && ++conflicts <= 3)
                    {
                        offset = (await reply.Content.ReadFromJsonAsync<LengthReply>(cancellationToken))?.Length ?? 0;
                        continue;
                    }

                    Ensure(reply);
                    offset += read;
                    progress?.Report(offset * 100.0 / file.Length);
                }

                using var done = await Http.SendAsync(Request(HttpMethod.Post, server, "/" + start.Name + "/complete"), cancellationToken);
                if (done.StatusCode == HttpStatusCode.BadRequest)
                    throw new InvalidOperationException("الداشبورد رفض الملف: ليس فيديو mp4 أو mov صالحاً.");
                Ensure(done);
                return start.Url;
            }
            catch
            {
                await DeleteAsync(start.Url);
                throw;
            }
        }

        public async Task DeleteAsync(string? link)
        {
            try
            {
                if (!IsHostedVideo(link)) return;
                var server = await GetSettingsAsync();
                // Only a file of the server this program is linked to.
                if (!server.IsSet || !link!.StartsWith(server.Url + "/", StringComparison.OrdinalIgnoreCase)) return;
                using var reply = await Http.SendAsync(Request(HttpMethod.Delete, server, "/" + link[(link.LastIndexOf('/') + 1)..]));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceWarning($"Announcement video was not removed from the server: {ex.Message}");
            }
        }

        private static HttpRequestMessage Request(HttpMethod method, AnnouncementMediaServerSettings server, string path)
        {
            if (!server.IsSet || !Uri.TryCreate(server.Url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
                throw new InvalidOperationException("اضبط عنوان الداشبورد (يبدأ بـ https) والمفتاح من «تخزين الفيديو» في إدارة الإعلانات.");
            var request = new HttpRequestMessage(method, server.Url + "/api/announcements/media" + path);
            request.Headers.Add("X-API-Key", server.Key);
            return request;
        }

        private static void Ensure(HttpResponseMessage reply)
        {
            if (reply.IsSuccessStatusCode) return;
            throw new InvalidOperationException(reply.StatusCode switch
            {
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
                    => "الداشبورد رفض المفتاح. تأكد أنه فعّال وأن خانة فيديو الإعلانات مفعّلة عليه.",
                HttpStatusCode.RequestEntityTooLarge => "الفيديو أكبر من المسموح، أو امتلأت مساحة الفيديو على الداشبورد.",
                HttpStatusCode.NotFound => "عنوان الداشبورد غير صحيح، أو الداشبورد لم يُحدَّث بعد.",
                _ => $"الداشبورد لم يقبل الطلب ({(int)reply.StatusCode})."
            });
        }
    }
}
