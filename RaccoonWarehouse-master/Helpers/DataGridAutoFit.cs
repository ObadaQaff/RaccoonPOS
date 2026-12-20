using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace RaccoonWarehouse.Helpers;

/// <summary>
/// Keeps DataGrid columns wide enough for their header and content.
/// After the rows change, each column is measured once at Auto width and that size becomes its MinWidth
/// (capped), then the column's own width (star or pixels) is restored. Star columns still fill spare space;
/// when there is not enough room the grid scrolls horizontally instead of cutting the text.
/// In XAML: helpers:DataGridAutoFit.IsEnabled="True" (set for every grid by AppModernDataGridStyle).
/// </summary>
public static class DataGridAutoFit
{
    /// <summary>A single column never takes more than this from the fit (long notes stay readable but bounded).</summary>
    public const double MaxFitWidth = 450;

    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(DataGridAutoFit), new PropertyMetadata(false, OnIsEnabledChanged));

    public static bool GetIsEnabled(DependencyObject element) => (bool)element.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(DependencyObject element, bool value) => element.SetValue(IsEnabledProperty, value);

    // MinWidth the column had in XAML, so each fit starts from it and not from the previous fit.
    private static readonly DependencyProperty OriginalMinWidthProperty = DependencyProperty.RegisterAttached(
        "OriginalMinWidth", typeof(double), typeof(DataGridAutoFit), new PropertyMetadata(double.NaN));

    private static readonly DependencyProperty StateProperty = DependencyProperty.RegisterAttached(
        "State", typeof(FitState), typeof(DataGridAutoFit), new PropertyMetadata(null));

    private sealed class FitState
    {
        public bool Pending;
        public bool Fitting;
        public NotifyCollectionChangedEventHandler? ItemsChanged;
    }

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not DataGrid grid) return;
        grid.Loaded -= Grid_Loaded;
        grid.Unloaded -= Grid_Unloaded;
        Detach(grid);
        if (e.NewValue is not true) return;

        grid.Loaded += Grid_Loaded;
        grid.Unloaded += Grid_Unloaded;
        if (grid.IsLoaded) Attach(grid);
    }

    private static void Grid_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not DataGrid grid) return;
        Attach(grid);
        Schedule(grid);
    }

    private static void Grid_Unloaded(object sender, RoutedEventArgs e)
    {
        if (sender is DataGrid grid) Detach(grid);
    }

    private static void Attach(DataGrid grid)
    {
        if (grid.GetValue(StateProperty) is FitState) return;
        var state = new FitState();
        state.ItemsChanged = (_, _) => Schedule(grid);
        ((INotifyCollectionChanged)grid.Items).CollectionChanged += state.ItemsChanged;
        grid.SetValue(StateProperty, state);
    }

    private static void Detach(DataGrid grid)
    {
        if (grid.GetValue(StateProperty) is not FitState state) return;
        if (state.ItemsChanged != null)
            ((INotifyCollectionChanged)grid.Items).CollectionChanged -= state.ItemsChanged;
        grid.ClearValue(StateProperty);
    }

    /// <summary>Many item changes in a row (filling a collection) cause one fit, after the rows are drawn.</summary>
    private static void Schedule(DataGrid grid)
    {
        if (grid.GetValue(StateProperty) is not FitState state || state.Pending || state.Fitting) return;
        state.Pending = true;
        grid.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            state.Pending = false;
            Fit(grid, state);
        }));
    }

    private static void Fit(DataGrid grid, FitState state)
    {
        if (!grid.IsLoaded || !grid.IsVisible || grid.Columns.Count == 0) return;
        state.Fitting = true;
        var saved = new List<(DataGridColumn Column, DataGridLength Width)>();
        try
        {
            foreach (var column in grid.Columns)
            {
                if (column.Visibility != Visibility.Visible) continue;
                var unit = column.Width.UnitType;
                // Columns already sized by content are left alone.
                if (unit is not (DataGridLengthUnitType.Star or DataGridLengthUnitType.Pixel)) continue;

                var original = (double)column.GetValue(OriginalMinWidthProperty);
                if (double.IsNaN(original))
                {
                    original = column.MinWidth;
                    column.SetValue(OriginalMinWidthProperty, original);
                }
                column.MinWidth = original;
                saved.Add((column, column.Width));
                column.Width = DataGridLength.Auto;
            }
            if (saved.Count == 0) return;

            grid.UpdateLayout();

            var fitted = new List<(DataGridColumn Column, double Needed)>();
            foreach (var (column, _) in saved)
                fitted.Add((column, Math.Min(Math.Ceiling(column.ActualWidth), MaxFitWidth)));

            foreach (var (column, width) in saved)
                column.Width = width;
            foreach (var (column, needed) in fitted)
                column.MinWidth = Math.Max((double)column.GetValue(OriginalMinWidthProperty), needed);
        }
        catch (Exception)
        {
            // Never break a screen because of sizing: put the widths back as they were.
            foreach (var (column, width) in saved)
            {
                try { column.Width = width; }
                catch { /* column removed meanwhile */ }
            }
        }
        finally
        {
            state.Fitting = false;
        }
    }
}
