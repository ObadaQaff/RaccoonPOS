using System.Net.Http;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using RaccoonWarehouse.Application.Service.Announcements;
using RaccoonWarehouse.Helpers.Localization;

namespace RaccoonWarehouse.Announcements;

/// <summary>Links the program to the dashboard server that keeps the announcement videos.</summary>
public partial class AnnouncementMediaServerWindow : Window
{
    private readonly IAnnouncementMediaServer _server;

    public AnnouncementMediaServerWindow()
    {
        _server = ((App)System.Windows.Application.Current).ServiceProvider.GetRequiredService<IAnnouncementMediaServer>();
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            try
            {
                var saved = await _server.GetSettingsAsync(refresh: true);
                UrlBox.Text = saved.Url;
                KeyBox.Password = saved.Key;
                StateText.Text = saved.IsSet
                    ? UsageText(await _server.GetUsageAsync(saved))
                    : UiText.T("غير مربوط: الفيديو يُحفظ في قاعدة البيانات.", "Not linked: videos are kept in the database.");
            }
            catch (Exception ex)
            {
                StateText.Text = Readable(ex);
            }
        };
    }

    // Saved only after the dashboard accepts the key, so a wrong address never breaks publishing.
    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        var settings = new AnnouncementMediaServerSettings(UrlBox.Text.Trim(), KeyBox.Password.Trim());
        try
        {
            SaveButton.IsEnabled = false;
            StateText.Text = UiText.T("جارٍ الاختبار...", "Testing...");
            var usage = await _server.GetUsageAsync(settings);
            await _server.SaveSettingsAsync(settings.Url, settings.Key);
            StateText.Text = UiText.T("تم الحفظ. ", "Saved. ") + UsageText(usage);
        }
        catch (Exception ex)
        {
            StateText.Text = Readable(ex);
        }
        finally
        {
            SaveButton.IsEnabled = true;
        }
    }

    private async void Clear_Click(object sender, RoutedEventArgs e)
    {
        var answer = MessageBox.Show(this,
            UiText.T("إلغاء الربط؟ الفيديوهات الجديدة ستُحفظ في قاعدة البيانات (حتى 25 ميجا). الفيديوهات المرفوعة سابقاً تبقى تعمل.",
                "Remove the link? New videos will be kept in the database (up to 25 MB). Videos uploaded earlier keep working."),
            UiText.T("تأكيد", "Confirm"), MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;
        try
        {
            await _server.SaveSettingsAsync(string.Empty, string.Empty);
            UrlBox.Text = string.Empty;
            KeyBox.Password = string.Empty;
            StateText.Text = UiText.T("أُلغي الربط.", "The link was removed.");
        }
        catch (Exception ex)
        {
            StateText.Text = Readable(ex);
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private static string UsageText(AnnouncementMediaUsage usage) => UiText.T(
        $"مربوط. المستعمل {usage.Bytes / 1048576.0:0.#} ميجا من {usage.MaxTotalBytes / 1048576.0:0} في {usage.Files} ملف.",
        $"Linked. {usage.Bytes / 1048576.0:0.#} MB of {usage.MaxTotalBytes / 1048576.0:0} used in {usage.Files} files.");

    private static string Readable(Exception ex) => ex is HttpRequestException or TaskCanceledException
        ? UiText.T("تعذّر الاتصال بالداشبورد. تأكد من العنوان ومن الإنترنت.", "The dashboard could not be reached. Check the address and the internet connection.")
        : ex.Message;
}
