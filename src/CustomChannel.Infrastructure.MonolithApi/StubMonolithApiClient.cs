using CustomChannel.Application.Abstractions.Results;
using CustomChannel.Application.Campaigns;
using CustomChannel.Domain.Campaigns;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CustomChannel.Infrastructure.MonolithApi;

/// <summary>
/// DEMO STUB of the monolith's Internal API. It does not call the monolith:
/// it returns the same channel settings (section "MonolithApiStub") for every campaign
/// and only logs requests to set a campaign to Failed.
/// </summary>
internal sealed class StubMonolithApiClient(
    IOptions<StubMonolithApiOptions> options,
    ILogger<StubMonolithApiClient> logger) : IMonolithApiClient
{
    public Task<Result<ChannelSettings>> GetChannelSettingsAsync(
        Guid tenantId,
        Guid campaignId,
        CancellationToken cancellationToken)
    {
        StubMonolithApiOptions settings = options.Value;

        logger.LogInformation(
            "[STUB Internal API] Returning demo channel settings (ChannelId {ChannelId}) for campaign {CampaignId}, tenant {TenantId}",
            settings.ChannelId, campaignId, tenantId);

        return Task.FromResult(Result.Success(
            new ChannelSettings(settings.ChannelId, settings.BucketName, settings.BucketSize, settings.WebhookUrl)));
    }

    public Task<Result> SetCampaignFailedAsync(Guid tenantId, Guid campaignId, CancellationToken cancellationToken)
    {
        logger.LogWarning(
            "[STUB Internal API] Requested monolith status Failed for campaign {CampaignId}, tenant {TenantId} " +
            "(not sent: no real Internal API)",
            campaignId, tenantId);

        return Task.FromResult(Result.Success());
    }
}

/// <summary>Demo values returned by <see cref="StubMonolithApiClient"/>. Not secrets.</summary>
internal sealed class StubMonolithApiOptions
{
    public const string SectionName = "MonolithApiStub";

    public int ChannelId { get; set; } = 1;

    public string BucketName { get; set; } = "demo-bucket";

    public int BucketSize { get; set; } = 1000;

    public string WebhookUrl { get; set; } = "https://example.invalid/webhook";
}
