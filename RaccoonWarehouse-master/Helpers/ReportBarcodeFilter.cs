using RaccoonWarehouse.Application.Service.Stocks;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace RaccoonWarehouse.Helpers
{
    /// <summary>
    /// Shared barcode filter for report screens that filter already-loaded rows.
    /// Matches the main barcode text immediately, and in the background resolves
    /// alternate / extra unit barcodes (normalized like the POS) to product ids,
    /// then asks the screen to re-apply its filters.
    /// </summary>
    public sealed class ReportBarcodeFilter
    {
        private readonly IStockReportService _reports;
        private CancellationTokenSource? _cts;
        private string _resolvedText = string.Empty;
        private string? _pendingText;
        private HashSet<int> _productIds = new();

        public ReportBarcodeFilter(IStockReportService reports)
        {
            _reports = reports;
        }

        /// <summary>Starts resolving <paramref name="text"/> if it changed; calls <paramref name="reapply"/> when done.</summary>
        public void EnsureCurrent(string? text, Action reapply)
        {
            var term = (text ?? string.Empty).Trim();
            if (term == _resolvedText || term == _pendingText)
                return;

            _ = ResolveAsync(term, reapply);
        }

        /// <summary>True when the text is empty, any code contains it, or the product owns a matching barcode.</summary>
        public bool Matches(string? text, int productId, params string?[] codes)
        {
            var term = (text ?? string.Empty).Trim();
            if (term.Length == 0)
                return true;

            if (codes.Any(code => !string.IsNullOrEmpty(code) && code.Contains(term, StringComparison.OrdinalIgnoreCase)))
                return true;

            return term == _resolvedText && _productIds.Contains(productId);
        }

        private async Task ResolveAsync(string term, Action reapply)
        {
            _cts?.Cancel();
            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            _pendingText = term;

            if (term.Length == 0)
            {
                _resolvedText = string.Empty;
                _productIds = new HashSet<int>();
                _pendingText = null;
                return;
            }

            HashSet<int> ids;
            try
            {
                await Task.Delay(250, token);
                ids = await _reports.FindProductIdsByBarcodeAsync(term);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch
            {
                // Lookup failed (e.g. busy context): fall back to main-barcode matching only.
                ids = new HashSet<int>();
            }

            if (token.IsCancellationRequested)
                return;

            _resolvedText = term;
            _productIds = ids;
            _pendingText = null;
            reapply();
        }
    }
}
