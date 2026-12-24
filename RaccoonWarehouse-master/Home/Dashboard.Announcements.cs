using RaccoonWarehouse.Announcements;

namespace RaccoonWarehouse
{
    /// <summary>Announcements: starts the refresh and shows the important ones once after sign-in.
    /// The list itself is the strip inside the work pages.</summary>
    public partial class Dashboard
    {
        private async Task StartAnnouncementsAsync()
        {
            AnnouncementCenter.Start();
            await AnnouncementCenter.ShowImportantAsync(this);
        }
    }
}
