namespace CustomChannel.Domain.Campaigns;

/// <summary>
/// Channel settings of a campaign, provided by the monolith's Internal API and needed by AudienceExport.
/// </summary>
public sealed record ChannelSettings(
    int ChannelId,
    string BucketName,
    int BucketSize,
    string WebhookUrl);
