namespace CustomChannel.Domain.Campaigns;

public enum CampaignStatus
{
    /// <summary>Processing has been started (or restarted after a failure) and is not finished yet.</summary>
    InProgress,

    /// <summary>A processing step failed; the error is stored with the campaign. A new start request retries it.</summary>
    Failed,

    /// <summary>Processing is complete. Nothing in this service sets it yet (no completion signal from AudienceExport).</summary>
    Finished,
}
