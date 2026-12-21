using Dapper;
using Npgsql;

namespace CustomChannel.IntegrationTests.Infrastructure;

/// <summary>
/// Reads and seeds campaign_tracking and webhook_settings directly, bypassing the application code under test.
/// </summary>
public static class CampaignTrackingTable
{
    public static async Task<IReadOnlyList<CampaignTrackingRow>> GetAsync(Guid tenantId, Guid campaignId)
    {
        await using var connection = new NpgsqlConnection(PostgreSqlContainerSetup.ConnectionString);

        var rows = await connection.QueryAsync<CampaignTrackingRow>(
            """
            SELECT tenant_id              AS TenantId,
                   campaign_id            AS CampaignId,
                   targeted_audience_name AS TargetedAudienceName,
                   campaign_creation_date AS CampaignCreationDate,
                   user_count             AS UserCount,
                   status                 AS Status,
                   error                  AS Error,
                   created_at             AS CreatedAt
            FROM campaign_tracking
            WHERE tenant_id = @tenantId AND campaign_id = @campaignId;
            """,
            new { tenantId, campaignId });

        return rows.ToList();
    }

    /// <summary>Prepares a record in a given state, e.g. Failed or Finished (nothing in the service sets Finished yet).</summary>
    public static async Task SeedAsync(
        Guid tenantId,
        Guid campaignId,
        string audience,
        string status,
        string? error = null)
    {
        await using var connection = new NpgsqlConnection(PostgreSqlContainerSetup.ConnectionString);

        await connection.ExecuteAsync(
            """
            INSERT INTO campaign_tracking
                (tenant_id, campaign_id, targeted_audience_name, campaign_creation_date, user_count, status, error, created_at)
            VALUES
                (@tenantId, @campaignId, @audience, '2026-01-01T00:00:00Z', 10, @status, @error, '2026-01-02T00:00:00Z');
            """,
            new { tenantId, campaignId, audience, status, error });
    }

    public static async Task<IReadOnlyList<WebhookSettingsRow>> GetWebhookSettingsAsync(Guid tenantId, Guid campaignId)
    {
        await using var connection = new NpgsqlConnection(PostgreSqlContainerSetup.ConnectionString);

        var rows = await connection.QueryAsync<WebhookSettingsRow>(
            """
            SELECT channel_id  AS ChannelId,
                   bucket_name AS BucketName,
                   bucket_size AS BucketSize,
                   webhook_url AS WebhookUrl
            FROM webhook_settings
            WHERE tenant_id = @tenantId AND campaign_id = @campaignId;
            """,
            new { tenantId, campaignId });

        return rows.ToList();
    }
}

public sealed class CampaignTrackingRow
{
    public Guid TenantId { get; set; }
    public Guid CampaignId { get; set; }
    public string TargetedAudienceName { get; set; } = string.Empty;
    public DateTime CampaignCreationDate { get; set; }
    public int UserCount { get; set; }
    public string Status { get; set; } = string.Empty;
    public string? Error { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed class WebhookSettingsRow
{
    public int ChannelId { get; set; }
    public string BucketName { get; set; } = string.Empty;
    public int BucketSize { get; set; }
    public string WebhookUrl { get; set; } = string.Empty;
}
