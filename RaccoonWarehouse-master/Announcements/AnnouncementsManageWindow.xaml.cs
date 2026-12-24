using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Extensions.DependencyInjection;
using RaccoonWarehouse.Application.Service.Announcements;
using RaccoonWarehouse.Domain.Announcements;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Helpers.Localization;

namespace RaccoonWarehouse.Announcements;

public partial class AnnouncementsManageWindow : Window
{
    private readonly IAnnouncementService _service;
    private AnnouncementOptions? _options;
    private int _audienceRequest;

    public AnnouncementsManageWindow()
    {
        _service = ((App)System.Windows.Application.Current).ServiceProvider.GetRequiredService<IAnnouncementService>();
        InitializeComponent();
        AddButton.Visibility = AnnouncementCenter.Can(PermissionOperation.Create) ? Visibility.Visible : Visibility.Collapsed;
        EditButton.Visibility = AnnouncementCenter.Can(PermissionOperation.Edit) ? Visibility.Visible : Visibility.Collapsed;
        DeleteButton.Visibility = AnnouncementCenter.Can(PermissionOperation.Delete) ? Visibility.Visible : Visibility.Collapsed;
        ServerButton.Visibility = EditButton.Visibility;
        Loaded += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        try
        {
            _options ??= await _service.GetOptionsAsync();
            var items = await _service.GetAllAsync();
            ListGrid.ItemsSource = items.Select(x => new ManageRow(x, AudienceText(x))).ToList();
            var files = items.Where(x => x.MediaKind != AnnouncementMediaKind.None).ToList();
            var megabytes = files.Sum(x => (long)x.MediaBytes) / 1048576.0;
            UsageText.Text = UiText.T(
                $"ملفات الصوت والفيديو: {megabytes:0.#} ميجا في {files.Count} ملف. تُمسح تلقائياً بعد 14 يوماً من انتهاء الإعلان.",
                $"Audio and video files: {megabytes:0.#} MB in {files.Count} files. Removed automatically 14 days after the announcement ends.");
            _ = ShowServerUsageAsync(UsageText.Text);
            ReadersList.ItemsSource = null;
            ReadSummary.Text = UiText.T("اختر إعلاناً لمعرفة من قرأه.", "Select an announcement to see who read it.");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // Added after the list shows, so a slow or unreachable dashboard never delays the window.
    private async Task ShowServerUsageAsync(string local)
    {
        try
        {
            var server = ((App)System.Windows.Application.Current).ServiceProvider.GetRequiredService<IAnnouncementMediaServer>();
            if (!(await server.GetSettingsAsync()).IsSet) return;
            var usage = await server.GetUsageAsync();
            UsageText.Text = local + UiText.T(
                $" على الداشبورد: {usage.Bytes / 1048576.0:0.#} ميجا من {usage.MaxTotalBytes / 1048576.0:0} في {usage.Files} فيديو.",
                $" On the dashboard: {usage.Bytes / 1048576.0:0.#} MB of {usage.MaxTotalBytes / 1048576.0:0} in {usage.Files} videos.");
        }
        catch (Exception)
        {
            // The line about the database stays; the dashboard part is simply left out.
        }
    }

    private string AudienceText(AnnouncementItem item)
    {
        string Name(IReadOnlyList<AnnouncementOption> list) => list.FirstOrDefault(x => x.Id == item.AudienceId)?.Name ?? "—";
        return item.Audience switch
        {
            AnnouncementAudience.Branch => UiText.T("فرع: ", "Branch: ") + Name(_options!.Branches),
            AnnouncementAudience.PermissionGroup => UiText.T("مجموعة: ", "Group: ") + Name(_options!.Groups),
            _ => UiText.T("الجميع", "Everyone")
        };
    }

    private ManageRow? Selected => ListGrid.SelectedItem as ManageRow;

    private async void Add_Click(object sender, RoutedEventArgs e) => await EditAsync(null);

    private async void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (Selected != null) await EditAsync(Selected.Item);
    }

    private async void ListGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (Selected != null && AnnouncementCenter.Can(PermissionOperation.Edit)) await EditAsync(Selected.Item);
    }

    private async Task EditAsync(AnnouncementItem? item)
    {
        if (_options == null) return;
        if (!AnnouncementCenter.Can(item == null ? PermissionOperation.Create : PermissionOperation.Edit)) return;
        if (new AnnouncementEditWindow(item, _options) { Owner = this }.ShowDialog() == true)
            await LoadAsync();
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        var row = Selected;
        if (row == null || !AnnouncementCenter.Can(PermissionOperation.Delete)) return;
        var answer = MessageBox.Show(this,
            UiText.T($"حذف الإعلان «{row.Title}»؟ لن يظهر لأحد بعد الحذف.", $"Delete the announcement \"{row.Title}\"? Nobody will see it afterwards."),
            UiText.T("تأكيد الحذف", "Confirm delete"), MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;

        try
        {
            await _service.DeleteAsync(row.Item.Id);
            // Its video on the dashboard, if any, is no longer needed.
            _ = ((App)System.Windows.Application.Current).ServiceProvider.GetRequiredService<IAnnouncementMediaServer>().DeleteAsync(row.Item.MediaUrl);
            await LoadAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadAsync();

    private void Server_Click(object sender, RoutedEventArgs e)
    {
        if (AnnouncementCenter.Can(PermissionOperation.Edit))
            new AnnouncementMediaServerWindow { Owner = this }.ShowDialog();
    }

    private async void ListGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var row = Selected;
        if (row == null) return;
        var request = ++_audienceRequest;
        try
        {
            var users = await _service.GetAudienceAsync(row.Item.Id);
            if (request != _audienceRequest) return;   // another row was selected meanwhile

            ReadersList.ItemsSource = users
                .OrderBy(x => x.ReadDate != null).ThenBy(x => x.UserName)
                .Select(x => new ReaderRow(x.UserName,
                    x.ReadDate?.ToString("d/M/yyyy h:mm tt", CultureInfo.InvariantCulture) ?? UiText.T("لم يقرأ", "Not read"),
                    x.ReadDate != null ? ReadBrush : UnreadBrush))
                .ToList();
            var read = users.Count(x => x.ReadDate != null);
            ReadSummary.Text = UiText.T($"قرأه {read} من {users.Count}", $"Read by {read} of {users.Count}");
        }
        catch (Exception ex)
        {
            ReadSummary.Text = ex.Message;
        }
    }

    private static readonly Brush ReadBrush = new SolidColorBrush(Color.FromRgb(0x1E, 0x8A, 0x4C));
    private static readonly Brush UnreadBrush = new SolidColorBrush(Color.FromRgb(0xD6, 0x45, 0x45));

    private sealed record ReaderRow(string UserName, string StateText, Brush Tint);

    private sealed class ManageRow(AnnouncementItem item, string audienceText)
    {
        public AnnouncementItem Item { get; } = item;
        public string Title => Item.Title;
        public string TemplateText { get; } = AnnouncementLook.For(item.Template).Label;
        public string AudienceText { get; } = audienceText;
        public string FromText => Item.StartDate.ToString("d/M/yyyy", CultureInfo.InvariantCulture);
        public string ToText => Item.EndDate?.ToString("d/M/yyyy", CultureInfo.InvariantCulture) ?? UiText.T("مفتوح", "Open");
        public string StateText => Item.StartDate > DateTime.Now ? UiText.T("مجدول", "Scheduled")
            : Item.EndDate < DateTime.Now ? UiText.T("منتهٍ", "Ended")
            : UiText.T("ساري", "Running");
        public int ReadCount => Item.ReadCount;
    }
}
