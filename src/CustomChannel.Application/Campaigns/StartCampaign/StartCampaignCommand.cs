using CustomChannel.Application.Abstractions.Messaging;
using CustomChannel.Domain.Campaigns;

namespace CustomChannel.Application.Campaigns.StartCampaign;

/// <summary>
/// Request from the monolith to start processing a campaign.
/// </summary>
public sealed record StartCampaignCommand(
    Guid TenantId,
    Guid CampaignId,
    string TargetedAudienceName,
    DateTimeOffset CampaignCreationDate,
    int UserCount) : ICommand<CampaignRegistration>
{
    public Campaign ToCampaign() =>
        new(TenantId, CampaignId, TargetedAudienceName, CampaignCreationDate, UserCount);
}
