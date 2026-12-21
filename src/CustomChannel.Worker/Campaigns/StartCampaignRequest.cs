using CustomChannel.Application.Campaigns.StartCampaign;

namespace CustomChannel.Worker.Campaigns;

/// <summary>
/// HTTP body sent by the monolith. Fields are nullable so that a missing field is reported
/// as a validation error instead of silently becoming a default value.
/// </summary>
public sealed record StartCampaignRequest(
    Guid? TenantId,
    Guid? CampaignId,
    string? TargetedAudienceName,
    DateTimeOffset? CampaignCreationDate,
    int? UserCount)
{
    public Dictionary<string, string[]> Validate()
    {
        var errors = new Dictionary<string, string[]>();

        if (TenantId is null || TenantId == Guid.Empty)
        {
            errors[nameof(TenantId)] = ["TenantId is required and must not be an empty GUID."];
        }

        if (CampaignId is null || CampaignId == Guid.Empty)
        {
            errors[nameof(CampaignId)] = ["CampaignId is required and must not be an empty GUID."];
        }

        if (string.IsNullOrWhiteSpace(TargetedAudienceName))
        {
            errors[nameof(TargetedAudienceName)] = ["TargetedAudienceName is required."];
        }

        if (CampaignCreationDate is null)
        {
            errors[nameof(CampaignCreationDate)] = ["CampaignCreationDate is required."];
        }

        if (UserCount is null || UserCount < 0)
        {
            errors[nameof(UserCount)] = ["UserCount is required and must be zero or greater."];
        }

        return errors;
    }

    /// <summary>Call only after <see cref="Validate"/> returned no errors.</summary>
    public StartCampaignCommand ToCommand() =>
        new(TenantId!.Value, CampaignId!.Value, TargetedAudienceName!, CampaignCreationDate!.Value, UserCount!.Value);
}
