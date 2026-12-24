using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32;
using RaccoonWarehouse.Application.Service.Announcements;
using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Domain.Announcements;
using RaccoonWarehouse.Helpers.Localization;

namespace RaccoonWarehouse.Announcements;

public partial class AnnouncementEditWindow : Window
{
    private const int MaxImageWidth = 1200;
    private readonly IAnnouncementService _service;
    private readonly IUserSession _session;
    private readonly AnnouncementItem? _item;
    private readonly AnnouncementOptions _options;
    private byte[]? _newImage;
    private bool _removeImage;
    private byte[]? _newMedia;
    private AnnouncementMediaKind _newMediaKind;
    private string? _newMediaExtension;
    private int? _newMediaSeconds;
    private int _newMediaRotation;
    // The chosen file on this computer, played from there by Preview before anything is uploaded.
    private string? _newMediaPath;
    private bool _removeMedia;
    private readonly IAnnouncementMediaServer _server;
    // True when the dashboard keeps the videos; then a chosen video is uploaded there, not into the database.
    private bool _hosted;
    private string? _uploadPath;
    // The video this announcement already has on the dashboard.
    private string? _hostedLink;
    private string _suggestedTitle = string.Empty;

    private sealed record Choice<T>(T Value, string Name);

    public AnnouncementEditWindow(AnnouncementItem? item, AnnouncementOptions options)
    {
        var services = ((App)System.Windows.Application.Current).ServiceProvider;
        _service = services.GetRequiredService<IAnnouncementService>();
        _session = services.GetRequiredService<IUserSession>();
        _server = services.GetRequiredService<IAnnouncementMediaServer>();
        _item = item;
        _options = options;
        InitializeComponent();

        Title = HeaderText.Text = item == null ? UiText.T("إعلان جديد", "New announcement") : UiText.T("تعديل إعلان", "Edit announcement");
        SaveButton.Content = item == null ? UiText.T("نشر", "Publish") : UiText.T("حفظ", "Save");

        TemplateCombo.ItemsSource = Enum.GetValues<AnnouncementTemplate>()
            .Select(x => new Choice<AnnouncementTemplate>(x, AnnouncementLook.For(x).Label)).ToList();
        AudienceCombo.ItemsSource = new List<Choice<AnnouncementAudience>>
        {
            new(AnnouncementAudience.Everyone, UiText.T("الجميع", "Everyone")),
            new(AnnouncementAudience.Branch, UiText.T("فرع محدد", "One branch")),
            new(AnnouncementAudience.PermissionGroup, UiText.T("مجموعة صلاحيات", "One permission group"))
        };
        EmployeeCombo.ItemsSource = options.Employees;

        TemplateCombo.SelectedIndex = (int)(item?.Template ?? AnnouncementTemplate.General);
        AudienceCombo.SelectedIndex = (int)(item?.Audience ?? AnnouncementAudience.Everyone);
        TargetCombo.SelectedItem = (TargetCombo.ItemsSource as IEnumerable<AnnouncementOption>)?.FirstOrDefault(x => x.Id == item?.AudienceId);
        EmployeeCombo.SelectedItem = options.Employees.FirstOrDefault(x => x.Id == item?.FeaturedEmployeeId);
        FromDate.SelectedDate = (item?.StartDate ?? DateTime.Now).Date;
        ToDate.SelectedDate = item?.EndDate?.Date;

        if (item != null)
        {
            TitleBox.Text = item.Title;
            BodyBox.Text = item.Body ?? string.Empty;
            ImportantCheck.IsChecked = item.IsImportant;
            PinnedCheck.IsChecked = item.IsPinned;
            if (item.HasImage)
                Loaded += async (_, _) => ShowPreview(await _service.GetImageAsync(item.Id));
            _hostedLink = AnnouncementMediaServer.IsHostedVideo(item.MediaUrl) ? item.MediaUrl : null;
            LinkBox.Text = _hostedLink == null ? item.MediaUrl ?? string.Empty : string.Empty;
        }

        Loaded += async (_, _) =>
        {
            try { _hosted = (await _server.GetSettingsAsync()).IsSet; }
            catch (Exception) { _hosted = false; }
            ShowMedia();
        };
        ShowMedia();
    }

    // Employee of the month, welcome and greeting are about one employee; the other templates are not.
    private void TemplateCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (TemplateCombo.SelectedItem is not Choice<AnnouncementTemplate> choice) return;
        var aboutEmployee = choice.Value is AnnouncementTemplate.EmployeeOfMonth or AnnouncementTemplate.Welcome or AnnouncementTemplate.Greeting;
        EmployeePanel.Visibility = aboutEmployee ? Visibility.Visible : Visibility.Collapsed;

        // Offer the template name as the title while the user has not typed one of their own.
        if (string.IsNullOrWhiteSpace(TitleBox.Text) || TitleBox.Text == _suggestedTitle)
        {
            _suggestedTitle = choice.Value == AnnouncementTemplate.General ? string.Empty : choice.Name;
            TitleBox.Text = _suggestedTitle;
        }
    }

    private void AudienceCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (AudienceCombo.SelectedItem is not Choice<AnnouncementAudience> choice) return;
        TargetPanel.Visibility = choice.Value == AnnouncementAudience.Everyone ? Visibility.Collapsed : Visibility.Visible;
        TargetLabel.Text = choice.Value == AnnouncementAudience.Branch ? UiText.T("الفرع", "Branch") : UiText.T("المجموعة", "Group");
        TargetCombo.ItemsSource = choice.Value == AnnouncementAudience.Branch ? _options.Branches : _options.Groups;
    }

    private void PickImage_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = UiText.T("صور", "Images") + "|*.jpg;*.jpeg;*.png;*.bmp" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            _newImage = Compress(dialog.FileName);
            _removeImage = false;
            ShowPreview(_newImage);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, UiText.T("تعذر قراءة الصورة: ", "The image could not be read: ") + ex.Message,
                UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void RemoveImage_Click(object sender, RoutedEventArgs e)
    {
        _newImage = null;
        _removeImage = true;
        ShowPreview(null);
    }

    private void ShowPreview(byte[]? bytes)
    {
        var has = bytes is { Length: > 0 };
        Preview.Visibility = RemoveImageButton.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        if (!has)
        {
            Preview.Source = null;
            return;
        }

        var image = new BitmapImage();
        using (var stream = new MemoryStream(bytes!))
        {
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            image.EndInit();
        }

        image.Freeze();
        Preview.Source = image;
    }

    // Narrowed to 1200 pixels and saved as JPEG, lowering the quality until it fits the size the database accepts.
    private static byte[] Compress(string path)
    {
        BitmapSource source;
        using (var file = File.OpenRead(path))
            source = Upright(BitmapDecoder.Create(file, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0], MediaOrientation.PngOrientation(path));

        var scale = Math.Min(1d, (double)MaxImageWidth / source.PixelWidth);
        BitmapSource picture = scale < 1d ? new TransformedBitmap(source, new ScaleTransform(scale, scale)) : source;
        foreach (var quality in new[] { 85, 70, 55, 40 })
        {
            var encoder = new JpegBitmapEncoder { QualityLevel = quality };
            encoder.Frames.Add(BitmapFrame.Create(picture));
            using var stream = new MemoryStream();
            encoder.Save(stream);
            if (stream.Length <= AnnouncementService.MaxImageBytes)
                return stream.ToArray();
        }

        throw new InvalidOperationException(UiText.T("الصورة كبيرة جداً حتى بعد التصغير.", "The image is too large even after shrinking."));
    }

    // Phones save the photo sideways and note its real direction beside it. WPF ignores the note and saving drops it,
    // so the picture is turned here and shows the way it was taken.
    private static BitmapSource Upright(BitmapFrame frame, int pngOrientation)
    {
        ushort orientation = 1;
        try
        {
            if (frame.Metadata is BitmapMetadata metadata && metadata.GetQuery("/app1/ifd/{ushort=274}") is ushort value)
                orientation = value;
        }
        catch (Exception)
        {
            // The format keeps no note there (PNG, BMP).
        }

        // A PNG saved by a phone keeps the note in a place of its own, read by MediaOrientation.
        if (orientation == 1 && pngOrientation is >= 2 and <= 8) orientation = (ushort)pngOrientation;

        Transform? transform = orientation switch
        {
            2 => new ScaleTransform(-1, 1),
            3 => new RotateTransform(180),
            4 => new ScaleTransform(1, -1),
            5 => new TransformGroup { Children = { new RotateTransform(90), new ScaleTransform(-1, 1) } },
            6 => new RotateTransform(90),
            7 => new TransformGroup { Children = { new RotateTransform(270), new ScaleTransform(-1, 1) } },
            8 => new RotateTransform(270),
            _ => null
        };
        return transform == null ? frame : new TransformedBitmap(frame, transform);
    }

    private async void PickAudio_Click(object sender, RoutedEventArgs e)
        => await PickMediaAsync(AnnouncementMediaKind.Audio);

    private async void PickVideo_Click(object sender, RoutedEventArgs e)
        => await PickMediaAsync(AnnouncementMediaKind.Video);

    private async Task PickMediaAsync(AnnouncementMediaKind kind)
    {
        var audio = kind == AnnouncementMediaKind.Audio;
        var extensions = audio ? AnnouncementService.AudioExtensions : AnnouncementService.VideoExtensions;
        var dialog = new OpenFileDialog
        {
            Filter = (audio ? UiText.T("ملفات صوتية", "Audio files") : UiText.T("ملفات فيديو", "Video files"))
                + "|" + string.Join(";", extensions.Select(x => "*" + x))
        };
        if (dialog.ShowDialog(this) != true) return;

        try
        {
            var extension = Path.GetExtension(dialog.FileName).ToLowerInvariant();
            if (!extensions.Contains(extension))
                throw new InvalidOperationException(audio
                    ? UiText.T("صيغة الملف الصوتي غير مدعومة. استخدم mp3 أو m4a أو wav.", "Unsupported audio format. Use mp3, m4a or wav.")
                    : UiText.T("صيغة الفيديو غير مدعومة. استخدم mp4 أو mov.", "Unsupported video format. Use mp4 or mov."));

            // Checked before the file is read, so a huge file is refused at once.
            long limit = audio ? AnnouncementService.MaxAudioBytes : _hosted ? AnnouncementMediaServer.MaxBytes : AnnouncementService.MaxVideoBytes;
            if (new FileInfo(dialog.FileName).Length > limit)
                throw new InvalidOperationException(audio
                    ? UiText.T("حجم الملف الصوتي أكبر من 2 ميجا.", "The audio file is larger than 2 MB.")
                    : _hosted ? UiText.T("حجم الفيديو أكبر من 100 ميجا. قصّره ثم ارفعه.", "The video is larger than 100 MB. Shorten it, then upload it.")
                    : UiText.T("حجم الفيديو أكبر من 25 ميجا. قصّره أو أرسله لنفسك على واتساب ليُضغط ثم ارفعه.", "The video is larger than 25 MB. Shorten it, or send it to yourself on WhatsApp so it is compressed, then upload it."));

            // A file this computer cannot open would not play for the staff either.
            var seconds = await ProbeSecondsAsync(dialog.FileName);
            if (seconds == null)
                throw new InvalidOperationException(audio
                    ? UiText.T("ويندوز لم يستطع فتح هذا الملف. جرّب ملفاً بصيغة أخرى.",
                        "Windows could not open this file. Try a file in another format.")
                    : UiText.T("ويندوز لم يستطع فتح هذا الفيديو. إن كان مصوّراً بالآيفون: الإعدادات ← الكاميرا ← التنسيقات ← «الأكثر توافقاً» ثم صوّره من جديد، أو أرسله لنفسك على واتساب وارفع النسخة المحفوظة منه.",
                        "Windows could not open this video. If it was filmed on an iPhone: Settings, Camera, Formats, Most Compatible, then film it again, or send it to yourself on WhatsApp and upload the saved copy."));

            var upload = !audio && _hosted;
            _newMedia = upload ? null : await File.ReadAllBytesAsync(dialog.FileName);
            _uploadPath = upload ? dialog.FileName : null;
            // A new video takes the place of the one on the dashboard.
            if (!audio) _hostedLink = null;
            _newMediaKind = kind;
            _newMediaExtension = extension;
            _newMediaSeconds = seconds > 0 ? seconds : null;
            _newMediaRotation = audio ? 0 : MediaOrientation.VideoRotation(dialog.FileName);
            _newMediaPath = dialog.FileName;
            _removeMedia = false;
            // A video must end; offer the longest allowed period and let the user shorten it.
            if (!audio && ToDate.SelectedDate == null)
                ToDate.SelectedDate = (FromDate.SelectedDate ?? DateTime.Today).AddDays(AnnouncementService.MaxVideoDays);
            ShowMedia();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // Opens the file without playing it: its length when Windows can play it, empty when it cannot.
    private static async Task<int?> ProbeSecondsAsync(string path)
    {
        var opened = new TaskCompletionSource<int?>();
        var player = new MediaPlayer { Volume = 0 };
        player.MediaOpened += (_, _) => opened.TrySetResult(player.NaturalDuration.HasTimeSpan
            ? (int)Math.Ceiling(player.NaturalDuration.TimeSpan.TotalSeconds)
            : 0);
        player.MediaFailed += (_, _) => opened.TrySetResult(null);
        player.Open(new Uri(path));
        var finished = await Task.WhenAny(opened.Task, Task.Delay(TimeSpan.FromSeconds(8)));
        player.Close();
        return finished == opened.Task ? opened.Task.Result : null;
    }

    private void RemoveMedia_Click(object sender, RoutedEventArgs e)
    {
        _newMedia = null;
        _newMediaPath = null;
        _uploadPath = null;
        _hostedLink = null;
        _newMediaKind = AnnouncementMediaKind.None;
        _removeMedia = true;
        ShowMedia();
    }

    private async void PreviewMedia_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            // A new file plays from where it was chosen; a saved one from its copy on this computer.
            var file = _newMediaPath ?? _hostedLink ?? (_item != null && !_removeMedia ? await AnnouncementCenter.GetMediaFileAsync(_item) : null);
            if (file == null) return;
            var rotation = _newMediaPath != null ? _newMediaRotation : _item?.MediaRotation ?? 0;
            new AnnouncementPlayerWindow(file, TitleBox.Text, rotation) { Owner = this }.ShowDialog();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, UiText.T("تعذرت المعاينة: ", "The preview failed: ") + ex.Message,
                UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ShowMedia()
    {
        var onServer = _uploadPath != null || _hostedLink != null;
        var kind = _newMedia != null ? _newMediaKind
            : onServer ? AnnouncementMediaKind.Video
            : _removeMedia || _item == null ? AnnouncementMediaKind.None
            : _item.MediaKind;
        // The uploaded video uses the link field, so an outside link cannot be added with it.
        LinkBox.IsEnabled = !onServer;
        if (onServer) LinkBox.Text = string.Empty;
        var has = kind != AnnouncementMediaKind.None;
        PreviewMediaButton.Visibility = RemoveMediaButton.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        if (!has)
        {
            MediaText.Text = _hosted
                ? UiText.T("لا يوجد ملف. الصوت حتى 2 ميجا (mp3 / m4a / wav). الفيديو حتى 100 ميجا (mp4 / mov) ويُحفظ على الداشبورد، ويُمسح تلقائياً بعد 14 يوماً من انتهاء الإعلان.",
                    "No file. Audio up to 2 MB (mp3 / m4a / wav). Video up to 100 MB (mp4 / mov), kept on the dashboard and removed automatically 14 days after the announcement ends.")
                : UiText.T("لا يوجد ملف. الصوت حتى 2 ميجا (mp3 / m4a / wav) والفيديو حتى 25 ميجا (mp4 / mov). الملف يُمسح تلقائياً بعد 14 يوماً من انتهاء الإعلان.",
                "No file. Audio up to 2 MB (mp3 / m4a / wav), video up to 25 MB (mp4 / mov). The file is removed automatically 14 days after the announcement ends.");
            return;
        }

        var text = kind == AnnouncementMediaKind.Video ? UiText.T("فيديو", "Video") : UiText.T("تسجيل صوتي", "Voice message");
        if (onServer) text += " · " + UiText.T("على الداشبورد", "on the dashboard");
        if (_newMediaPath != null) text += " · " + Path.GetFileName(_newMediaPath);
        var seconds = _newMedia != null || _uploadPath != null ? _newMediaSeconds
            : _hostedLink != null ? null
            : _item?.MediaSeconds;
        if (seconds is > 0)
            text += " · " + TimeSpan.FromSeconds(seconds.Value).ToString(@"m\:ss", CultureInfo.InvariantCulture);
        long bytes = _uploadPath != null ? new FileInfo(_uploadPath).Length
            : _newMedia?.Length ?? (_hostedLink != null ? 0 : _item?.MediaBytes ?? 0);
        if (bytes > 0)
            text += " · " + UiText.T($"{bytes / 1048576.0:0.#} ميجا", $"{bytes / 1048576.0:0.#} MB");
        MediaText.Text = text;
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        var template = (TemplateCombo.SelectedItem as Choice<AnnouncementTemplate>)?.Value ?? AnnouncementTemplate.General;
        var audience = (AudienceCombo.SelectedItem as Choice<AnnouncementAudience>)?.Value ?? AnnouncementAudience.Everyone;
        var employee = EmployeePanel.Visibility == Visibility.Visible ? EmployeeCombo.SelectedItem as AnnouncementOption : null;
        var from = FromDate.SelectedDate ?? DateTime.Today;

        var edit = new AnnouncementEdit
        {
            Id = _item?.Id ?? 0,
            Title = TitleBox.Text,
            Body = BodyBox.Text,
            Template = template,
            IsImportant = ImportantCheck.IsChecked == true,
            IsPinned = PinnedCheck.IsChecked == true,
            // The same day keeps its original time; today starts now; another day starts at its beginning.
            StartDate = _item != null && _item.StartDate.Date == from.Date ? _item.StartDate
                : from.Date == DateTime.Today ? DateTime.Now
                : from.Date,
            EndDate = ToDate.SelectedDate?.Date.AddDays(1).AddSeconds(-1),
            Audience = audience,
            AudienceId = audience == AnnouncementAudience.Everyone ? null : (TargetCombo.SelectedItem as AnnouncementOption)?.Id,
            FeaturedEmployeeId = employee?.Id,
            FeaturedName = employee?.Name,
            Image = _newImage,
            RemoveImage = _removeImage,
            Media = _newMedia,
            MediaKind = _newMediaKind,
            MediaExtension = _newMediaExtension,
            MediaSeconds = _newMediaSeconds,
            MediaRotation = _newMediaPath != null ? _newMediaRotation : null,
            RemoveMedia = _removeMedia,
            MediaUrl = _hostedLink ?? LinkBox.Text
        };

        string? uploaded = null;
        try
        {
            SaveButton.IsEnabled = false;
            if (_uploadPath != null)
            {
                var progress = new Progress<double>(p => SaveButton.Content = UiText.T($"جارٍ الرفع {p:0}%", $"Uploading {p:0}%"));
                SaveButton.Content = UiText.T("جارٍ الرفع...", "Uploading...");
                edit.MediaUrl = uploaded = await _server.UploadAsync(_uploadPath, progress);
                // The older file kept in the database, if any, is replaced by the uploaded one.
                edit.RemoveMedia = true;
            }

            // A video over the remote database can take a minute or more.
            if (_newMedia != null) SaveButton.Content = UiText.T("جارٍ الرفع...", "Uploading...");
            var user = _session.CurrentUser;
            await _service.SaveAsync(edit, user?.Id, user?.Name ?? string.Empty);
            // The video this announcement had on the dashboard is no longer used.
            if (_item?.MediaUrl != edit.MediaUrl) _ = _server.DeleteAsync(_item?.MediaUrl);
            DialogResult = true;
        }
        catch (Exception ex)
        {
            // Nothing was saved: do not leave the uploaded file behind.
            if (uploaded != null) _ = _server.DeleteAsync(uploaded);
            MessageBox.Show(this, ex.Message, UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            SaveButton.IsEnabled = true;
            SaveButton.Content = _item == null ? UiText.T("نشر", "Publish") : UiText.T("حفظ", "Save");
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
