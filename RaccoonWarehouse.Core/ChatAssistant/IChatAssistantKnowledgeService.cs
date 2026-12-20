using RaccoonWarehouse.Domain.ChatAssistant.DTOs;

namespace RaccoonWarehouse.Core.ChatAssistant;

public interface IChatAssistantKnowledgeService
{
    Task<ChatAssistantHelpTopicDto?> FindTopicAsync(string question, CancellationToken cancellationToken = default);
    Task<ChatAssistantMatchResultDto> FindMatchesAsync(string question, string? previousTopicId = null, CancellationToken cancellationToken = default);
    Task<ChatAssistantHelpTopicDto?> GetTopicAsync(string topicId, CancellationToken cancellationToken = default);

    // All topics in HELP order (used by the assistant UI for suggestion chips).
    Task<IReadOnlyList<ChatAssistantHelpTopicDto>> GetTopicsAsync(CancellationToken cancellationToken = default);
}
