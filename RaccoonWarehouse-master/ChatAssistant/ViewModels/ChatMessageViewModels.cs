using CommunityToolkit.Mvvm.ComponentModel;
using RaccoonWarehouse.Domain.ChatAssistant.DTOs;
using System.Windows;

namespace RaccoonWarehouse.ChatAssistant.ViewModels;

// One view model per message type; ChatMessageTemplateSelector picks the template by type.
public abstract class ChatMessageViewModel : ObservableObject
{
    public Guid Id { get; } = Guid.NewGuid();
    public DateTime CreatedAt { get; init; } = DateTime.Now;
    // The question that produced this reply (phase 5D ratings and unanswered-questions log).
    public string Question { get; init; } = string.Empty;

    // Phase 5D: thumbs up / down. 1 = helpful, -1 = not helpful, 0 = not rated.
    public virtual bool CanRate => false;
    public virtual string? RatedTopicId => null;
    public virtual string RatedAnswer => string.Empty;
    private int _rating;
    public int Rating
    {
        get => _rating;
        set
        {
            if (!SetProperty(ref _rating, value)) return;
            OnPropertyChanged(nameof(IsLiked));
            OnPropertyChanged(nameof(IsDisliked));
            OnPropertyChanged(nameof(IsRated));
        }
    }
    public bool IsLiked => Rating > 0;
    public bool IsDisliked => Rating < 0;
    public bool IsRated => Rating != 0;
    // Text placed on the clipboard by the copy button; empty hides the button.
    public virtual string CopyText => string.Empty;
    // Text direction of this message: an Arabic message reads right to left whatever the screen language is.
    public virtual FlowDirection Direction => FlowDirection.RightToLeft;

    protected static FlowDirection DirectionOf(string? text) =>
        (text ?? string.Empty).Any(character => character is >= '\u0600' and <= '\u06ff') ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
}

public sealed class UserMessageViewModel : ChatMessageViewModel
{
    public string Text { get; init; } = string.Empty;
    public override FlowDirection Direction => DirectionOf(Text);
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
    // The reply text is not written to the ratings file: it can hold live figures (sales, balances).
    public override bool CanRate => !IsWelcome && Question.Length > 0;
    public override FlowDirection Direction => DirectionOf(Text);
}

public sealed record ChatStepViewModel(int Number, string Text);

// A help topic shown as a card. Built from the topic itself, so the engine text format does not matter here.
public sealed class AnswerCardViewModel : ChatMessageViewModel
{
    public string TopicId { get; init; } = string.Empty;
    public override bool CanRate => true;
    public override string? RatedTopicId => TopicId;
    public override string RatedAnswer => Title;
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
    public override FlowDirection Direction => IsArabic ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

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
