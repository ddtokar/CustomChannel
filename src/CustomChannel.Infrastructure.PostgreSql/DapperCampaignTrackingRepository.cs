using CustomChannel.Application.Campaigns;
using CustomChannel.Domain.Campaigns;
using Dapper;
using Npgsql;

namespace CustomChannel.Infrastructure.PostgreSql;

internal sealed class DapperCampaignTrackingRepository(NpgsqlDataSource dataSource) : ICampaignTrackingRepository
{
    // The status of a concurrently processed campaign can change between the upsert and the follow-up read
    // (e.g. InProgress -> Failed). The decision is then taken again; a few attempts are more than enough.
    private const int MaxStartAttempts = 3;

    private const string Columns =
        """
        tenant_id              AS TenantId,
        campaign_id            AS CampaignId,
        targeted_audience_name AS TargetedAudienceName,
        campaign_creation_date AS CampaignCreationDate,
        user_count             AS UserCount,
        status                 AS Status,
        error                  AS Error,
        created_at             AS CreatedAt
        """;

    // One atomic statement, protected by UNIQUE (tenant_id, campaign_id):
    // - no row         -> INSERT InProgress;
    // - row is Failed  -> UPDATE to InProgress with the request data, error cleared (a new attempt);
    // - row InProgress or Finished -> the WHERE is false: nothing is written and no row is returned.
    // Concurrent callers wait on the row lock and re-check the WHERE against the committed row,
    // so only one of them can move the campaign to InProgress.
    // xmax = 0 identifies a freshly inserted row (an updated row carries the updating transaction id).
    private const string TryStartSql =
        $"""
        INSERT INTO campaign_tracking
            (tenant_id, campaign_id, targeted_audience_name, campaign_creation_date, user_count, status)
        VALUES
            (@TenantId, @CampaignId, @TargetedAudienceName, @CampaignCreationDate, @UserCount, 'InProgress')
        ON CONFLICT (tenant_id, campaign_id) DO UPDATE
        SET targeted_audience_name = EXCLUDED.targeted_audience_name,
            campaign_creation_date = EXCLUDED.campaign_creation_date,
            user_count             = EXCLUDED.user_count,
            status                 = 'InProgress',
            error                  = NULL
        WHERE campaign_tracking.status = 'Failed'
        RETURNING {Columns}, (xmax = 0) AS Inserted;
        """;

    private const string SelectSql =
        $"""
        SELECT {Columns}
        FROM campaign_tracking
        WHERE tenant_id = @TenantId AND campaign_id = @CampaignId;
        """;

    // Inserts a Failed record if there is none (step 1 failed before anything was stored);
    // otherwise changes only an InProgress record. Failed and Finished records are left as they are.
    private const string MarkFailedSql =
        """
        INSERT INTO campaign_tracking
            (tenant_id, campaign_id, targeted_audience_name, campaign_creation_date, user_count, status, error)
        VALUES
            (@TenantId, @CampaignId, @TargetedAudienceName, @CampaignCreationDate, @UserCount, 'Failed', @Error)
        ON CONFLICT (tenant_id, campaign_id) DO UPDATE
        SET status = 'Failed',
            error  = EXCLUDED.error
        WHERE campaign_tracking.status = 'InProgress';
        """;

    public async Task<CampaignRegistration> TryStartAsync(Campaign campaign, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        object parameters = ToParameters(campaign);

        for (int attempt = 1; attempt <= MaxStartAttempts; attempt++)
        {
            CampaignRow? started = await connection.QuerySingleOrDefaultAsync<CampaignRow>(
                new CommandDefinition(TryStartSql, parameters, cancellationToken: cancellationToken));

            if (started is not null)
            {
                return new CampaignRegistration(
                    started.Inserted ? StartOutcome.Started : StartOutcome.Restarted,
                    started.ToTrackedCampaign());
            }

            var existing = await connection.QuerySingleOrDefaultAsync<CampaignRow>(
                new CommandDefinition(SelectSql, parameters, cancellationToken: cancellationToken));

            switch (existing?.ToTrackedCampaign())
            {
                case { Status: CampaignStatus.InProgress } tracked:
                    return new CampaignRegistration(StartOutcome.AlreadyInProgress, tracked);
                case { Status: CampaignStatus.Finished } tracked:
                    return new CampaignRegistration(StartOutcome.AlreadyFinished, tracked);
                    // Failed (changed concurrently) or deleted: decide again.
            }
        }

        throw new InvalidOperationException(
            $"Could not decide the start of campaign {campaign.CampaignId} for tenant {campaign.TenantId} " +
            $"after {MaxStartAttempts} attempts: its status kept changing concurrently.");
    }

    public async Task<bool> MarkFailedAsync(Campaign campaign, string error, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);

        int rows = await connection.ExecuteAsync(new CommandDefinition(
            MarkFailedSql,
            new
            {
                campaign.TenantId,
                campaign.CampaignId,
                campaign.TargetedAudienceName,
                CampaignCreationDate = campaign.CampaignCreationDate.ToUniversalTime(),
                campaign.UserCount,
                Error = error,
            },
            cancellationToken: cancellationToken));

        return rows > 0;
    }

    private static object ToParameters(Campaign campaign) =>
        new
        {
            campaign.TenantId,
            campaign.CampaignId,
            campaign.TargetedAudienceName,
            // timestamptz accepts only UTC DateTimeOffset values in Npgsql.
            CampaignCreationDate = campaign.CampaignCreationDate.ToUniversalTime(),
            campaign.UserCount,
        };

    private sealed class CampaignRow
    {
        public Guid TenantId { get; set; }
        public Guid CampaignId { get; set; }
        public string TargetedAudienceName { get; set; } = string.Empty;
        public DateTime CampaignCreationDate { get; set; }
        public int UserCount { get; set; }
        public string Status { get; set; } = string.Empty;
        public string? Error { get; set; }
        public DateTime CreatedAt { get; set; }
        public bool Inserted { get; set; }

        public TrackedCampaign ToTrackedCampaign() =>
            new(
                new Campaign(TenantId, CampaignId, TargetedAudienceName, ToUtc(CampaignCreationDate), UserCount),
                Enum.Parse<CampaignStatus>(Status),
                Error,
                ToUtc(CreatedAt));

        // Npgsql reads timestamptz as DateTime with Kind = Utc.
        private static DateTimeOffset ToUtc(DateTime value) =>
            new(DateTime.SpecifyKind(value, DateTimeKind.Utc));
    }
}
