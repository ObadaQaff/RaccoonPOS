using RaccoonWarehouse.ChatAssistant.ViewModels;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;

namespace RaccoonWarehouse.ChatAssistant;

// The assistant UI. Hosted by the Dashboard side panel (IsDocked = true) and by ChatAssistantWindow.
public partial class ChatAssistantView : UserControl
{
    public static readonly DependencyProperty IsDockedProperty = DependencyProperty.Register(
        nameof(IsDocked), typeof(bool), typeof(ChatAssistantView), new PropertyMetadata(false, (d, _) => ((ChatAssistantView)d).UpdateDockButtons()));

    public bool IsDocked
    {
        get => (bool)GetValue(IsDockedProperty);
        set => SetValue(IsDockedProperty, value);
    }

    public event EventHandler? PopOutRequested;
    public event EventHandler? CloseRequested;

    private ChatViewModel? _viewModel;

    public ChatAssistantView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => AttachViewModel(DataContext as ChatViewModel);
        UpdateDockButtons();
    }

    public void FocusInput() => Dispatcher.BeginInvoke(() => MessageTextBox.Focus());

    private void AttachViewModel(ChatViewModel? viewModel)
    {
        if (_viewModel != null) _viewModel.Messages.CollectionChanged -= Messages_CollectionChanged;
        _viewModel = viewModel;
        if (_viewModel != null) _viewModel.Messages.CollectionChanged += Messages_CollectionChanged;
        Dispatcher.BeginInvoke(MessagesScrollViewer.ScrollToEnd);
    }

    private void Messages_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        Dispatcher.BeginInvoke(MessagesScrollViewer.ScrollToEnd);
        if (e.Action == NotifyCollectionChangedAction.Add && _viewModel is { IsBusy: false }) FocusInput();
    }

    private void UpdateDockButtons()
    {
        if (PopOutButton == null) return;
        PopOutButton.Visibility = CloseButton.Visibility = IsDocked ? Visibility.Visible : Visibility.Collapsed;
    }

    private void PopOutButton_Click(object sender, RoutedEventArgs e) => PopOutRequested?.Invoke(this, EventArgs.Empty);
    private void CloseButton_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke(this, EventArgs.Empty);
}
