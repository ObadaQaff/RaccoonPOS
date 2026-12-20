using Microsoft.Extensions.DependencyInjection;
using System;
using System.Threading.Tasks;
using System.Windows;

namespace RaccoonWarehouse.Navigation
{
    /// <summary>
    /// Creates a window inside its own DI scope, so it gets its own ApplicationDbContext
    /// instead of the single context that lives in the root provider.
    /// The scope is disposed when the window closes; the window must be shown (Show/ShowDialog).
    /// </summary>
    public static class ScopedWindowFactory
    {
        public static T Create<T>() where T : Window
            => (T)Create(typeof(T));

        public static Window Create(Type windowType)
        {
            var app = (App)System.Windows.Application.Current;
            var scope = app.ServiceProvider.GetRequiredService<IServiceScopeFactory>().CreateAsyncScope();

            try
            {
                if (scope.ServiceProvider.GetRequiredService(windowType) is not Window window)
                    throw new InvalidOperationException($"Registered service '{windowType.FullName}' is not a WPF Window.");

                // Deferred: queries started just before the window closed (e.g. the old dashboard
                // refreshing on user switch) must finish before the DbContext/connection is disposed.
                window.Closed += async (_, __) =>
                {
                    await Task.Delay(TimeSpan.FromSeconds(30));
                    await scope.DisposeAsync();
                };
                return window;
            }
            catch
            {
                scope.Dispose();
                throw;
            }
        }
    }
}
