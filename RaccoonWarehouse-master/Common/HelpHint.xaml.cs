using RaccoonWarehouse.Helpers.Localization;
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace RaccoonWarehouse.Common
{
    /// <summary>
    /// A small "!" mark. Clicking it opens a card that explains the field or step next to it.
    /// Usage: &lt;common:HelpHint Title="..." Text="..."/&gt; or set Title / Text from code.
    /// </summary>
    public partial class HelpHint : UserControl
    {
        public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
            nameof(Title), typeof(string), typeof(HelpHint),
            new PropertyMetadata(string.Empty, OnContentChanged));

        public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
            nameof(Text), typeof(string), typeof(HelpHint),
            new PropertyMetadata(string.Empty, OnContentChanged));

        public HelpHint()
        {
            InitializeComponent();
            UpdateContent();
        }

        public string Title
        {
            get => (string)GetValue(TitleProperty);
            set => SetValue(TitleProperty, value);
        }

        public string Text
        {
            get => (string)GetValue(TextProperty);
            set => SetValue(TextProperty, value);
        }

        public void SetHelp(string title, string text)
        {
            Title = title;
            Text = text;
        }

        private static void OnContentChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            ((HelpHint)d).UpdateContent();
        }

        private void UpdateContent()
        {
            if (TitleBlock == null || BodyBlock == null)
                return;

            TitleBlock.Text = Title ?? string.Empty;
            TitleBlock.Visibility = string.IsNullOrWhiteSpace(Title) ? Visibility.Collapsed : Visibility.Visible;
            BodyBlock.Text = Text ?? string.Empty;
        }

        private void HintPopup_Opened(object? sender, EventArgs e)
        {
            HintCard.FlowDirection = UiText.CurrentFlowDirection;
            // While the card is open, a click on the mark must only close it
            // (StaysOpen=False) instead of closing and re-opening it.
            HintToggle.IsHitTestVisible = false;
        }

        private void HintPopup_Closed(object? sender, EventArgs e)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => HintToggle.IsHitTestVisible = true));
        }
    }
}
