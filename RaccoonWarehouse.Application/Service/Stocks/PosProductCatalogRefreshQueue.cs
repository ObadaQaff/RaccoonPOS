using Microsoft.Extensions.DependencyInjection;
using Microsoft.Data.SqlClient;
using RaccoonWarehouse.Core.Interface;
using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace RaccoonWarehouse.Application.Service.Stocks
{
    public interface IPosProductCatalogRefreshQueue
    {
        void Enqueue(IEnumerable<int> productIds, bool refreshStockSummary = false);
        Task RefreshNowAsync(IEnumerable<int> productIds, bool refreshStockSummary = false);
    }

    /// <summary>
    /// Refreshes only products touched by stock changes after the owning workflow
    /// has committed. A fresh scope is used so the refresh never shares a DbContext
    /// with the invoice or stock transaction.
    /// </summary>
    public sealed class PosProductCatalogRefreshQueue : IPosProductCatalogRefreshQueue
    {
        private const int MaxDeadlockRetries = 3;

        public static event Action<IReadOnlyList<int>>? CatalogRefreshed;

        private static void NotifyCatalogRefreshed(IReadOnlyList<int> productIds)
        {
            var handlers = CatalogRefreshed;
            if (handlers == null)
                return;

            foreach (Action<IReadOnlyList<int>> handler in handlers.GetInvocationList())
            {
                try
                {
                    handler(productIds);
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[POS catalog notification] {ex}");
                }
            }
        }

        private readonly IServiceScopeFactory _scopeFactory;
        private const int BatchSize = 64;
        private static readonly Meter Metrics = new("ROCCOPOS.PosCatalog");
        private static readonly Histogram<int> QueueDepth = Metrics.CreateHistogram<int>("pos.catalog.pending.products");
        private static readonly Histogram<double> QueueWait = Metrics.CreateHistogram<double>("pos.catalog.queue.wait", "ms");
        private readonly Queue<int> _order = new();
        private readonly Dictionary<int, RefreshRequest> _pending = new();
        private readonly object _workerLock = new();
        private bool _running;

        public PosProductCatalogRefreshQueue(IServiceScopeFactory scopeFactory)
        {
            _scopeFactory = scopeFactory;
        }

        public void Enqueue(IEnumerable<int> productIds, bool refreshStockSummary = false)
        {
            var ids = productIds.Where(id => id > 0).Distinct().ToArray();
            if (ids.Length == 0)
                return;

            int depth;
            lock (_workerLock)
            {
                foreach (var id in ids)
                {
                    if (_pending.TryGetValue(id, out var pending))
                    {
                        if (refreshStockSummary && !pending.RefreshStockSummary)
                            _pending[id] = pending with { RefreshStockSummary = true };
                        continue;
                    }
                    _pending.Add(id, new RefreshRequest(Stopwatch.GetTimestamp(), refreshStockSummary));
                    _order.Enqueue(id);
                }
                depth = _order.Count;
                if (!_running)
                {
                    _running = true;
                    _ = Task.Run(ProcessLoopAsync);
                }
            }
            QueueDepth.Record(depth);
        }

        public async Task RefreshNowAsync(IEnumerable<int> productIds, bool refreshStockSummary = false)
        {
            var ids = productIds
                .Where(id => id > 0)
                .Distinct()
                .ToList();

            if (ids.Count == 0)
                return;

            await RefreshBatchAsync(ids, refreshStockSummary);
        }

        private async Task ProcessLoopAsync()
        {
            while (true)
            {
                var productIds = new List<int>(BatchSize);
                bool refreshStockSummary = false;
                long oldest;
                lock (_workerLock)
                {
                    if (_order.Count == 0)
                    {
                        _running = false;
                        return;
                    }
                    oldest = _pending[_order.Peek()].Timestamp;
                    while (productIds.Count < BatchSize && _order.TryDequeue(out var id))
                    {
                        _pending.Remove(id, out var request);
                        productIds.Add(id);
                        refreshStockSummary |= request.RefreshStockSummary;
                    }
                }
                QueueWait.Record(Stopwatch.GetElapsedTime(oldest).TotalMilliseconds);
                await RefreshBatchAsync(productIds, refreshStockSummary);
            }
        }

        private async Task RefreshBatchAsync(IReadOnlyCollection<int> productIds, bool refreshStockSummary)
        {
            for (var attempt = 0; attempt <= MaxDeadlockRetries; attempt++)
            {
                try
                {
                    using var scope = _scopeFactory.CreateScope();
                    if (refreshStockSummary)
                    {
                        var stockService = scope.ServiceProvider.GetRequiredService<IStockService>();
                        await stockService.RefreshStockSummariesAsync(productIds);
                    }

                    var catalogService = scope.ServiceProvider.GetRequiredService<IPosProductCatalogService>();
                    await catalogService.RefreshProductsAsync(productIds);
                    await scope.ServiceProvider.GetRequiredService<IUOW>().CommitAsync();
                    NotifyCatalogRefreshed(productIds.ToList());
                    return;
                }
                catch (SqlException ex) when (ex.Number == 1205 && attempt < MaxDeadlockRetries)
                {
                    var delay = TimeSpan.FromMilliseconds(200 * (attempt + 1));
                    Debug.WriteLine($"[POS catalog refresh] Deadlock detected; retry {attempt + 1}/{MaxDeadlockRetries} after {delay.TotalMilliseconds:0} ms.");
                    await Task.Delay(delay);
                }
                catch (Exception ex)
                {
                    // The stock and invoice transaction has already completed. Keep the
                    // failure isolated so a cache refresh cannot make a saved invoice fail.
                    Debug.WriteLine($"[POS catalog refresh] {ex}");
                    return;
                }
            }
        }

        private readonly record struct RefreshRequest(long Timestamp, bool RefreshStockSummary);
    }
}
