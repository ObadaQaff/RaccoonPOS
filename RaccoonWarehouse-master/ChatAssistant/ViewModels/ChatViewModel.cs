using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RaccoonWarehouse.Application.Service.ChatAssistant;
using RaccoonWarehouse.Application.Service.Users;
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
    private readonly IUserSession _session;
    private readonly ChatPanelPreferences _preferences;
    // The engine answers in milliseconds; keep the typing dots visible long enough to be seen.
    private static readonly TimeSpan MinimumThinkingTime = TimeSpan.FromMilliseconds(350);
    // Last answered topic, so follow-ups like "and why?" stay on the same subject.
    private string? _lastTopicId;
    // Dashboard module the user is on (null outside the Dashboard).
    private string? _screenKey;

    public ChatViewModel(IChatAssistantService assistant, IChatAssistantKnowledgeService knowledge, ChatAssistantPermissionGuard guard, ChatAssistantActionLauncher launcher, ChatSuggestionProvider suggestions, IUserSession session)
    {
        _assistant = assistant;
        _knowledge = knowledge;
        _guard = guard;
        _launcher = launcher;
        _suggestions = suggestions;
        _session = session;
        _preferences = ChatPanelPreferences.Load(session.CurrentUserId);
        ChatMotion.Reduce = _preferences.ReduceMotion;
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
    // Header line under the name: a greeting by time of day and the user's name.
    public string DescriptionText => TimeGreeting(IsEnglishUi);
    public string SendText => IsEnglishUi ? "Send" : "إرسال";
    public string InputHintText => IsEnglishUi ? "Type your question…" : "اكتب سؤالك…";
    public string ClearText => IsEnglishUi ? "Clear" : "مسح";
    public string CopyText => IsEnglishUi ? "Copy" : "نسخ";
    public string PopOutText => IsEnglishUi ? "Open in a window" : "فتح في نافذة";
    public string CloseText => IsEnglishUi ? "Close" : "إغلاق";
    public string LikeText => IsEnglishUi ? "Helpful answer" : "إجابة مفيدة";
    public string DislikeText => IsEnglishUi ? "Not helpful" : "إجابة غير مفيدة";
    public string RatedText => IsEnglishUi ? "Thanks, your rating was saved." : "شكراً، تم حفظ تقييمك.";
    public string Greeting => IsEnglishUi
        ? $"{TimeGreeting(true)}. I am The System assistant. Ask me about any screen or procedure, for example: how do I make a sales return?"
        : $"{TimeGreeting(false)}. أنا مساعد The System. اسألني عن أي شاشة أو إجراء، مثل: كيف أعمل مرتجع مبيعات؟";

    // Reduce motion: no entrance animation and still typing dots. Saved per user on this computer.
    public bool ReduceMotion => _preferences.ReduceMotion;
    public string MotionLabel => IsEnglishUi
        ? (ReduceMotion ? "Motion: off" : "Motion: on")
        : (ReduceMotion ? "الحركة: متوقفة" : "الحركة: تعمل");
    public string MotionText => IsEnglishUi
        ? (ReduceMotion ? "Motion is off. Click to turn it on." : "Motion is on. Click to reduce it.")
        : (ReduceMotion ? "الحركة متوقفة. اضغط لتشغيلها." : "الحركة تعمل. اضغط لتقليلها.");

    [RelayCommand]
    private void ToggleMotion()
    {
        _preferences.SetReduceMotion(!_preferences.ReduceMotion);
        ChatMotion.Reduce = _preferences.ReduceMotion;
        OnPropertyChanged(nameof(ReduceMotion));
        OnPropertyChanged(nameof(MotionLabel));
        OnPropertyChanged(nameof(MotionText));
    }

    private string TimeGreeting(bool english)
    {
        var hour = DateTime.Now.Hour;
        var name = _session.CurrentUser?.Name?.Trim();
        var greeting = english
            ? (hour < 12 ? "Good morning" : hour < 17 ? "Good afternoon" : "Good evening")
            : (hour < 12 ? "صباح الخير" : "مساء الخير");
        if (string.IsNullOrEmpty(name)) return greeting;
        return english ? $"{greeting}, {name}" : $"{greeting} يا {name}";
    }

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
        ChatMessageDto? response = null;
        var answered = false;
        try
        {
            var minimumWait = Task.Delay(MinimumThinkingTime);
            response = await _assistant.GetResponseAsync(prompt, _lastTopicId);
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
        LogUnanswered(response, displayText);
        AnswerAdded?.Invoke(reply, displayText, answered);
    }

    // Phase 5D: keep the questions the assistant could not answer, so the help file can be improved.
    private void LogUnanswered(ChatMessageDto? response, string question)
    {
        if (response == null) return;
        var kind = response.IsUnknown ? "unknown" : response.Suggestions.Count > 0 ? "unsure" : null;
        if (kind == null) return;
        ChatFeedbackLog.Unanswered(kind, question, response.Suggestions.Select(suggestion => suggestion.Label),
            _session.CurrentUserId, _session.CurrentUser?.Name, _screenKey);
    }

    [RelayCommand]
    private void Like(ChatMessageViewModel? message) => Rate(message, 1);

    [RelayCommand]
    private void Dislike(ChatMessageViewModel? message) => Rate(message, -1);

    // Clicking the same thumb again removes the rating.
    private void Rate(ChatMessageViewModel? message, int rating)
    {
        if (message is not { CanRate: true }) return;
        message.Rating = message.Rating == rating ? 0 : rating;
        ChatFeedbackLog.Rating(message.Rating > 0 ? "up" : message.Rating < 0 ? "down" : "removed",
            message.Id, message.Question, message.RatedTopicId, message.RatedAnswer,
            _session.CurrentUserId, _session.CurrentUser?.Name, _screenKey);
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
            Question = question,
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

    private void AddWelcome()
    {
        Messages.Add(new AssistantTextMessageViewModel { Text = Greeting, IsWelcome = true });
        OnPropertyChanged(nameof(DescriptionText)); // the time of day may have changed since the panel opened
    }
}
