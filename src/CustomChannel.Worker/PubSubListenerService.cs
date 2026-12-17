using CustomChannel.Application.Messages;
using CustomChannel.Domain.Messages;
using CustomChannel.Infrastructure.PubSub;

namespace CustomChannel.Worker;

/// <summary>
/// Starts reading the Pub/Sub subscription when the host starts, logs every message and stores it
/// through <see cref="IReceivedMessageRepository"/>.
/// Acknowledgement is handled by the adapter: Ack after this handler completes, Nack if it throws.
/// </summary>
internal sealed class PubSubListenerService(
    IPubSubMessageListener listener,
    IReceivedMessageRepository repository,
    ILogger<PubSubListenerService> logger) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        listener.ListenAsync(HandleMessageAsync, stoppingToken);

    private async Task HandleMessageAsync(PubSubIncomingMessage message, CancellationToken cancellationToken)
    {
        logger.LogInformation(
            "Received Pub/Sub message {MessageId}: {Text}",
            message.MessageId,
            message.Text);

        await repository.AddAsync(new ReceivedMessage(message.MessageId, message.Text), cancellationToken);

        logger.LogInformation("Saved Pub/Sub message {MessageId} to PostgreSQL", message.MessageId);
    }
}
