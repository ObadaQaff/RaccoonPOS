using RaccoonWarehouse.Domain.ChatAssistant.DTOs;

namespace RaccoonWarehouse.Core.ChatAssistant;

public interface IChatAssistantService
{
    Task<ChatMessageDto> GetResponseAsync(string message, CancellationToken cancellationToken = default);

    // previousTopicId lets follow-up questions ("and why?") refer to the last answered topic.
    Task<ChatMessageDto> GetResponseAsync(string message, string? previousTopicId, CancellationToken cancellationToken = default)
        => GetResponseAsync(message, cancellationToken);
}
