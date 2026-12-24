namespace RaccoonWarehouse.Domain.ChatAssistant.DTOs
{
    public sealed class ChatMessageDto
    {
        public string Text { get; init; } = string.Empty;
        public bool IsFromUser { get; init; }
        public bool IsDemo { get; init; }
        public bool IsThinking { get; init; }
        public string? ActionKey { get; init; }
        public string? ActionLabel { get; init; }
        public DateTime CreatedAt { get; init; } = DateTime.Now;
        public string? TopicId { get; init; }
        // True when the assistant did not understand the question (unanswered-questions log).
        public bool IsUnknown { get; init; }
        public IReadOnlyList<ChatSuggestionDto> Suggestions { get; init; } = Array.Empty<ChatSuggestionDto>();
    }

    public sealed class ChatSuggestionDto
    {
        public string Label { get; init; } = string.Empty;
        public string Prompt { get; init; } = string.Empty;
    }
}
