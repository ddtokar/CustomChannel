using CustomChannel.Application.Campaigns;
using CustomChannel.Domain.Campaigns;
using Dapper;
using Npgsql;

namespace CustomChannel.Infrastructure.PostgreSql;

internal sealed class DapperWebhookSettingsRepository(NpgsqlDataSource dataSource) : IWebhookSettingsRepository
{
    // One row per (tenant_id, campaign_id): a retried campaign replaces its previous settings.
    private const string UpsertSql =
        """
        INSERT INTO webhook_settings
            (tenant_id, campaign_id, channel_id, bucket_name, bucket_size, webhook_url)
        VALUES
            (@TenantId, @CampaignId, @ChannelId, @BucketName, @BucketSize, @WebhookUrl)
        ON CONFLICT (tenant_id, campaign_id) DO UPDATE
        SET channel_id  = EXCLUDED.channel_id,
            bucket_name = EXCLUDED.bucket_name,
            bucket_size = EXCLUDED.bucket_size,
            webhook_url = EXCLUDED.webhook_url,
            saved_at    = now();
        """;

    public async Task SaveAsync(Guid tenantId, Guid campaignId, ChannelSettings settings, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);

        await connection.ExecuteAsync(new CommandDefinition(
            UpsertSql,
            new
            {
                TenantId = tenantId,
                CampaignId = campaignId,
                settings.ChannelId,
                settings.BucketName,
                settings.BucketSize,
                settings.WebhookUrl,
            },
            cancellationToken: cancellationToken));
    }
}
