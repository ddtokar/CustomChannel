namespace CustomChannel.Infrastructure.PubSub.AudienceExport;

/// <summary>
/// Transport contract of the AudienceExport request (JSON body of the Pub/Sub message, camelCase).
/// Owned by this adapter: it is not the PostgreSQL row and not a domain type.
/// </summary>
public sealed record AudienceExportRequestMessage(
    Guid TenantId,
    Guid CampaignId,
    int ChannelId,
    string BucketName,
    int BucketSize,
    string WebhookUrl);
