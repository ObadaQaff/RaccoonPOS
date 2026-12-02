using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace RaccoonWarehouse.Common.Loading
{
    using System.Windows;

    public class LoadingService : ILoadingService
    {
        private LoadingWindow_v2? _window;

        public void Show()
        {
            RunOnDispatcher(() =>
            {
                if (_window == null)
                {
                    _window = new LoadingWindow_v2();
                    _window.Show();
                }
            });
        }

        public void Hide()
        {
            RunOnDispatcher(() =>
            {
                _window?.Close();
                _window = null;
            });
        }

        public void UpdateProgress(int progress, string? message = null, string? hint = null)
        {
            RunOnDispatcher(() =>
            {
                if (_window == null)
                {
                    return;
                }

                var value = Math.Clamp(progress, 0, 100);
                _window.LoadingProgressBar.Value = value;

                if (!string.IsNullOrWhiteSpace(message))
                {
                    _window.MessageText.Text = message;
                }

                if (!string.IsNullOrWhiteSpace(hint))
                {
                    _window.HintText.Text = hint;
                    _window.HintText.Visibility = Visibility.Visible;
                }
            });
        }

        private static void RunOnDispatcher(Action action)
        {
            try
            {
                var application = Application.Current;
                var dispatcher = application?.Dispatcher;
                if (dispatcher == null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
                    return;

                if (dispatcher.CheckAccess())
                    action();
                else
                    dispatcher.Invoke(action);
            }
            catch (InvalidOperationException)
            {
                // The application may be closing while a background operation
                // reaches its finally block. Loading UI must not mask the real
                // operation error during shutdown.
            }
        }
    }


    public interface ILoadingService
    {
        void Show();
        void Hide();
        void UpdateProgress(int progress, string? message = null, string? hint = null);
    }



}
