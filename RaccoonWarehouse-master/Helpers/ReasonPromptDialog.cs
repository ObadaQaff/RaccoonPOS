using RaccoonWarehouse.Helpers.Localization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RaccoonWarehouse.Helpers
{
    /// <summary>
    /// Small modal that asks for a required reason (reject / cancel). Same look as the
    /// purchase-request rejection dialog.
    /// </summary>
    public static class ReasonPromptDialog
    {
        /// <returns>The trimmed reason, or null when the user cancels.</returns>
        public static string? Show(Window owner, string title, string prompt, string confirmText)
        {
            var dialog = new Window
            {
                Owner = owner,
                Title = title,
                Width = 520,
                Height = 285,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                FlowDirection = owner?.FlowDirection ?? FlowDirection.RightToLeft,
                Background = new SolidColorBrush(Color.FromRgb(238, 244, 248))
            };

            var grid = new Grid { Margin = new Thickness(18) };
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var promptText = new TextBlock
            {
                Text = prompt,
                Foreground = new SolidColorBrush(Color.FromRgb(23, 56, 95)),
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 10)
            };
            Grid.SetRow(promptText, 0);
            grid.Children.Add(promptText);

            var reasonTextBox = new TextBox
            {
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Padding = new Thickness(8),
                MinHeight = 90
            };
            Grid.SetRow(reasonTextBox, 1);
            grid.Children.Add(reasonTextBox);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            var cancelButton = new Button { Content = UiText.T("رجوع", "Back"), Padding = new Thickness(18, 8, 18, 8), Margin = new Thickness(0, 0, 8, 0) };
            cancelButton.Click += (_, _) => dialog.DialogResult = false;
            var confirmButton = new Button { Content = confirmText, Padding = new Thickness(18, 8, 18, 8), Background = new SolidColorBrush(Color.FromRgb(182, 67, 75)), Foreground = Brushes.White };
            confirmButton.Click += (_, _) =>
            {
                if (string.IsNullOrWhiteSpace(reasonTextBox.Text))
                {
                    MessageBox.Show(dialog, UiText.T("اكتب السبب أولاً.", "Enter a reason first."), UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
                    reasonTextBox.Focus();
                    return;
                }

                dialog.DialogResult = true;
            };
            buttons.Children.Add(cancelButton);
            buttons.Children.Add(confirmButton);
            Grid.SetRow(buttons, 2);
            grid.Children.Add(buttons);

            dialog.Content = grid;
            dialog.Loaded += (_, _) => reasonTextBox.Focus();
            return dialog.ShowDialog() == true ? reasonTextBox.Text.Trim() : null;
        }
    }
}
