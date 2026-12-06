using System.IO;
using System.IO.Compression;
using System.Drawing;
using System.Text;
using System.Windows;

internal static class Program
{
    private static readonly byte[] PayloadMarker = Encoding.ASCII.GetBytes("ROCCOPOS_SETUP_PAYLOAD_V1");

    [STAThread]
    private static void Main()
    {
        try
        {
            var payload = ReadPayload();
            var targetDirectory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "The System");

            Directory.CreateDirectory(targetDirectory);
            using var payloadStream = new MemoryStream(payload, writable: false);
            ZipFile.ExtractToDirectory(payloadStream, targetDirectory, overwriteFiles: true);

            var applicationPath = Path.Combine(targetDirectory, "The System.exe");
            if (!File.Exists(applicationPath))
                throw new FileNotFoundException("The installed application was not found.", applicationPath);

            CreateDesktopShortcut(targetDirectory, applicationPath);

            System.Windows.MessageBox.Show(
                "The System was installed successfully.\nتم تثبيت The System بنجاح.",
                "The System Setup",
                MessageBoxButton.OK,
                MessageBoxImage.Information);

            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = applicationPath,
                WorkingDirectory = targetDirectory,
                UseShellExecute = true
            });
        }
        catch (Exception exception)
        {
            System.Windows.MessageBox.Show(
                $"Setup failed / فشل التثبيت:\n{exception.Message}",
                "The System Setup",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private static void CreateDesktopShortcut(string targetDirectory, string applicationPath)
    {
        var desktopDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        if (string.IsNullOrWhiteSpace(desktopDirectory))
            return;

        var logoPath = Path.Combine(targetDirectory, "Assets", "logo.jpg");
        var iconPath = Path.Combine(targetDirectory, "Assets", "The System.ico");
        var shortcutPath = Path.Combine(desktopDirectory, "The System.lnk");

        string iconLocation = applicationPath;
        if (File.Exists(logoPath))
        {
            try
            {
                CreateIconFromLogo(logoPath, iconPath);
                iconLocation = iconPath;
            }
            catch
            {
                // A missing/invalid logo must not prevent the application from being installed.
            }
        }

        var shellType = Type.GetTypeFromProgID("WScript.Shell")
            ?? throw new InvalidOperationException("Windows Script Host is unavailable.");
        dynamic shell = Activator.CreateInstance(shellType)
            ?? throw new InvalidOperationException("Windows Script Host could not be created.");
        dynamic shortcut = shell.CreateShortcut(shortcutPath);
        shortcut.TargetPath = applicationPath;
        shortcut.WorkingDirectory = targetDirectory;
        shortcut.IconLocation = $"{iconLocation},0";
        shortcut.Description = "The System / النظام";
        shortcut.Save();
    }

    private static void CreateIconFromLogo(string logoPath, string iconPath)
    {
        using var bitmap = new Bitmap(logoPath);
        using var resized = new Bitmap(256, 256);
        using (var graphics = Graphics.FromImage(resized))
        {
            graphics.Clear(Color.Transparent);
            graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            graphics.DrawImage(bitmap, new Rectangle(0, 0, resized.Width, resized.Height));
        }

        using var icon = Icon.FromHandle(resized.GetHicon());
        using var stream = File.Create(iconPath);
        icon.Save(stream);
    }

    private static byte[] ReadPayload()
    {
        var installerPath = Environment.ProcessPath
            ?? throw new InvalidOperationException("The installer path could not be determined.");
        var bytes = File.ReadAllBytes(installerPath);
        var trailerLength = sizeof(long) + PayloadMarker.Length;
        if (bytes.Length <= trailerLength)
            throw new InvalidDataException("This setup file does not contain an embedded application payload.");

        var markerStart = bytes.Length - PayloadMarker.Length;
        if (!bytes.AsSpan(markerStart).SequenceEqual(PayloadMarker))
            throw new InvalidDataException("The setup payload marker is missing or invalid.");

        var lengthStart = markerStart - sizeof(long);
        var payloadLength = BitConverter.ToInt64(bytes, lengthStart);
        var payloadStart = lengthStart - payloadLength;
        if (payloadLength <= 0 || payloadStart < 0 || payloadStart > lengthStart)
            throw new InvalidDataException("The embedded application payload length is invalid.");

        var payload = new byte[payloadLength];
        Buffer.BlockCopy(bytes, (int)payloadStart, payload, 0, (int)payloadLength);
        return payload;
    }
}
