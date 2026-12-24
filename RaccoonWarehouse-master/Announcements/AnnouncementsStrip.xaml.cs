using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using RaccoonWarehouse.Domain.Announcements;
using RaccoonWarehouse.Helpers.Localization;

namespace RaccoonWarehouse.Announcements;

/// <summary>The announcements card on the work pages: the newest three, unread first.
/// Hidden when there is nothing to show, so the page looks as it did before.</summary>
public partial class AnnouncementsStrip : UserControl
{
    private const int MaxShown = 3;

    public AnnouncementsStrip()
    {
        InitializeComponent();
        TitleText.Text = UiText.T("الإعلانات", "Announcements");
        ManageText.Text = UiText.T("إدارة", "Manage");
        EmptyText.Text = UiText.T("لا توجد إعلانات حالياً. اضغط «إدارة» لنشر إعلان.", "No announcements yet. Choose Manage to publish one.");
        Loaded += async (_, _) =>
        {
            AnnouncementCenter.Refreshed -= Center_Refreshed;
            AnnouncementCenter.Refreshed += Center_Refreshed;
            await AnnouncementCenter.RefreshAsync();
        };
        Unloaded += (_, _) => AnnouncementCenter.Refreshed -= Center_Refreshed;
    }

    private void Center_Refreshed(object? sender, EventArgs e)
    {
        var items = AnnouncementCenter.Items;
        // Whoever can publish always sees the card, or the first announcement could never be written.
        var canManage = AnnouncementCenter.Can(RaccoonWarehouse.Domain.Enums.PermissionOperation.View);
        Visibility = items.Count == 0 && !canManage ? Visibility.Collapsed : Visibility.Visible;
        ManageText.Visibility = canManage ? Visibility.Visible : Visibility.Collapsed;
        EmptyText.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        AllText.Visibility = items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (items.Count == 0)
        {
            List.ItemsSource = null;
            UnreadBadge.Visibility = Visibility.Collapsed;
            return;
        }

        List.ItemsSource = items
            .OrderBy(x => x.IsRead).ThenByDescending(x => x.IsPinned).ThenByDescending(x => x.StartDate)
            .Take(MaxShown)
            .Select(x =>
            {
                var look = AnnouncementLook.For(x.Template);
                return new StripRow(x.Title, look.Label, look.Tint, look.Soft,
                    x.StartDate.ToString("d/M/yyyy", CultureInfo.InvariantCulture),
                    x.IsRead ? FontWeights.Normal : FontWeights.Bold,
                    // Segoe MDL2: a speaker for audio, a camera for video or a video link.
                    x.MediaKind == AnnouncementMediaKind.Audio ? "\uE767"
                        : x.MediaKind == AnnouncementMediaKind.Video || !string.IsNullOrWhiteSpace(x.MediaUrl) ? "\uE714"
                        : string.Empty);
            })
            .ToList();

        var unread = AnnouncementCenter.Unread;
        UnreadText.Text = unread > 99 ? "99+" : unread.ToString(CultureInfo.InvariantCulture);
        UnreadBadge.Visibility = unread > 0 ? Visibility.Visible : Visibility.Collapsed;
        AllText.Text = UiText.T($"عرض الكل ({items.Count})", $"View all ({items.Count})");
    }

    private void Open_Click(object sender, MouseButtonEventArgs e) => AnnouncementCenter.ShowBoard();

    private void Manage_Click(object sender, MouseButtonEventArgs e) => AnnouncementCenter.ShowManage();

    private sealed record StripRow(string Title, string TemplateText, Brush Tint, Brush Soft, string DateText, FontWeight TitleWeight, string MediaGlyph);
}
