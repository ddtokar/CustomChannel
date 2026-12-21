namespace CustomChannel.Domain.Campaigns;

/// <summary>
/// A campaign as stored in the tracking table: the original data plus its processing state.
/// </summary>
public sealed record TrackedCampaign(
    Campaign Campaign,
    CampaignStatus Status,
    string? Error,
    DateTimeOffset CreatedAt);
