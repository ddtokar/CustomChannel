namespace CustomChannel.Domain.Campaigns;

/// <summary>
/// Campaign data sent by the monolith. <see cref="CampaignId"/> is unique only within <see cref="TenantId"/>.
/// </summary>
public sealed record Campaign(
    Guid TenantId,
    Guid CampaignId,
    string TargetedAudienceName,
    DateTimeOffset CampaignCreationDate,
    int UserCount);
