using RaccoonWarehouse.ChatAssistant.ViewModels;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace RaccoonWarehouse.ChatAssistant;

// Light animations of the assistant. They stop when the user turns on "reduce motion"
// in the panel or when Windows has animations switched off.
public static class ChatMotion
{
    public static bool Reduce { get; set; }

    private static bool IsEnabled => !Reduce && SystemParameters.ClientAreaAnimation;

    // Entrance: a new message fades in and rises a few pixels.
    public static readonly DependencyProperty EntranceProperty = DependencyProperty.RegisterAttached(
        "Entrance", typeof(bool), typeof(ChatMotion), new PropertyMetadata(false, OnEntranceChanged));

    public static bool GetEntrance(DependencyObject element) => (bool)element.GetValue(EntranceProperty);
    public static void SetEntrance(DependencyObject element, bool value) => element.SetValue(EntranceProperty, value);

    private static void OnEntranceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is FrameworkElement element && e.NewValue is true) element.Loaded += Entrance_Loaded;
    }

    private static void Entrance_Loaded(object sender, RoutedEventArgs e)
    {
        var element = (FrameworkElement)sender;
        if (!IsEnabled) return;
        // Old messages are drawn again when the panel reopens or moves to a window: leave them still.
        if (element.DataContext is ChatMessageViewModel message && DateTime.Now - message.CreatedAt > TimeSpan.FromSeconds(2)) return;

        var duration = TimeSpan.FromMilliseconds(180);
        var shift = new TranslateTransform(0, 10);
        element.RenderTransform = shift;
        element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, duration));
        shift.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(10, 0, duration) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    // A few soft beats on a button, to draw the eye without staying in motion.
    public static void Pulse(FrameworkElement element, int beats)
    {
        if (!IsEnabled) return;
        var scale = new ScaleTransform(1, 1);
        element.RenderTransformOrigin = new Point(0.5, 0.5);
        element.RenderTransform = scale;
        var beat = new DoubleAnimation(1, 1.14, TimeSpan.FromMilliseconds(350))
        {
            AutoReverse = true,
            RepeatBehavior = new RepeatBehavior(beats),
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, beat);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, beat);
    }

    // Shows or hides an element; with reduce-motion it appears and disappears at once.
    public static void Fade(UIElement element, bool show)
    {
        if (!IsEnabled)
        {
            element.BeginAnimation(UIElement.OpacityProperty, null);
            element.Opacity = 1;
            element.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            return;
        }

        if (show) element.Visibility = Visibility.Visible;
        var fade = new DoubleAnimation(show ? 0 : 1, show ? 1 : 0, TimeSpan.FromMilliseconds(250));
        if (!show) fade.Completed += (_, _) => element.Visibility = Visibility.Collapsed;
        element.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    // Typing dots: the child shapes of the panel fade in turn.
    public static readonly DependencyProperty TypingDotsProperty = DependencyProperty.RegisterAttached(
        "TypingDots", typeof(bool), typeof(ChatMotion), new PropertyMetadata(false, OnTypingDotsChanged));

    public static bool GetTypingDots(DependencyObject element) => (bool)element.GetValue(TypingDotsProperty);
    public static void SetTypingDots(DependencyObject element, bool value) => element.SetValue(TypingDotsProperty, value);

    private static void OnTypingDotsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is Panel panel && e.NewValue is true) panel.Loaded += TypingDots_Loaded;
    }

    private static void TypingDots_Loaded(object sender, RoutedEventArgs e)
    {
        var dots = ((Panel)sender).Children;
        for (var index = 0; index < dots.Count; index++)
        {
            if (!IsEnabled)
            {
                dots[index].Opacity = 0.6;
                continue;
            }

            dots[index].BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.3, 1, TimeSpan.FromMilliseconds(300))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                BeginTime = TimeSpan.FromMilliseconds(200 * index)
            });
        }
    }
}
