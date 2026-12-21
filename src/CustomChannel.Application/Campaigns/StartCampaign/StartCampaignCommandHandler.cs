using CustomChannel.Application.Abstractions.Messaging;
using CustomChannel.Application.Abstractions.Results;
using CustomChannel.Domain.Campaigns;
using Microsoft.Extensions.Logging;

namespace CustomChannel.Application.Campaigns.StartCampaign;

/// <summary>
/// Starts campaign processing with three explicit steps:
/// 1. create the tracking record or switch it to InProgress (idempotent by TenantId + CampaignId);
/// 2. get the channel settings from the monolith's Internal API and save them to webhook_settings;
/// 3. publish the request for AudienceExport to Pub/Sub.
/// If a step fails, the handler compensates (best effort): local status Failed and monolith status Failed.
/// The original step error is returned; compensation errors are only logged.
/// The status stays InProgress after step 3: Finished is not set here (AudienceExport has not finished yet).
/// </summary>
internal sealed class StartCampaignCommandHandler(
    ICampaignTrackingRepository trackingRepository,
    IWebhookSettingsRepository webhookSettingsRepository,
    IMonolithApiClient monolithApi,
    IAudienceExportPublisher audienceExportPublisher,
    ILogger<StartCampaignCommandHandler> logger)
    : ICommandHandler<StartCampaignCommand, CampaignRegistration>
{
    public async Task<Result<CampaignRegistration>> HandleAsync(
        StartCampaignCommand command,
        CancellationToken cancellationToken)
    {
        Campaign campaign = command.ToCampaign();

        // Step 1: tracking record.
        Result<CampaignRegistration> started = await StartTrackingAsync(campaign, cancellationToken);
        if (started.IsFailure)
        {
            await CompensateAsync(campaign, started.Error);
            return started;
        }

        switch (started.Value.Outcome)
        {
            case StartOutcome.AlreadyInProgress:
                logger.LogInformation(
                    "Campaign {CampaignId} for tenant {TenantId} is already in progress; the flow is not started again",
                    campaign.CampaignId, campaign.TenantId);
                return started;

            case StartOutcome.AlreadyFinished:
                logger.LogInformation(
                    "Campaign {CampaignId} for tenant {TenantId} has already been processed (Finished); nothing is changed",
                    campaign.CampaignId, campaign.TenantId);
                return Result.Failure<CampaignRegistration>(CampaignErrors.AlreadyFinished());
        }

        // Step 2: channel settings.
        Result<ChannelSettings> settings = await GetChannelSettingsAsync(campaign, cancellationToken);
        if (settings.IsFailure)
        {
            await CompensateAsync(campaign, settings.Error);
            return Result.Failure<CampaignRegistration>(settings.Error);
        }

        Result saved = await SaveWebhookSettingsAsync(campaign, settings.Value, cancellationToken);
        if (saved.IsFailure)
        {
            await CompensateAsync(campaign, saved.Error);
            return Result.Failure<CampaignRegistration>(saved.Error);
        }

        // Step 3: AudienceExport request.
        Result published = await PublishToAudienceExportAsync(campaign, settings.Value, cancellationToken);
        if (published.IsFailure)
        {
            await CompensateAsync(campaign, published.Error);
            return Result.Failure<CampaignRegistration>(published.Error);
        }

        return started;
    }

    private async Task<Result<CampaignRegistration>> StartTrackingAsync(Campaign campaign, CancellationToken cancellationToken)
    {
        try
        {
            CampaignRegistration registration = await trackingRepository.TryStartAsync(campaign, cancellationToken);
            logger.LogInformation(
                "Campaign {CampaignId} for tenant {TenantId}: {Outcome}",
                campaign.CampaignId, campaign.TenantId, registration.Outcome);
            return Result.Success(registration);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex,
                "Step 1 (tracking record) failed for campaign {CampaignId}, tenant {TenantId}",
                campaign.CampaignId, campaign.TenantId);
            return Result.Failure<CampaignRegistration>(CampaignErrors.RegistrationFailed(ex));
        }
    }

    private async Task<Result<ChannelSettings>> GetChannelSettingsAsync(Campaign campaign, CancellationToken cancellationToken)
    {
        try
        {
            Result<ChannelSettings> settings =
                await monolithApi.GetChannelSettingsAsync(campaign.TenantId, campaign.CampaignId, cancellationToken);
            if (settings.IsFailure)
            {
                logger.LogWarning(
                    "Step 2: Internal API returned no channel settings for campaign {CampaignId}, tenant {TenantId}: {ErrorCode}",
                    campaign.CampaignId, campaign.TenantId, settings.Error.Code);
            }

            return settings;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex,
                "Step 2 (get channel settings) failed for campaign {CampaignId}, tenant {TenantId}",
                campaign.CampaignId, campaign.TenantId);
            return Result.Failure<ChannelSettings>(CampaignErrors.ChannelSettingsUnavailable(ex));
        }
    }

    private async Task<Result> SaveWebhookSettingsAsync(
        Campaign campaign,
        ChannelSettings settings,
        CancellationToken cancellationToken)
    {
        try
        {
            await webhookSettingsRepository.SaveAsync(campaign.TenantId, campaign.CampaignId, settings, cancellationToken);
            return Result.Success();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex,
                "Step 2 (save webhook_settings) failed for campaign {CampaignId}, tenant {TenantId}",
                campaign.CampaignId, campaign.TenantId);
            return Result.Failure(CampaignErrors.WebhookSettingsSaveFailed(ex));
        }
    }

    private async Task<Result> PublishToAudienceExportAsync(
        Campaign campaign,
        ChannelSettings settings,
        CancellationToken cancellationToken)
    {
        try
        {
            string messageId = await audienceExportPublisher.PublishAsync(
                campaign.TenantId, campaign.CampaignId, settings, cancellationToken);
            logger.LogInformation(
                "Step 3: AudienceExport request {MessageId} published for campaign {CampaignId}, tenant {TenantId}",
                messageId, campaign.CampaignId, campaign.TenantId);
            return Result.Success();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // After a timeout the broker may still have accepted the message: the outcome is unknown.
            logger.LogError(ex,
                "Step 3 (publish to AudienceExport) failed for campaign {CampaignId}, tenant {TenantId}",
                campaign.CampaignId, campaign.TenantId);
            return Result.Failure(CampaignErrors.AudienceExportPublishFailed(ex));
        }
    }

    /// <summary>
    /// Best effort: each compensation is attempted independently and its failure is logged separately.
    /// Runs with CancellationToken.None so that an aborted HTTP request does not skip it.
    /// </summary>
    private async Task CompensateAsync(Campaign campaign, Error error)
    {
        string errorText = $"{error.Code}: {error.Message}";

        try
        {
            bool saved = await trackingRepository.MarkFailedAsync(campaign, errorText, CancellationToken.None);
            if (saved)
            {
                logger.LogInformation(
                    "Compensation: campaign {CampaignId} for tenant {TenantId} marked Failed locally",
                    campaign.CampaignId, campaign.TenantId);
            }
            else
            {
                logger.LogWarning(
                    "Compensation: local status of campaign {CampaignId} for tenant {TenantId} was not changed " +
                    "(the record is already Failed or Finished)",
                    campaign.CampaignId, campaign.TenantId);
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex,
                "Compensation failed: could not mark campaign {CampaignId} for tenant {TenantId} as Failed locally. " +
                "Original error: {OriginalErrorCode}",
                campaign.CampaignId, campaign.TenantId, error.Code);
        }

        try
        {
            Result result = await monolithApi.SetCampaignFailedAsync(campaign.TenantId, campaign.CampaignId, CancellationToken.None);
            if (result.IsFailure)
            {
                logger.LogError(
                    "Compensation failed: Internal API did not set campaign {CampaignId} for tenant {TenantId} to Failed: " +
                    "{CompensationErrorCode}. Original error: {OriginalErrorCode}",
                    campaign.CampaignId, campaign.TenantId, result.Error.Code, error.Code);
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex,
                "Compensation failed: Internal API call to set campaign {CampaignId} for tenant {TenantId} to Failed threw. " +
                "Original error: {OriginalErrorCode}",
                campaign.CampaignId, campaign.TenantId, error.Code);
        }
    }
}
