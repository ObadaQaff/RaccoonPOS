using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;

namespace RaccoonWarehouse.Helpers;

/// <summary>
/// Small round "?" help button. In XAML: &lt;Button help:HelpIcon.Text="..."/&gt;.
/// Hover shows the text as a wrapped tooltip; click shows it in a message box.
/// </summary>
public static class HelpIcon
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached(
        "Text", typeof(string), typeof(HelpIcon), new PropertyMetadata(null, OnTextChanged));

    public static string? GetText(DependencyObject element) => (string?)element.GetValue(TextProperty);
    public static void SetText(DependencyObject element, string? value) => element.SetValue(TextProperty, value);

    private static Style? _style;

    private static Style ButtonStyle => _style ??= (Style)XamlReader.Parse("""
        <Style xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
               xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
               TargetType="Button">
            <Setter Property="Width" Value="22"/>
            <Setter Property="Height" Value="22"/>
            <Setter Property="Margin" Value="8,0,8,0"/>
            <Setter Property="VerticalAlignment" Value="Center"/>
            <Setter Property="Cursor" Value="Hand"/>
            <Setter Property="Focusable" Value="False"/>
            <Setter Property="ToolTipService.InitialShowDelay" Value="150"/>
            <Setter Property="ToolTipService.ShowDuration" Value="60000"/>
            <Setter Property="Template">
                <Setter.Value>
                    <ControlTemplate TargetType="Button">
                        <Border x:Name="Circle" CornerRadius="11" Background="#E6F4F1" BorderBrush="#0F766E" BorderThickness="1">
                            <TextBlock x:Name="Mark" Text="?" FlowDirection="LeftToRight" FontWeight="Bold" FontSize="13"
                                       Foreground="#0F766E" HorizontalAlignment="Center" VerticalAlignment="Center"/>
                        </Border>
                        <ControlTemplate.Triggers>
                            <Trigger Property="IsMouseOver" Value="True">
                                <Setter TargetName="Circle" Property="Background" Value="#0F766E"/>
                                <Setter TargetName="Mark" Property="Foreground" Value="White"/>
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>
        """);

    private static void OnTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Button button)
            return;

        if (button.ReadLocalValue(FrameworkElement.StyleProperty) == DependencyProperty.UnsetValue)
            button.Style = ButtonStyle;

        button.ToolTip = new ToolTip
        {
            Content = new TextBlock
            {
                Text = e.NewValue as string ?? string.Empty,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 380,
                LineHeight = 20,
                FlowDirection = FlowDirection.RightToLeft
            }
        };
        button.Click -= OnClick;
        button.Click += OnClick;
    }

    private static void OnClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not Button button || GetText(button) is not { Length: > 0 } text)
            return;

        var owner = Window.GetWindow(button);
        if (owner != null)
            MessageBox.Show(owner, text, "شرح", MessageBoxButton.OK, MessageBoxImage.Information);
        else
            MessageBox.Show(text, "شرح", MessageBoxButton.OK, MessageBoxImage.Information);
    }
}
