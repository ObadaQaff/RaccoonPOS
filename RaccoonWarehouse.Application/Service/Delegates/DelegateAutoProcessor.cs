using Microsoft.Extensions.DependencyInjection;

namespace RaccoonWarehouse.Application.Service.Delegates
{
    /// <summary>
    /// Approves field orders automatically when the delegate settings say "auto within limits".
    /// Runs every minute after login; does nothing in manual approval mode.
    /// </summary>
    public sealed class DelegateAutoProcessor
    {
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly CancellationTokenSource _cancellation = new();
        private Task? _loop;

        public DelegateAutoProcessor(IServiceScopeFactory scopeFactory)
        {
            _scopeFactory = scopeFactory;
        }

        public void Start() => _loop ??= Task.Run(LoopAsync);

        private async Task LoopAsync()
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
            while (await timer.WaitForNextTickAsync(_cancellation.Token))
            {
                try
                {
                    using var scope = _scopeFactory.CreateScope();
                    await scope.ServiceProvider.GetRequiredService<IDelegateOperationsService>().ProcessAutomaticApprovalsAsync();
                }
                catch
                {
                    // Tables may not exist yet (SQL not applied) or the database is busy; the next minute retries.
                }
            }
        }
    }
}
