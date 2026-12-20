using Microsoft.Extensions.DependencyInjection;
using RaccoonWarehouse.Common.Loading;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;

namespace RaccoonWarehouse.Helpers;

/// <summary>
/// Runs a load or an action while the window ignores the mouse and keyboard, so the user cannot click
/// something else meanwhile. If the work takes longer than <see cref="ShowDelay"/>, the shared loading window
/// appears too (fast loads do not flash it). Nested or overlapping calls are counted: the window is released
/// and the loading window hidden only when the last one ends, whatever the outcome.
/// Wrap the database calls only, not code that shows a MessageBox (the loading window stays on top of it).
/// Usage: <c>var rows = await BusyGuard.RunAsync(this, () => _service.GetRowsAsync());</c>
/// </summary>
public static class BusyGuard
{
    public static readonly TimeSpan ShowDelay = TimeSpan.FromMilliseconds(300);

    private static readonly Dictionary<Window, int> BusyWindows = new();
    private static int _loadingCount;
    private static bool _loadingShown;

    public static async Task RunAsync(Window owner, Func<Task> work)
    {
        Enter(owner);
        try
        {
            await work();
        }
        finally
        {
            Leave(owner);
        }
    }

    public static async Task<T> RunAsync<T>(Window owner, Func<Task<T>> work)
    {
        Enter(owner);
        try
        {
            return await work();
        }
        finally
        {
            Leave(owner);
        }
    }

    public static bool IsBusy(Window owner) => BusyWindows.ContainsKey(owner);

    private static void Enter(Window owner)
    {
        if (BusyWindows.TryGetValue(owner, out var count))
        {
            BusyWindows[owner] = count + 1;
        }
        else
        {
            BusyWindows[owner] = 1;
            Block(owner);
        }

        _loadingCount++;
        if (_loadingCount == 1)
            _ = ShowLoadingLaterAsync();
    }

    private static void Leave(Window owner)
    {
        if (BusyWindows.TryGetValue(owner, out var count))
        {
            if (count <= 1)
            {
                BusyWindows.Remove(owner);
                Release(owner);
            }
            else
            {
                BusyWindows[owner] = count - 1;
            }
        }

        _loadingCount = Math.Max(0, _loadingCount - 1);
        if (_loadingCount == 0 && _loadingShown)
            _ = HideLoadingLaterAsync();
    }

    // A load is often several calls in a row: wait a moment before hiding, in case the next one starts.
    private static async Task HideLoadingLaterAsync()
    {
        await Task.Delay(TimeSpan.FromMilliseconds(120));
        if (_loadingCount == 0 && _loadingShown)
        {
            _loadingShown = false;
            Loading?.Hide();
        }
    }

    private static async Task ShowLoadingLaterAsync()
    {
        await Task.Delay(ShowDelay);
        if (_loadingCount > 0 && !_loadingShown)
        {
            _loadingShown = true;
            Loading?.Show();
        }
    }

    private static ILoadingService? Loading
    {
        get
        {
            try
            {
                return (System.Windows.Application.Current as App)?.ServiceProvider.GetService<ILoadingService>();
            }
            catch (Exception)
            {
                return null;
            }
        }
    }

    // The window is not disabled (that would grey it out and flicker on fast loads); input is swallowed instead.
    private static void Block(Window owner)
    {
        owner.PreviewMouseDown += SwallowMouse;
        owner.PreviewMouseWheel += SwallowWheel;
        owner.PreviewKeyDown += SwallowKey;
        owner.PreviewTextInput += SwallowText;
        owner.Cursor = Cursors.Wait;
    }

    private static void Release(Window owner)
    {
        owner.PreviewMouseDown -= SwallowMouse;
        owner.PreviewMouseWheel -= SwallowWheel;
        owner.PreviewKeyDown -= SwallowKey;
        owner.PreviewTextInput -= SwallowText;
        owner.ClearValue(FrameworkElement.CursorProperty);
    }

    private static void SwallowMouse(object sender, MouseButtonEventArgs e) => e.Handled = true;
    private static void SwallowWheel(object sender, MouseWheelEventArgs e) => e.Handled = true;
    private static void SwallowText(object sender, TextCompositionEventArgs e) => e.Handled = true;

    // Alt+F4 still closes the window.
    private static void SwallowKey(object sender, KeyEventArgs e)
    {
        if (e.SystemKey == Key.F4 && Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) return;
        e.Handled = true;
    }
}
