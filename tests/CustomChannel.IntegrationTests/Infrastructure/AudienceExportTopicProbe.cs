using System.Text.Json;
using CustomChannel.Infrastructure.PubSub.AudienceExport;
using Google.Api.Gax;
using Google.Api.Gax.Grpc;
using Google.Cloud.PubSub.V1;
using Grpc.Core;
using Grpc.Net.Client;

namespace CustomChannel.IntegrationTests.Infrastructure;

/// <summary>
/// A per-test AudienceExport topic plus one subscription on it, in the shared emulator. Pass <see cref="TopicId"/>
/// to <see cref="CustomChannelApiFactory"/> so that the application publishes into this topic only: parallel tests
/// never see each other's messages (a subscription alone would not isolate them, every subscription on a shared topic
/// gets a copy of every message).
/// Created before the application starts and before the request is sent. The application publishes before it answers
/// the HTTP request, so the messages are already in the emulator when <see cref="CollectAsync"/> is called; the
/// collection window only catches unexpected extra messages.
/// Disposal deletes the subscription, then the topic, then closes the gRPC channel; it is best effort and never hides
/// the test's own failure.
/// </summary>
public sealed class AudienceExportTopicProbe : IAsyncDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly GrpcChannel _channel;
    private readonly PublisherServiceApiClient _publisher;
    private readonly SubscriberServiceApiClient _subscriber;
    private readonly TopicName _topic;
    private readonly SubscriptionName _subscription;
    private bool _topicCreated;
    private bool _subscriptionCreated;

    private AudienceExportTopicProbe(GrpcChannel channel)
    {
        _channel = channel;
        // The Gax clients are not disposable; both share this channel, which is disposed at the end.
        _publisher = new PublisherServiceApiClientBuilder { CallInvoker = channel.CreateCallInvoker() }.Build();
        _subscriber = new SubscriberServiceApiClientBuilder { CallInvoker = channel.CreateCallInvoker() }.Build();
        TopicId = NewTopicId();
        _topic = TopicName.FromProjectTopic(PubSubEmulatorSetup.ProjectId, TopicId);
        _subscription = SubscriptionName.FromProjectSubscription(PubSubEmulatorSetup.ProjectId, $"probe-{Guid.NewGuid():N}");
    }

    /// <summary>The test's own topic: the value for PubSub:AudienceExportTopicId.</summary>
    public string TopicId { get; }

    /// <summary>A unique topic ID. On its own (without a probe) the topic does not exist in the emulator.</summary>
    public static string NewTopicId() => $"audience-export-{Guid.NewGuid():N}";

    public static async Task<AudienceExportTopicProbe> CreateAsync()
    {
        // Plain-text HTTP/2 to the emulator only: no credentials, never Google Cloud.
        // Testcontainers returns the endpoint with a scheme ("http://host:port"); a bare "host:port" is accepted too.
        string endpoint = PubSubEmulatorSetup.EmulatorHost;
        var probe = new AudienceExportTopicProbe(GrpcChannel.ForAddress(
            endpoint.Contains("://", StringComparison.Ordinal) ? endpoint : $"http://{endpoint}"));
        try
        {
            await probe._publisher.CreateTopicAsync(probe._topic);
            probe._topicCreated = true;

            await probe._subscriber.CreateSubscriptionAsync(probe._subscription, probe._topic, pushConfig: null, ackDeadlineSeconds: 60);
            probe._subscriptionCreated = true;

            return probe;
        }
        catch
        {
            // Partially created: remove whatever exists and close the channel before rethrowing.
            await probe.DisposeAsync();
            throw;
        }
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

    public async ValueTask DisposeAsync()
    {
        if (_subscriptionCreated)
        {
            await TryAsync(() => _subscriber.DeleteSubscriptionAsync(_subscription), $"delete subscription {_subscription}");
            _subscriptionCreated = false;
        }

        if (_topicCreated)
        {
            await TryAsync(() => _publisher.DeleteTopicAsync(_topic), $"delete topic {_topic}");
            _topicCreated = false;
        }

        _channel.Dispose();
    }

    // Cleanup must not replace the test's assertion failure; the emulator itself is discarded after the run anyway.
    private static async Task TryAsync(Func<Task> action, string what)
    {
        try
        {
            await action();
        }
        catch (RpcException ex)
        {
            await TestContext.Progress.WriteLineAsync($"Pub/Sub probe cleanup: could not {what}: {ex.Status}");
        }
    }
}
