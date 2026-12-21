using System.Text.Json;
using CustomChannel.Application.Campaigns;
using CustomChannel.Domain.Campaigns;
using Google.Api.Gax.Grpc;
using Google.Cloud.PubSub.V1;
using Google.Protobuf;
using Grpc.Core;
using Microsoft.Extensions.Options;

namespace CustomChannel.Infrastructure.PubSub.AudienceExport;

/// <summary>
/// Publishes <see cref="AudienceExportRequestMessage"/> to PubSub:AudienceExportTopicId and waits for the broker's
/// acknowledgement (message id). Uses the low-level publisher API: one request per message, no background batching,
/// so the caller learns the outcome before it answers the HTTP request.
/// </summary>
internal sealed class PubSubAudienceExportPublisher(IOptions<PubSubOptions> options) : IAudienceExportPublisher, IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    // Overall deadline of the publish call (including the client's own retries); the HTTP request waits for it.
    // On DeadlineExceeded the broker may still have accepted the message: the outcome is unknown.
    private static readonly TimeSpan PublishTimeout = TimeSpan.FromSeconds(10);

    private readonly SemaphoreSlim _clientLock = new(1, 1);
    private PublisherServiceApiClient? _client;

    public async Task<string> PublishAsync(
        Guid tenantId,
        Guid campaignId,
        ChannelSettings settings,
        CancellationToken cancellationToken)
    {
        PubSubOptions pubSub = options.Value;
        var message = new AudienceExportRequestMessage(
            tenantId, campaignId, settings.ChannelId, settings.BucketName, settings.BucketSize, settings.WebhookUrl);

        PublisherServiceApiClient client = await GetClientAsync(pubSub, cancellationToken);

        PublishResponse response = await client.PublishAsync(
            TopicName.FromProjectTopic(pubSub.ProjectId, pubSub.AudienceExportTopicId),
            [new PubsubMessage { Data = ByteString.CopyFrom(JsonSerializer.SerializeToUtf8Bytes(message, JsonOptions)) }],
            CallSettings.FromCancellationToken(cancellationToken).WithTimeout(PublishTimeout));

        return response.MessageIds.Single();
    }

    public void Dispose() => _clientLock.Dispose();

    // Built lazily on first publish, so that credentials problems surface as a step 3 failure
    // (with compensation) and not while resolving the handler from DI.
    private async Task<PublisherServiceApiClient> GetClientAsync(PubSubOptions pubSub, CancellationToken cancellationToken)
    {
        if (_client is not null)
        {
            return _client;
        }

        await _clientLock.WaitAsync(cancellationToken);
        try
        {
            if (_client is null)
            {
                var builder = new PublisherServiceApiClientBuilder();
                if (pubSub.UsesEmulator)
                {
                    builder.Endpoint = pubSub.EmulatorHost;
                    builder.ChannelCredentials = ChannelCredentials.Insecure;
                }

                _client = await builder.BuildAsync(cancellationToken);
            }

            return _client;
        }
        finally
        {
            _clientLock.Release();
        }
    }
}
