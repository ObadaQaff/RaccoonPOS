using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RaccoonWarehouse.Application.Service.ChatAssistant;
using RaccoonWarehouse.Core.ChatAssistant;
using RaccoonWarehouse.Domain.ChatAssistant.DTOs;
using System.Collections.ObjectModel;
using System.Windows;

namespace RaccoonWarehouse.ChatAssistant.ViewModels;

public sealed partial class ChatViewModel : ObservableObject
{
    private readonly IChatAssistantService _assistant;
    private readonly IChatAssistantKnowledgeService _knowledge;
    private readonly ChatAssistantPermissionGuard _guard;
    private readonly ChatAssistantActionLauncher _launcher;
    private readonly ChatSuggestionProvider _suggestions;
    // The engine answers in milliseconds; keep the typing dots visible long enough to be seen.
    private static readonly TimeSpan MinimumThinkingTime = TimeSpan.FromMilliseconds(350);
    // Last answered topic, so follow-ups like "and why?" stay on the same subject.
    private string? _lastTopicId;
    // Dashboard module the user is on (null outside the Dashboard).
    private string? _screenKey;

    public ChatViewModel(IChatAssistantService assistant, IChatAssistantKnowledgeService knowledge, ChatAssistantPermissionGuard guard, ChatAssistantActionLauncher launcher, ChatSuggestionProvider suggestions)
    {
        _assistant = assistant;
        _knowledge = knowledge;
        _guard = guard;
        _launcher = launcher;
        _suggestions = suggestions;
        AddWelcome();
        _ = RefreshQuickSuggestionsAsync();
    }

    public ObservableCollection<ChatMessageViewModel> Messages { get; } = new();

    // Quick chips above the input box: by current screen, else by role.
    public ObservableCollection<ChatSuggestionDto> QuickSuggestions { get; } = new();

    // Called by the Dashboard when the user opens another module screen.
    public void SetScreenContext(string? screenKey)
    {
        if (string.Equals(_screenKey, screenKey, StringComparison.OrdinalIgnoreCase)) return;
        _screenKey = screenKey;
        _ = RefreshQuickSuggestionsAsync();
    }

    public async Task RefreshQuickSuggestionsAsync()
    {
        try
        {
            var chips = await _suggestions.GetQuickAsync(_screenKey, !IsEnglishUi);
            QuickSuggestions.Clear();
            foreach (var chip in chips) QuickSuggestions.Add(chip);
        }
        catch (Exception)
        {
            // Chips are a convenience; the chat works without them.
        }
    }

    // Raised after every assistant reply (phase 5D: feedback and unanswered-questions log).
    public event Action<ChatMessageViewModel, string, bool>? AnswerAdded;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    private string inputText = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    private bool isBusy;

    private static bool IsEnglishUi => ((App)System.Windows.Application.Current).IsEnglish;
    public string TitleText => IsEnglishUi ? "The System Assistant" : "مساعد The System";
    public string DescriptionText => IsEnglishUi ? "Ask about documented workflows and features." : "اسأل عن الإجراءات والميزات الموثقة.";
    public string SendText => IsEnglishUi ? "Send" : "إرسال";
    public string ClearText => IsEnglishUi ? "Clear" : "مسح";
    public string CopyText => IsEnglishUi ? "Copy" : "نسخ";
    public string PopOutText => IsEnglishUi ? "Open in a window" : "فتح في نافذة";
    public string CloseText => IsEnglishUi ? "Close" : "إغلاق";
    public string Greeting => IsEnglishUi ? "Ask how to use ROCCOPOS." : "اسأل عن طريقة استخدام ROCCOPOS.";

    private bool CanSend() => !IsBusy && !string.IsNullOrWhiteSpace(InputText);

    [RelayCommand(CanExecute = nameof(CanSend))]
    private async Task SendAsync()
    {
        var text = InputText.Trim();
        InputText = string.Empty;
        await SendPromptAsync(text, text);
    }

    // displayText is what the user sees in their bubble; prompt is what the assistant receives.
    public async Task SendPromptAsync(string displayText, string prompt)
    {
        if (IsBusy || string.IsNullOrWhiteSpace(prompt)) return;
        IsBusy = true;
        Messages.Add(new UserMessageViewModel { Text = displayText });
        var thinking = new ThinkingMessageViewModel { Text = IsEnglishUi ? "Thinking…" : "جارٍ التفكير…" };
        Messages.Add(thinking);
        ChatMessageViewModel reply;
        var answered = false;
        try
        {
            var minimumWait = Task.Delay(MinimumThinkingTime);
            var response = await _assistant.GetResponseAsync(prompt, _lastTopicId);
            if (!string.IsNullOrWhiteSpace(response.TopicId)) _lastTopicId = response.TopicId;
            reply = await BuildReplyAsync(response, displayText);
            await minimumWait;
            answered = reply is AnswerCardViewModel || (reply is AssistantTextMessageViewModel text && text.HasAction);
        }
        catch (Exception ex)
        {
            var detail = ex is InvalidOperationException ? ex.Message : IsEnglishUi ? "Please try again." : "حاول مرة أخرى.";
            reply = new AssistantTextMessageViewModel { Text = IsEnglishUi ? $"The assistant could not return a response. {detail}" : $"تعذر على المساعد إرجاع رد. {detail}" };
        }
        finally
        {
            Messages.Remove(thinking);
            IsBusy = false;
        }
        Messages.Add(reply);
        AnswerAdded?.Invoke(reply, displayText, answered);
    }

    private async Task<ChatMessageViewModel> BuildReplyAsync(ChatMessageDto response, string question)
    {
        if (!string.IsNullOrWhiteSpace(response.TopicId) && response.Suggestions.Count == 0)
        {
            var topic = await _knowledge.GetTopicAsync(response.TopicId);
            if (topic != null) return await BuildCardAsync(topic, question);
        }
        return new AssistantTextMessageViewModel
        {
            Text = response.Text,
            ActionKey = response.ActionKey,
            ActionLabel = response.ActionLabel,
            Suggestions = response.Suggestions
        };
    }

    private async Task<AnswerCardViewModel> BuildCardAsync(ChatAssistantHelpTopicDto topic, string question)
    {
        // Same language rule as the engine, applied to the text the user saw.
        var isArabic = question.Any(character => character is >= '\u0600' and <= '\u06ff');
        var canOpen = _guard.CanOpen(topic.ActionKey);
        var steps = isArabic ? topic.StepsAr : topic.StepsEn;
        IReadOnlyList<ChatSuggestionDto> related;
        try { related = await _suggestions.GetRelatedAsync(topic.Id, isArabic); }
        catch (Exception) { related = Array.Empty<ChatSuggestionDto>(); }
        return new AnswerCardViewModel
        {
            Related = related,
            TopicId = topic.Id,
            Question = question,
            IsArabic = isArabic,
            Title = isArabic ? topic.TitleAr : topic.TitleEn,
            What = isArabic ? topic.WhatAr : topic.WhatEn,
            Why = isArabic ? topic.WhyAr : topic.WhyEn,
            Steps = steps.Select((step, index) => new ChatStepViewModel(index + 1, step)).ToList(),
            ActionKey = canOpen ? topic.ActionKey : null,
            ActionLabel = canOpen ? (isArabic ? topic.ActionLabelAr : topic.ActionLabelEn) ?? (isArabic ? "فتح الشاشة" : "Open screen") : null,
            CanOpen = canOpen && !string.IsNullOrWhiteSpace(topic.ActionKey),
            PermissionNote = !string.IsNullOrWhiteSpace(topic.ActionKey) && !canOpen
                ? (isArabic ? "ليس لديك صلاحية لفتح هذه الشاشة. يمكنك طلبها من مدير النظام." : "You do not have permission to open this screen. Ask your system administrator for access.")
                : null
        };
    }

    [RelayCommand]
    private async Task SuggestionAsync(ChatSuggestionDto? suggestion)
    {
        if (suggestion != null) await SendPromptAsync(suggestion.Label, suggestion.Prompt);
    }

    [RelayCommand]
    private Task OpenActionAsync(string? actionKey) => _launcher.OpenAsync(actionKey);

    [RelayCommand]
    private void Copy(ChatMessageViewModel? message)
    {
        if (!string.IsNullOrWhiteSpace(message?.CopyText)) Clipboard.SetText(message.CopyText);
    }

    [RelayCommand]
    private void Clear()
    {
        Messages.Clear();
        _lastTopicId = null;
        AddWelcome();
    }

    private void AddWelcome() => Messages.Add(new AssistantTextMessageViewModel { Text = Greeting, IsWelcome = true });
}
