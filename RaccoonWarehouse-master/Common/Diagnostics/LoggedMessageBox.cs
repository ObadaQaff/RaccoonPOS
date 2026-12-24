using System.IO;
using System.Text;
using System.Windows;

namespace RaccoonWarehouse.Common.Diagnostics;

/// <summary>
/// Drop-in replacement for <see cref="MessageBox"/> that records every message shown to the
/// user (caption, text, and the answer) in %LOCALAPPDATA%\RaccoonWarehouse\Logs\messages-yyyy-MM-dd.log.
/// Use it through a file-level alias: using MessageBox = RaccoonWarehouse.Common.Diagnostics.LoggedMessageBox;
/// </summary>
public static class LoggedMessageBox
{
    private static readonly object SyncRoot = new();

    public static MessageBoxResult Show(string messageBoxText)
        => Log(messageBoxText, null, MessageBox.Show(messageBoxText));

    public static MessageBoxResult Show(string messageBoxText, string caption)
        => Log(messageBoxText, caption, MessageBox.Show(messageBoxText, caption));

    public static MessageBoxResult Show(string messageBoxText, string caption, MessageBoxButton button)
        => Log(messageBoxText, caption, MessageBox.Show(messageBoxText, caption, button));

    public static MessageBoxResult Show(string messageBoxText, string caption, MessageBoxButton button, MessageBoxImage icon)
        => Log(messageBoxText, caption, MessageBox.Show(messageBoxText, caption, button, icon));

    public static MessageBoxResult Show(string messageBoxText, string caption, MessageBoxButton button, MessageBoxImage icon, MessageBoxResult defaultResult)
        => Log(messageBoxText, caption, MessageBox.Show(messageBoxText, caption, button, icon, defaultResult));

    public static MessageBoxResult Show(string messageBoxText, string caption, MessageBoxButton button, MessageBoxImage icon, MessageBoxResult defaultResult, MessageBoxOptions options)
        => Log(messageBoxText, caption, MessageBox.Show(messageBoxText, caption, button, icon, defaultResult, options));

    public static MessageBoxResult Show(Window owner, string messageBoxText)
        => Log(messageBoxText, null, MessageBox.Show(owner, messageBoxText));

    public static MessageBoxResult Show(Window owner, string messageBoxText, string caption)
        => Log(messageBoxText, caption, MessageBox.Show(owner, messageBoxText, caption));

    public static MessageBoxResult Show(Window owner, string messageBoxText, string caption, MessageBoxButton button)
        => Log(messageBoxText, caption, MessageBox.Show(owner, messageBoxText, caption, button));

    public static MessageBoxResult Show(Window owner, string messageBoxText, string caption, MessageBoxButton button, MessageBoxImage icon)
        => Log(messageBoxText, caption, MessageBox.Show(owner, messageBoxText, caption, button, icon));

    public static MessageBoxResult Show(Window owner, string messageBoxText, string caption, MessageBoxButton button, MessageBoxImage icon, MessageBoxResult defaultResult)
        => Log(messageBoxText, caption, MessageBox.Show(owner, messageBoxText, caption, button, icon, defaultResult));

    public static MessageBoxResult Show(Window owner, string messageBoxText, string caption, MessageBoxButton button, MessageBoxImage icon, MessageBoxResult defaultResult, MessageBoxOptions options)
        => Log(messageBoxText, caption, MessageBox.Show(owner, messageBoxText, caption, button, icon, defaultResult, options));

    private static MessageBoxResult Log(string? text, string? caption, MessageBoxResult result)
    {
        try
        {
            var directory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "RaccoonWarehouse",
                "Logs");
            Directory.CreateDirectory(directory);

            var entry = new StringBuilder()
                .AppendLine("========================================")
                .AppendLine($"Date: {DateTime.Now:yyyy-MM-dd hh:mm:ss tt}")
                .AppendLine($"Caption: {caption ?? "-"}")
                .AppendLine($"Answer: {result}")
                .AppendLine($"Text: {text}")
                .ToString();

            lock (SyncRoot)
            {
                File.AppendAllText(
                    Path.Combine(directory, $"messages-{DateTime.Now:yyyy-MM-dd}.log"),
                    entry,
                    Encoding.UTF8);
            }
        }
        catch
        {
            // Diagnostics must never interrupt the original operation.
        }

        return result;
    }
}
