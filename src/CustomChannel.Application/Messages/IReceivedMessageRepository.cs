using CustomChannel.Domain.Messages;

namespace CustomChannel.Application.Messages;

/// <summary>
/// Persists received messages. Implemented in Infrastructure.
/// </summary>
public interface IReceivedMessageRepository
{
    Task AddAsync(ReceivedMessage message, CancellationToken cancellationToken);
}
