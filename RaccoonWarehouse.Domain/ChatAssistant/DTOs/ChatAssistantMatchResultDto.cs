namespace RaccoonWarehouse.Domain.ChatAssistant.DTOs;

public sealed class ChatAssistantMatchResultDto
{
    public ChatAssistantHelpTopicDto? Best { get; init; }
    public IReadOnlyList<ChatAssistantHelpTopicDto> Alternatives { get; init; } = Array.Empty<ChatAssistantHelpTopicDto>();
    public IReadOnlyList<string> Intents { get; init; } = Array.Empty<string>();
    public bool IsFollowUp { get; init; }
    public bool IsAmbiguous => Best != null && Alternatives.Count > 0;
}
