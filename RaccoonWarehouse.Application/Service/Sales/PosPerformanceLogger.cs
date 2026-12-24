using System;
using System.Diagnostics;
using System.IO;

namespace RaccoonWarehouse.Application.Service.Sales
{
    public static class PosPerformanceLogger
    {
        private const long MaxLogFileBytes = 10L * 1024 * 1024;
        private static readonly object Sync = new();

        public static string LogFilePath { get; } = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ROCCOPOS",
            "Logs",
            "pos-performance.log");

        public static void Write(string operation, long stepMilliseconds, long totalMilliseconds)
            => Append(LogFilePath, $"{operation}\tstep_ms={stepMilliseconds}\ttotal_ms={totalMilliseconds}");

        public static void WriteCheckoutFailure(string stage, string? message, string? details = null)
        {
            var logPath = Path.Combine(Path.GetDirectoryName(LogFilePath)!, "pos-checkout-failures.log");
            Append(logPath, $"{stage}\tmessage={message}\t{details}");
        }

        public static void WriteQuantityTrace(
            string stage, int productId, int productUnitId, decimal quantity,
            decimal baseQuantity, decimal quantityPerUnit, FormattableString? details = null)
        {
            var scale = (decimal.GetBits(quantity)[3] >> 16) & 0xFF;
            var quantities = FormattableString.Invariant(
                $"{stage}\tproduct_id={productId}\tproduct_unit_id={productUnitId}\tquantity={quantity}\tscale={scale}\tbase_quantity={baseQuantity}\tfactor={quantityPerUnit}");
            var logPath = Path.Combine(Path.GetDirectoryName(LogFilePath)!, "pos-quantity-trace.log");
            Append(logPath, details == null ? quantities : $"{quantities}\t{FormattableString.Invariant(details)}");
        }

        private static void Append(string logFilePath, string message)
        {
            try
            {
                lock (Sync)
                {
                    var directory = Path.GetDirectoryName(logFilePath);
                    if (!string.IsNullOrWhiteSpace(directory))
                        Directory.CreateDirectory(directory);

                    // Keep one previous generation (.old) so the logs never grow without bound.
                    var info = new FileInfo(logFilePath);
                    if (info.Exists && info.Length > MaxLogFileBytes)
                        File.Move(logFilePath, logFilePath + ".old", overwrite: true);

                    File.AppendAllText(
                        logFilePath,
                        $"{DateTimeOffset.Now:O}\t{message}{Environment.NewLine}");
                }
            }
            catch
            {
                // Performance diagnostics must never interrupt invoice creation.
            }
        }
    }
}
