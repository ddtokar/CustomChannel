using CustomChannel.Domain.Campaigns;

namespace CustomChannel.Application.Campaigns;

/// <summary>
/// Channel settings storage (table webhook_settings), one row per (TenantId, CampaignId).
/// </summary>
public interface IWebhookSettingsRepository
{
    /// <summary>Inserts the settings or replaces the previous ones (a retried Failed campaign gets fresh settings).</summary>
    Task SaveAsync(Guid tenantId, Guid campaignId, ChannelSettings settings, CancellationToken cancellationToken);
}
