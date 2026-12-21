using CustomChannel.Domain.Campaigns;

namespace CustomChannel.Application.Campaigns;

/// <summary>
/// Campaign tracking storage (table campaign_tracking). Implemented in Infrastructure (PostgreSQL + Dapper).
/// </summary>
public interface ICampaignTrackingRepository
{
    /// <summary>
    /// Atomically decides whether this request may run the processing flow for (TenantId, CampaignId):
    /// no record → insert InProgress (<see cref="StartOutcome.Started"/>);
    /// Failed → switch to InProgress with the request data and clear the error (<see cref="StartOutcome.Restarted"/>);
    /// InProgress / Finished → change nothing (<see cref="StartOutcome.AlreadyInProgress"/> / <see cref="StartOutcome.AlreadyFinished"/>).
    /// The decision is protected by the UNIQUE (tenant_id, campaign_id) constraint and row locks, not by SELECT-then-write.
    /// </summary>
    Task<CampaignRegistration> TryStartAsync(Campaign campaign, CancellationToken cancellationToken);

    /// <summary>
    /// Best-effort compensation: stores status Failed and the error.
    /// Inserts a Failed record if none exists; updates only a record that is InProgress
    /// (a Failed or Finished record is left unchanged). Returns true if a row was written.
    /// </summary>
    Task<bool> MarkFailedAsync(Campaign campaign, string error, CancellationToken cancellationToken);
}

public enum StartOutcome
{
    /// <summary>A new record was created; the flow runs.</summary>
    Started,

    /// <summary>A Failed record was switched back to InProgress; the flow runs again.</summary>
    Restarted,

    /// <summary>Another request is processing the campaign; the flow does not run.</summary>
    AlreadyInProgress,

    /// <summary>The campaign is finished; the flow does not run.</summary>
    AlreadyFinished,
}

/// <param name="Outcome">What this request is allowed to do.</param>
/// <param name="Campaign">The stored record after the decision (for AlreadyInProgress / AlreadyFinished: unchanged).</param>
public sealed record CampaignRegistration(StartOutcome Outcome, TrackedCampaign Campaign);
