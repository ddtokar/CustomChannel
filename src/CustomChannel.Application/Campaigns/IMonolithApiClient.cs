using CustomChannel.Application.Abstractions.Results;
using CustomChannel.Domain.Campaigns;

namespace CustomChannel.Application.Campaigns;

/// <summary>
/// The monolith's Internal API. Only a demo stub exists in this repository (no real HTTP client).
/// </summary>
public interface IMonolithApiClient
{
    /// <summary>Returns the channel settings of the campaign, or a failure if the monolith has none.</summary>
    Task<Result<ChannelSettings>> GetChannelSettingsAsync(Guid tenantId, Guid campaignId, CancellationToken cancellationToken);

    /// <summary>Asks the monolith to set the campaign status to Failed.</summary>
    Task<Result> SetCampaignFailedAsync(Guid tenantId, Guid campaignId, CancellationToken cancellationToken);
}
