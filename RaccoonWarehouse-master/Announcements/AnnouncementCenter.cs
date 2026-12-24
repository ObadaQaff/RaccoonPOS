using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using RaccoonWarehouse.Application.Service.Announcements;
using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Core.Permissions;
using RaccoonWarehouse.Domain.Announcements;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Helpers.Localization;

namespace RaccoonWarehouse.Announcements;

/// <summary>Shared by the strip on the work pages and the announcements window:
/// the user's list, the unread count, the refresh every 10 minutes, and opening the board.</summary>
public static class AnnouncementCenter
{
    private static readonly TimeSpan RefreshEvery = TimeSpan.FromMinutes(10);
    private static DispatcherTimer? _timer;
    private static AnnouncementsWindow? _board;

    public static IReadOnlyList<AnnouncementItem> Items { get; private set; } = Array.Empty<AnnouncementItem>();
    public static int Unread => Items.Count(x => !x.IsRead);

    /// <summary>Raised after every refresh, so the strip redraws.</summary>
    public static event EventHandler? Refreshed;

    private static IServiceProvider Services => ((App)System.Windows.Application.Current).ServiceProvider;

    public static void Start()
    {
        if (_timer != null) return;
        _timer = new DispatcherTimer { Interval = RefreshEvery };
        _timer.Tick += async (_, _) => await RefreshAsync(force: true);
        Services.GetRequiredService<IAnnouncementService>().Changed += (_, _) =>
            System.Windows.Application.Current.Dispatcher.InvokeAsync(() => RefreshAsync());
        _timer.Start();
        _ = CleanUpAsync();
    }

    // Once per run, in the background: old files leave the database, and this computer drops the copies
    // of announcements the user no longer sees. Never interrupts the work.
    private static async Task CleanUpAsync()
    {
        try
        {
            await Services.GetRequiredService<IAnnouncementService>().PurgeExpiredMediaAsync();

            if (Services.GetRequiredService<IUserSession>().CurrentUserId == null) return;
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "RaccoonWarehouse", "announcements");
            if (!Directory.Exists(folder)) return;
            var items = await RefreshAsync();
            var keep = items.Select(x => x.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToHashSet();
            // Copies of dashboard videos are saved as "v-{file name}".
            var links = items.Where(x => AnnouncementMediaServer.IsHostedVideo(x.MediaUrl))
                .Select(x => "v-" + x.MediaUrl![(x.MediaUrl!.LastIndexOf('/') + 1)..]).ToHashSet();
            foreach (var file in Directory.GetFiles(folder))
            {
                // Saved as "{announcement id}-{version}.img" or "{announcement id}-m{version}.mp4".
                if (keep.Contains(Path.GetFileName(file).Split('-')[0]) || links.Contains(Path.GetFileName(file))) continue;
                try { File.Delete(file); }
                catch (Exception) { /* open in a player; it goes next time */ }
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceWarning($"Announcements clean-up failed: {ex.Message}");
        }
    }

    /// <summary>The signed-in user's announcements. Never throws.</summary>
    public static async Task<IReadOnlyList<AnnouncementItem>> RefreshAsync(bool force = false)
    {
        try
        {
            var userId = Services.GetRequiredService<IUserSession>().CurrentUserId;
            Items = userId == null
                ? Array.Empty<AnnouncementItem>()
                : await Services.GetRequiredService<IAnnouncementService>().GetForUserAsync(userId.Value, force);
        }
        catch (Exception ex)
        {
            // Announcements must never interrupt the work; the next refresh tries again.
            System.Diagnostics.Trace.TraceWarning($"Announcements failed: {ex.Message}");
            Items = Array.Empty<AnnouncementItem>();
        }

        Refreshed?.Invoke(null, EventArgs.Empty);
        return Items;
    }

    public static void ShowBoard()
    {
        if (_board == null)
        {
            _board = new AnnouncementsWindow(importantOnly: false);
            _board.Closed += (_, _) => _board = null;
            _board.Show();
        }
        else
        {
            if (_board.WindowState == WindowState.Minimized) _board.WindowState = WindowState.Normal;
            _ = _board.ReloadAsync();
        }

        _board.Activate();
    }

    public const string ManageArea = "Settings.Announcements";
    private static AnnouncementsManageWindow? _manage;

    public static bool Can(PermissionOperation operation)
        => Services.GetRequiredService<IPermissionService>().Can(ManageArea, operation);

    public static void ShowManage()
    {
        if (!Can(PermissionOperation.View)) return;
        if (_manage == null)
        {
            _manage = new AnnouncementsManageWindow();
            _manage.Closed += (_, _) => _manage = null;
            _manage.Show();
        }
        else if (_manage.WindowState == WindowState.Minimized)
        {
            _manage.WindowState = WindowState.Normal;
        }

        _manage.Activate();
    }

    /// <summary>The video id when the link is a YouTube video; empty for any other link.</summary>
    public static string? YouTubeId(string? link)
    {
        if (!Uri.TryCreate(link, UriKind.Absolute, out var uri)) return null;
        var host = uri.Host.ToLowerInvariant();
        var path = uri.AbsolutePath;
        string? id = null;
        if (host == "youtu.be")
            id = path.Trim('/');
        else if (host is "youtube.com" or "www.youtube.com" or "m.youtube.com")
        {
            if (path == "/watch")
                id = uri.Query.TrimStart('?').Split('&').Select(p => p.Split('=', 2))
                    .FirstOrDefault(p => p.Length == 2 && p[0] == "v")?[1];
            else if (path.StartsWith("/shorts/") || path.StartsWith("/embed/") || path.StartsWith("/live/"))
                id = path.Split('/', StringSplitOptions.RemoveEmptyEntries).ElementAtOrDefault(1);
        }

        return id != null && System.Text.RegularExpressions.Regex.IsMatch(id, "^[A-Za-z0-9_-]{11}$") ? id : null;
    }

    private static readonly SemaphoreSlim MediaGate = new(1, 1);

    /// <summary>The announcement's audio / video as a file on this computer, downloaded once per version.
    /// Empty when there is no file. Throws when the download fails.</summary>
    public static async Task<string?> GetMediaFileAsync(AnnouncementItem item)
    {
        if (item.MediaKind == AnnouncementMediaKind.None || string.IsNullOrWhiteSpace(item.MediaExtension))
            return null;

        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "RaccoonWarehouse", "announcements");
        var file = Path.Combine(folder, $"{item.Id}-m{item.MediaVersion}{item.MediaExtension}");
        if (File.Exists(file)) return file;

        await MediaGate.WaitAsync();
        try
        {
            if (File.Exists(file)) return file;
            var bytes = await Services.GetRequiredService<IAnnouncementService>().GetMediaAsync(item.Id);
            if (bytes == null || bytes.Length == 0) return null;

            Directory.CreateDirectory(folder);
            // The file was replaced: the copies of its older versions are no longer needed.
            foreach (var old in Directory.GetFiles(folder, $"{item.Id}-m*"))
            {
                try { File.Delete(old); }
                catch (Exception) { /* still open in a player; it goes next time */ }
            }

            var part = file + ".part";
            await File.WriteAllBytesAsync(part, bytes);
            File.Move(part, file, true);
            return file;
        }
        finally
        {
            MediaGate.Release();
        }
    }

    private static readonly System.Net.Http.HttpClient LinkHttp = new() { Timeout = TimeSpan.FromMinutes(10) };

    /// <summary>A dashboard video as a file on this computer, downloaded once. Used when the link will not stream.</summary>
    public static async Task<string> GetLinkFileAsync(string link)
    {
        if (!AnnouncementMediaServer.IsHostedVideo(link))
            throw new InvalidOperationException("Not an announcement video link.");
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "RaccoonWarehouse", "announcements");
        var file = Path.Combine(folder, "v-" + link[(link.LastIndexOf('/') + 1)..]);
        if (File.Exists(file)) return file;

        await MediaGate.WaitAsync();
        try
        {
            if (File.Exists(file)) return file;
            Directory.CreateDirectory(folder);
            var part = file + ".part";
            await using (var target = File.Create(part))
            await using (var source = await LinkHttp.GetStreamAsync(link))
                await source.CopyToAsync(target);
            File.Move(part, file, true);
            return file;
        }
        finally
        {
            MediaGate.Release();
        }
    }

    /// <summary>After sign-in: one window with the important announcements the user has not confirmed yet.</summary>
    public static async Task ShowImportantAsync(Window owner)
    {
        var items = await RefreshAsync();
        if (!items.Any(x => x.IsImportant && !x.IsRead)) return;
        new AnnouncementsWindow(importantOnly: true) { Owner = owner }.ShowDialog();
    }
}

/// <summary>Label and colours of each announcement template, the same in the strip and the window.</summary>
public sealed record AnnouncementLook(string Label, Brush Tint, Brush Soft)
{
    private static readonly BrushConverter Brushes = new();

    public static AnnouncementLook For(AnnouncementTemplate template)
    {
        var (arabic, english, tint, soft) = template switch
        {
            AnnouncementTemplate.EmployeeOfMonth => ("موظف الشهر", "Employee of the month", "#B7791F", "#FDF3DC"),
            AnnouncementTemplate.Welcome => ("ترحيب", "Welcome", "#1E8A4C", "#E4F5EA"),
            AnnouncementTemplate.Circular => ("تعميم", "Circular", "#2478D4", "#E3EFFB"),
            AnnouncementTemplate.ScheduleChange => ("دوام وعطل", "Schedule", "#6B4FBB", "#EEE9FA"),
            AnnouncementTemplate.Offer => ("عرض", "Offer", "#C2410C", "#FCE9DF"),
            AnnouncementTemplate.ProductAlert => ("تنبيه صنف", "Product alert", "#D64545", "#FBE6E6"),
            AnnouncementTemplate.Greeting => ("تهنئة", "Greeting", "#C0398F", "#FAE6F3"),
            _ => ("إعلان", "Announcement", "#1698C7", "#E2F4FA")
        };
        return new AnnouncementLook(UiText.T(arabic, english),
            (Brush)Brushes.ConvertFromString(tint)!, (Brush)Brushes.ConvertFromString(soft)!);
    }
}
