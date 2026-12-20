using RaccoonWarehouse.Domain.ChatAssistant.DTOs;

namespace RaccoonWarehouse.ChatAssistant.ViewModels;

// One view model per message type; ChatMessageTemplateSelector picks the template by type.
public abstract class ChatMessageViewModel
{
    public DateTime CreatedAt { get; init; } = DateTime.Now;
    // Text placed on the clipboard by the copy button; empty hides the button.
    public virtual string CopyText => string.Empty;
}

public sealed class UserMessageViewModel : ChatMessageViewModel
{
    public string Text { get; init; } = string.Empty;
}

public sealed class ThinkingMessageViewModel : ChatMessageViewModel
{
    public string Text { get; init; } = string.Empty;
}

// Plain assistant reply: greeting, thanks, data results, denied, unknown and "did you mean".
public sealed class AssistantTextMessageViewModel : ChatMessageViewModel
{
    public string Text { get; init; } = string.Empty;
    public string? ActionKey { get; init; }
    public string? ActionLabel { get; init; }
    public bool HasAction => !string.IsNullOrWhiteSpace(ActionKey);
    // Phase 5B turns these into chips.
    public IReadOnlyList<ChatSuggestionDto> Suggestions { get; init; } = Array.Empty<ChatSuggestionDto>();
    public bool HasSuggestions => Suggestions.Count > 0;
    public string SuggestionsLabel => Text.Any(character => character is >= '\u0600' and <= '\u06ff') ? "هل تقصد:" : "Did you mean:";
    public bool IsWelcome { get; init; }
    public override string CopyText => IsWelcome ? string.Empty : Text;
}

public sealed record ChatStepViewModel(int Number, string Text);

// A help topic shown as a card. Built from the topic itself, so the engine text format does not matter here.
public sealed class AnswerCardViewModel : ChatMessageViewModel
{
    public string TopicId { get; init; } = string.Empty;
    // The question that produced this answer (phase 5D feedback / unanswered log).
    public string Question { get; init; } = string.Empty;
    public bool IsArabic { get; init; }
    public string Title { get; init; } = string.Empty;
    public string? What { get; init; }
    public string? Why { get; init; }
    public IReadOnlyList<ChatStepViewModel> Steps { get; init; } = Array.Empty<ChatStepViewModel>();
    public string? ActionKey { get; init; }
    public string? ActionLabel { get; init; }
    public bool CanOpen { get; init; }
    public string? PermissionNote { get; init; }
    public IReadOnlyList<ChatSuggestionDto> Related { get; init; } = Array.Empty<ChatSuggestionDto>();

    public string WhatLabel => IsArabic ? "ما هو؟" : "What is it?";
    public string RelatedLabel => IsArabic ? "مواضيع ذات صلة" : "Related topics";
    public bool HasRelated => Related.Count > 0;
    public string WhyLabel => IsArabic ? "لماذا نستخدمه؟" : "Why use it?";
    public string StepsLabel => IsArabic ? "الخطوات" : "Steps";
    public bool HasWhat => !string.IsNullOrWhiteSpace(What);
    public bool HasWhy => !string.IsNullOrWhiteSpace(Why);
    public bool HasSteps => Steps.Count > 0;
    public bool HasPermissionNote => !string.IsNullOrWhiteSpace(PermissionNote);

    public override string CopyText
    {
        get
        {
            var lines = new List<string> { Title, string.Empty };
            if (HasWhat) lines.AddRange(new[] { $"{WhatLabel} {What}", string.Empty });
            if (HasWhy) lines.AddRange(new[] { $"{WhyLabel} {Why}", string.Empty });
            if (HasSteps)
            {
                lines.Add(StepsLabel + ":");
                lines.AddRange(Steps.Select(step => $"{step.Number}. {step.Text}"));
            }
            return string.Join(Environment.NewLine, lines).TrimEnd();
        }
    }
}
