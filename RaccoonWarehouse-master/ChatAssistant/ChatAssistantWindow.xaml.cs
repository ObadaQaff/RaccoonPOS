using RaccoonWarehouse.ChatAssistant.ViewModels;
using System.Windows;

namespace RaccoonWarehouse.ChatAssistant;

// Window host for the assistant: used when the user pops the Dashboard panel out.
public partial class ChatAssistantWindow : Window
{
    public ChatAssistantWindow(ChatViewModel viewModel)
    {
        InitializeComponent();
        Attach(viewModel);
        Loaded += (_, _) => ChatView.FocusInput();
    }

    public ChatViewModel ViewModel => (ChatViewModel)ChatView.DataContext;

    // Pop-out passes the panel's view model so the conversation continues in the window.
    public void Attach(ChatViewModel viewModel)
    {
        ChatView.DataContext = viewModel;
        Title = viewModel.TitleText;
    }
}
