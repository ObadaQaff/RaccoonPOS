using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MahApps.Metro.IconPacks;
using Microsoft.Extensions.DependencyInjection;
using RaccoonWarehouse.Application.Service.Announcements;
using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Domain.Announcements;
using RaccoonWarehouse.Helpers.Localization;

namespace RaccoonWarehouse.Announcements;

public partial class AnnouncementsWindow : Window
{
    private readonly bool _importantOnly;
    private readonly IAnnouncementService _service;
    private readonly IUserSession _session;
    private readonly ObservableCollection<Row> _rows = new();
    private bool _loading;
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private Row? _playing;
    private bool _starting;

    public AnnouncementsWindow(bool importantOnly)
    {
        _importantOnly = importantOnly;
        var services = ((App)System.Windows.Application.Current).ServiceProvider;
        _service = services.GetRequiredService<IAnnouncementService>();
        _session = services.GetRequiredService<IUserSession>();
        InitializeComponent();
        List.ItemsSource = _rows;
        _tick.Tick += (_, _) => ShowProgress();
        Closed += (_, _) => { StopPlaying(); Player.Close(); };
        Title = HeaderText.Text = importantOnly
            ? UiText.T("إعلان مهم", "Important announcement")
            : UiText.T("الإعلانات", "Announcements");
        EmptyText.Text = UiText.T("لا توجد إعلانات حالياً.", "No announcements right now.");

        if (importantOnly)
        {
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Height = 560;
            ResizeMode = ResizeMode.NoResize;
        }
        else
        {
            // A slim panel on the edge of the screen, so the work behind it stays visible.
            var area = SystemParameters.WorkArea;
            Left = area.Left + 12;
            Top = area.Top + 12;
            Height = Math.Max(MinHeight, area.Height - 24);
        }

        Loaded += async (_, _) => await ReloadAsync();
    }

    public async Task ReloadAsync()
    {
        if (_loading) return;
        _loading = true;
        try
        {
            var items = await AnnouncementCenter.RefreshAsync();
            var shown = _importantOnly ? items.Where(x => x.IsImportant && !x.IsRead).ToList() : items.ToList();
            StopPlaying();
            _rows.Clear();
            foreach (var item in shown)
                _rows.Add(new Row(item));

            EmptyText.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            CountText.Text = _rows.Count == 0 ? string.Empty : _rows.Count.ToString(CultureInfo.InvariantCulture);

            foreach (var row in _rows.Where(x => x.Item.HasImage).ToList())
                _ = LoadPictureAsync(row);

            // Opening the board is reading it; only important announcements wait for the button.
            if (!_importantOnly)
                foreach (var row in _rows.Where(x => !x.Item.IsRead && !x.Item.IsImportant).ToList())
                    await MarkReadAsync(row);
        }
        finally
        {
            _loading = false;
        }
    }

    private async void Read_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.Tag is not Row row) return;
        await MarkReadAsync(row);
        if (!_importantOnly) return;

        if (row == _playing) StopPlaying();
        _rows.Remove(row);
        if (_rows.Count == 0) Close();
    }

    private async Task MarkReadAsync(Row row)
    {
        var user = _session.CurrentUser;
        if (user == null) return;
        try
        {
            await _service.MarkReadAsync(row.Item.Id, user.Id, user.Name ?? string.Empty);
            row.SetRead();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceWarning($"Announcement read failed: {ex.Message}");
        }
    }

    // Audio plays inside the card, one at a time; video opens in its own window. Nothing ever starts by itself.
    private async void Play_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.Tag is not Row row || _starting) return;
        if (row == _playing)
        {
            if (row.IsPlaying) Player.Pause(); else Player.Play();
            row.SetPlaying(!row.IsPlaying);
            return;
        }

        StopPlaying();
        _starting = true;
        row.SetState(UiText.T("جارٍ التنزيل...", "Downloading..."));
        string? file = null;
        try
        {
            file = await AnnouncementCenter.GetMediaFileAsync(row.Item);
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"Announcement media failed: {ex.Message}");
        }
        finally
        {
            _starting = false;
        }

        if (file == null)
        {
            row.SetState(UiText.T("تعذّر تنزيل الملف. حاول مرة أخرى.", "The file could not be downloaded. Try again."));
            return;
        }

        row.SetState(string.Empty);
        if (row.Item.MediaKind == AnnouncementMediaKind.Video)
        {
            new AnnouncementPlayerWindow(file, row.Title, row.Item.MediaRotation) { Owner = this }.ShowDialog();
            return;
        }

        _playing = row;
        Player.Source = new Uri(file);
        Player.Play();
        row.SetPlaying(true);
        _tick.Start();
    }

    private void StopPlaying()
    {
        _tick.Stop();
        Player.Stop();
        Player.Source = null;
        _playing?.SetPlaying(false);
        _playing?.SetProgress(0);
        _playing = null;
    }

    private void ShowProgress()
    {
        if (_playing == null || !Player.NaturalDuration.HasTimeSpan) return;
        var total = Player.NaturalDuration.TimeSpan.TotalSeconds;
        _playing.SetProgress(total > 0 ? Player.Position.TotalSeconds / total * 100 : 0);
    }

    private void Player_MediaEnded(object sender, RoutedEventArgs e) => StopPlaying();

    private void Player_MediaFailed(object? sender, ExceptionRoutedEventArgs e)
    {
        Trace.TraceWarning($"Announcement playback failed: {e.ErrorException?.Message}");
        var row = _playing;
        StopPlaying();
        row?.SetState(UiText.T("تعذّر تشغيل الملف على هذا الجهاز.", "This computer could not play the file."));
    }

    private void Link_Click(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not Row row) return;
        // Only web addresses: a link is never allowed to start a program on the computer.
        if (!Uri.TryCreate(row.Item.MediaUrl, UriKind.Absolute, out var url)
            || (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps)) return;
        // A video kept on the dashboard plays in the video window, straight from its link.
        if (AnnouncementMediaServer.IsHostedVideo(url.AbsoluteUri))
        {
            StopPlaying();
            new AnnouncementPlayerWindow(url.AbsoluteUri, row.Title, row.Item.MediaRotation) { Owner = this }.ShowDialog();
            return;
        }

        var videoId = AnnouncementCenter.YouTubeId(row.Item.MediaUrl);
        if (videoId != null)
        {
            StopPlaying();
            new AnnouncementWebVideoWindow(videoId, url.AbsoluteUri, row.Title) { Owner = this }.ShowDialog();
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"Announcement link failed: {ex.Message}");
        }
    }

    // The picture is downloaded once, then read from this computer until the announcement's image changes.
    private async Task LoadPictureAsync(Row row)
    {
        try
        {
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "RaccoonWarehouse", "announcements");
            var file = Path.Combine(folder, $"{row.Item.Id}-{row.Item.ImageVersion}.img");
            byte[]? bytes = File.Exists(file) ? await File.ReadAllBytesAsync(file) : null;
            if (bytes == null)
            {
                bytes = await _service.GetImageAsync(row.Item.Id);
                if (bytes == null || bytes.Length == 0) return;
                Directory.CreateDirectory(folder);
                await File.WriteAllBytesAsync(file, bytes);
            }

            var image = new BitmapImage();
            using (var stream = new MemoryStream(bytes))
            {
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.StreamSource = stream;
                image.EndInit();
            }

            image.Freeze();
            row.SetPicture(image);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceWarning($"Announcement image failed: {ex.Message}");
        }
    }

    private sealed class Row : INotifyPropertyChanged
    {
        public Row(AnnouncementItem item)
        {
            Item = item;
            var look = AnnouncementLook.For(item.Template);
            TemplateText = look.Label;
            Tint = look.Tint;
            Soft = look.Soft;
        }

        public AnnouncementItem Item { get; }
        public string TemplateText { get; }
        public Brush Tint { get; }
        public Brush Soft { get; }
        public string Title => Item.Title;
        public string? Body => Item.Body;
        public string? FeaturedName => Item.FeaturedName;
        public string DateText => Item.StartDate.ToString("d/M/yyyy h:mm tt", CultureInfo.InvariantCulture);
        public string PinText => Item.IsPinned ? UiText.T("مثبّت", "Pinned") : string.Empty;
        public string FooterText => Item.IsRead && Item.IsImportant
            ? UiText.T("تم تأكيد القراءة", "Reading confirmed")
            : Item.CreatedByName;
        public string ReadButtonText => UiText.T("قرأت", "I have read it");
        public Visibility BodyVisibility => string.IsNullOrWhiteSpace(Item.Body) ? Visibility.Collapsed : Visibility.Visible;
        public Visibility FeaturedVisibility => string.IsNullOrWhiteSpace(Item.FeaturedName) ? Visibility.Collapsed : Visibility.Visible;
        public Visibility ReadButtonVisibility => Item.IsImportant && !Item.IsRead ? Visibility.Visible : Visibility.Collapsed;
        public ImageSource? Picture { get; private set; }
        public Visibility PictureVisibility => Picture == null ? Visibility.Collapsed : Visibility.Visible;
        public bool IsPlaying { get; private set; }
        public double Progress { get; private set; }
        public string MediaState { get; private set; } = string.Empty;
        public PackIconMaterialKind PlayIcon => IsPlaying ? PackIconMaterialKind.Pause : PackIconMaterialKind.Play;
        public string PlayTip => IsPlaying ? UiText.T("إيقاف مؤقت", "Pause") : UiText.T("تشغيل", "Play");
        public Visibility MediaVisibility => Item.MediaKind == AnnouncementMediaKind.None ? Visibility.Collapsed : Visibility.Visible;
        public Visibility ProgressVisibility => Item.MediaKind == AnnouncementMediaKind.Audio ? Visibility.Visible : Visibility.Collapsed;
        public Visibility MediaStateVisibility => MediaState.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        public Visibility LinkVisibility => string.IsNullOrWhiteSpace(Item.MediaUrl) ? Visibility.Collapsed : Visibility.Visible;
        public string LinkText => AnnouncementCenter.YouTubeId(Item.MediaUrl) != null || AnnouncementMediaServer.IsHostedVideo(Item.MediaUrl)
            ? UiText.T("▶ تشغيل الفيديو", "▶ Play the video")
            : UiText.T("فتح الرابط في المتصفح", "Open the link in the browser");
        public string MediaText
        {
            get
            {
                var text = Item.MediaKind == AnnouncementMediaKind.Video
                    ? UiText.T("فيديو", "Video")
                    : UiText.T("تسجيل صوتي", "Voice message");
                if (Item.MediaSeconds is > 0)
                    text += " · " + TimeSpan.FromSeconds(Item.MediaSeconds.Value).ToString(@"m\:ss", CultureInfo.InvariantCulture);
                if (Item.MediaKind == AnnouncementMediaKind.Video && Item.MediaBytes > 0)
                    text += " · " + UiText.T($"{Item.MediaBytes / 1048576.0:0.#} ميجا", $"{Item.MediaBytes / 1048576.0:0.#} MB");
                return text;
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        public void SetRead()
        {
            Item.IsRead = true;
            Raise(nameof(ReadButtonVisibility));
            Raise(nameof(FooterText));
        }

        public void SetPicture(ImageSource picture)
        {
            Picture = picture;
            Raise(nameof(Picture));
            Raise(nameof(PictureVisibility));
        }

        public void SetPlaying(bool playing)
        {
            IsPlaying = playing;
            Raise(nameof(PlayIcon));
            Raise(nameof(PlayTip));
        }

        public void SetProgress(double percent)
        {
            Progress = percent;
            Raise(nameof(Progress));
        }

        public void SetState(string text)
        {
            MediaState = text;
            Raise(nameof(MediaState));
            Raise(nameof(MediaStateVisibility));
        }

        private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
