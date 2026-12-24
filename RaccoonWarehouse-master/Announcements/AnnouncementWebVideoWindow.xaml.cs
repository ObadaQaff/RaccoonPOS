using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using Microsoft.Web.WebView2.Core;
using RaccoonWarehouse.Helpers.Localization;

namespace RaccoonWarehouse.Announcements;

/// <summary>Plays the YouTube video of one announcement inside the application.</summary>
public partial class AnnouncementWebVideoWindow : Window
{
    private readonly string _link;

    public AnnouncementWebVideoWindow(string videoId, string link, string title)
    {
        _link = link;
        InitializeComponent();
        Title = title;
        BrowserText.Text = UiText.T("فتح في المتصفح", "Open in the browser");
        Loaded += async (_, _) => await StartAsync(videoId);
        Closed += (_, _) => Web.Dispose();
    }

    private async Task StartAsync(string videoId)
    {
        try
        {
            // The built-in browser keeps its files beside the application's other local files, never in Program Files.
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "RaccoonWarehouse", "webview");
            await Web.EnsureCoreWebView2Async(await CoreWebView2Environment.CreateAsync(null, folder));
            // The video stays in this window: no pop-ups, no other pages opened from it.
            Web.CoreWebView2.NewWindowRequested += (_, e) => e.Handled = true;
            // YouTube refuses the embedded player when the request does not say where it comes from.
            var request = Web.CoreWebView2.Environment.CreateWebResourceRequest(
                $"https://www.youtube.com/embed/{videoId}?autoplay=1&rel=0", "GET", null,
                "Referer: https://www.youtube.com/\r\n");
            Web.CoreWebView2.NavigateWithWebResourceRequest(request);
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"Announcement web video failed: {ex.Message}");
            Web.Visibility = Visibility.Collapsed;
            ErrorText.Text = UiText.T("تعذّر تشغيل الفيديو داخل التطبيق على هذا الجهاز. اضغط «فتح في المتصفح».",
                "The video could not be played inside the application on this computer. Choose Open in the browser.");
            ErrorText.Visibility = Visibility.Visible;
        }
    }

    private void Browser_Click(object sender, MouseButtonEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(_link) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"Announcement link failed: {ex.Message}");
        }
    }
}
