using System;
using System.Diagnostics;
using System.IO;

namespace RaccoonWarehouse.Application.Service.Sales
{
    public static class PosPerformanceLogger
    {
        private static readonly object Sync = new();

        public static string LogFilePath { get; } = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ROCCOPOS",
            "Logs",
            "pos-performance.log");

        public static void Write(string operation, long stepMilliseconds, long totalMilliseconds)
            => Append(LogFilePath, $"{operation}\tstep_ms={stepMilliseconds}\ttotal_ms={totalMilliseconds}");

        [Conditional("DEBUG")]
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
