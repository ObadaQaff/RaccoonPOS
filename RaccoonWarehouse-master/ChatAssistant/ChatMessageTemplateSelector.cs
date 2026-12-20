using RaccoonWarehouse.ChatAssistant.ViewModels;
using System.Windows;
using System.Windows.Controls;

namespace RaccoonWarehouse.ChatAssistant;

public sealed class ChatMessageTemplateSelector : DataTemplateSelector
{
    public DataTemplate? UserTemplate { get; set; }
    public DataTemplate? AssistantTextTemplate { get; set; }
    public DataTemplate? AnswerCardTemplate { get; set; }
    public DataTemplate? ThinkingTemplate { get; set; }

    public override DataTemplate? SelectTemplate(object item, DependencyObject container) => item switch
    {
        UserMessageViewModel => UserTemplate,
        AnswerCardViewModel => AnswerCardTemplate,
        ThinkingMessageViewModel => ThinkingTemplate,
        AssistantTextMessageViewModel => AssistantTextTemplate,
        _ => base.SelectTemplate(item, container)
    };
}
