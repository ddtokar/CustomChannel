using System.Text.Json;
using CustomChannel.Infrastructure.PubSub.AudienceExport;
using Google.Api.Gax;
using Google.Api.Gax.Grpc;
using Google.Cloud.PubSub.V1;
using Grpc.Core;

namespace CustomChannel.IntegrationTests.Infrastructure;

/// <summary>
/// A per-test subscription on the AudienceExport topic in the emulator. Created before the test sends its request,
/// so it receives only messages published after that; deleted at the end of the test.
/// The application publishes before it answers the HTTP request, so the messages are already in the emulator
/// when <see cref="CollectAsync"/> is called; the collection window only catches unexpected extra messages.
/// </summary>
public sealed class AudienceExportTopicProbe : IAsyncDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly SubscriberServiceApiClient _subscriber;
    private readonly SubscriptionName _subscription;

    private AudienceExportTopicProbe(SubscriberServiceApiClient subscriber, SubscriptionName subscription)
    {
        _subscriber = subscriber;
        _subscription = subscription;
    }

    public static async Task<AudienceExportTopicProbe> CreateAsync()
    {
        SubscriberServiceApiClient subscriber = await new SubscriberServiceApiClientBuilder
        {
            Endpoint = PubSubEmulatorSetup.EmulatorHost,
            ChannelCredentials = ChannelCredentials.Insecure,
        }.BuildAsync();

        var subscription = SubscriptionName.FromProjectSubscription(
            PubSubEmulatorSetup.ProjectId, $"probe-{Guid.NewGuid():N}");

        await subscriber.CreateSubscriptionAsync(
            subscription,
            TopicName.FromProjectTopic(PubSubEmulatorSetup.ProjectId, PubSubEmulatorSetup.AudienceExportTopicId),
            pushConfig: null,
            ackDeadlineSeconds: 60);

        return new AudienceExportTopicProbe(subscriber, subscription);
    }

    /// <summary>Pulls (and acknowledges) everything that arrives during the window.</summary>
    public async Task<IReadOnlyList<AudienceExportRequestMessage>> CollectAsync(TimeSpan? window = null)
    {
        var messages = new List<AudienceExportRequestMessage>();
        DateTime until = DateTime.UtcNow + (window ?? TimeSpan.FromSeconds(1.5));

        while (DateTime.UtcNow < until)
        {
            PullResponse response;
            try
            {
                response = await _subscriber.PullAsync(
                    new PullRequest { SubscriptionAsSubscriptionName = _subscription, MaxMessages = 100 },
                    CallSettings.FromExpiration(Expiration.FromTimeout(TimeSpan.FromMilliseconds(500))));
            }
            catch (RpcException ex) when (ex.StatusCode == StatusCode.DeadlineExceeded)
            {
                continue;
            }

            if (response.ReceivedMessages.Count == 0)
            {
                await Task.Delay(100);
                continue;
            }

            messages.AddRange(response.ReceivedMessages.Select(m =>
                JsonSerializer.Deserialize<AudienceExportRequestMessage>(m.Message.Data.Span, JsonOptions)!));

            await _subscriber.AcknowledgeAsync(_subscription, response.ReceivedMessages.Select(m => m.AckId));
        }

        return messages;
    }

    public async ValueTask DisposeAsync() => await _subscriber.DeleteSubscriptionAsync(_subscription);
}
