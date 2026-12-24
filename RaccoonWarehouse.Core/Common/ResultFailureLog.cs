using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace RaccoonWarehouse.Core.Common
{
    /// <summary>
    /// Records every rejected operation (Result.Fail) that carries no exception, with the method
    /// that rejected it, in %LOCALAPPDATA%\RaccoonWarehouse\Logs\rejections-yyyy-MM-dd.log.
    /// </summary>
    internal static class ResultFailureLog
    {
        private const long MaxFileBytes = 20L * 1024 * 1024;
        private static readonly object SyncRoot = new();

        public static void Write(string? message, IEnumerable<string>? errors)
        {
            try
            {
                // Frame 0 = Write, 1 = Result.Fail, 2 = the method that rejected the operation.
                var method = new StackFrame(2, false).GetMethod();
                var source = method == null
                    ? "-"
                    : $"{method.DeclaringType?.FullName}.{method.Name}";

                var directory = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "RaccoonWarehouse",
                    "Logs");
                var path = Path.Combine(directory, $"rejections-{DateTime.Now:yyyy-MM-dd}.log");

                var line = new StringBuilder()
                    .Append(DateTime.Now.ToString("yyyy-MM-dd hh:mm:ss tt"))
                    .Append('\t').Append(source)
                    .Append('\t').Append((message ?? "-").Replace("\r", " ").Replace("\n", " "));
                if (errors != null)
                {
                    var joined = string.Join(" | ", errors);
                    if (joined.Length > 0)
                        line.Append('\t').Append("errors=").Append(joined.Replace("\r", " ").Replace("\n", " "));
                }
                line.AppendLine();

                lock (SyncRoot)
                {
                    Directory.CreateDirectory(directory);
                    var info = new FileInfo(path);
                    if (info.Exists && info.Length > MaxFileBytes)
                        return;

                    File.AppendAllText(path, line.ToString(), Encoding.UTF8);
                }
            }
            catch
            {
                // Diagnostics must never interrupt the original operation.
            }
        }
    }
}
