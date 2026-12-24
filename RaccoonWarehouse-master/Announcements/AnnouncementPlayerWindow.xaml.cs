using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using MahApps.Metro.IconPacks;
using RaccoonWarehouse.Helpers.Localization;

namespace RaccoonWarehouse.Announcements;

/// <summary>Plays the video of one announcement, from its file on this computer or from its link.</summary>
public partial class AnnouncementPlayerWindow : Window
{
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private bool _playing;
    private bool _moving;
    private readonly string _source;
    private bool _copied;

    public AnnouncementPlayerWindow(string file, string title, int rotation = 0)
    {
        InitializeComponent();
        Title = title;
        _source = file;
        // A phone video is stored sideways with a note of its direction; the player ignores the note, so it is turned here.
        if (rotation != 0) Player.LayoutTransform = new RotateTransform(rotation);
        _tick.Tick += (_, _) => ShowPosition();
        Loaded += (_, _) =>
        {
            Player.Source = new Uri(file);
            Player.Play();
            _playing = true;
            _tick.Start();
        };
        Closed += (_, _) =>
        {
            _tick.Stop();
            Player.Close();
        };
    }

    private void Play_Click(object sender, RoutedEventArgs e)
    {
        if (_playing) Player.Pause(); else Player.Play();
        _playing = !_playing;
        PlayIcon.Kind = _playing ? PackIconMaterialKind.Pause : PackIconMaterialKind.Play;
    }

    private void Player_MediaOpened(object sender, RoutedEventArgs e)
    {
        if (Player.NaturalDuration.HasTimeSpan)
            Seek.Maximum = Math.Max(1, Player.NaturalDuration.TimeSpan.TotalSeconds);
    }

    // Back to the start and paused, ready to watch again.
    private void Player_MediaEnded(object sender, RoutedEventArgs e)
    {
        Player.Pause();
        Player.Position = TimeSpan.Zero;
        _playing = false;
        PlayIcon.Kind = PackIconMaterialKind.Play;
    }

    private void Player_MediaFailed(object? sender, ExceptionRoutedEventArgs e)
    {
        // A link that would not stream (some phone videos keep their index at the end): download once, play the copy.
        if (!_copied && _source.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            _copied = true;
            _ = PlayCopyAsync();
            return;
        }

        System.Diagnostics.Trace.TraceWarning($"Announcement video failed: {e.ErrorException?.Message}");
        _tick.Stop();
        ErrorText.Text = UiText.T("تعذّر تشغيل الفيديو على هذا الجهاز.", "This computer could not play the video.");
        ErrorText.Visibility = Visibility.Visible;
    }

    private async Task PlayCopyAsync()
    {
        _tick.Stop();
        ErrorText.Text = UiText.T("جارٍ تنزيل الفيديو...", "Downloading the video...");
        ErrorText.Visibility = Visibility.Visible;
        try
        {
            var file = await AnnouncementCenter.GetLinkFileAsync(_source);
            ErrorText.Visibility = Visibility.Collapsed;
            Player.Source = new Uri(file);
            Player.Play();
            _tick.Start();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceWarning($"Announcement video download failed: {ex.Message}");
            ErrorText.Text = UiText.T("تعذّر تشغيل الفيديو على هذا الجهاز.", "This computer could not play the video.");
        }
    }

    private void ShowPosition()
    {
        _moving = true;
        // The length known at opening can be short; keep it at least as long as what has played.
        var length = Player.NaturalDuration.HasTimeSpan ? Player.NaturalDuration.TimeSpan.TotalSeconds : 0;
        Seek.Maximum = Math.Max(1, Math.Max(length, Player.Position.TotalSeconds));
        Seek.Value = Player.Position.TotalSeconds;
        _moving = false;
        TimeText.Text = $"{Format(Player.Position)} / {Format(TimeSpan.FromSeconds(Seek.Maximum))}";
    }

    // Only a move by the user seeks; the timer's own updates are skipped.
    private void Seek_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_moving) Player.Position = TimeSpan.FromSeconds(e.NewValue);
    }

    private static string Format(TimeSpan time) => time.ToString(@"m\:ss", CultureInfo.InvariantCulture);
}
