using CustomChannel.Domain.Campaigns;

namespace CustomChannel.Application.Campaigns;

/// <summary>
/// Publishes the AudienceExport request to the outgoing Pub/Sub topic. Implemented in Infrastructure.PubSub.
/// </summary>
public interface IAudienceExportPublisher
{
    /// <summary>
    /// Returns the Pub/Sub message id once the broker accepted the message. Throws on failure.
    /// Acceptance by the broker does not mean AudienceExport has processed the request.
    /// </summary>
    Task<string> PublishAsync(Guid tenantId, Guid campaignId, ChannelSettings settings, CancellationToken cancellationToken);
}
