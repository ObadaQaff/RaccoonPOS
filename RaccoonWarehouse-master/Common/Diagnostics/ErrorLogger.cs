using System.IO;
using System.Text;

namespace RaccoonWarehouse.Common.Diagnostics;

public static class ErrorLogger
{
    private static readonly object SyncRoot = new();

    public static void Log(string module, string operation, Exception exception)
    {
        try
        {
            var logDirectory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "RaccoonWarehouse");
            Directory.CreateDirectory(logDirectory);

            var entry = new StringBuilder()
                .AppendLine("========================================")
                .AppendLine($"Date: {DateTime.Now:yyyy-MM-dd HH:mm:ss}")
                .AppendLine($"Module: {module}")
                .AppendLine($"Operation: {operation}")
                .AppendLine(exception.ToString())
                .ToString();

            lock (SyncRoot)
            {
                File.AppendAllText(Path.Combine(logDirectory, "application-errors.log"), entry, Encoding.UTF8);
            }
        }
        catch
        {
            // Diagnostics must never interrupt the original operation.
        }
    }
}
