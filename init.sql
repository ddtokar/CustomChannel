-- Applied by the postgres image only when the data volume is empty (first initialization).
-- The script is idempotent and does not delete data: it can also be run manually against an existing
-- local database to bring its schema up to date (see README).

-- Campaign tracking: one row per campaign started by the monolith.
-- CampaignId is unique only within a tenant, so the key is (tenant_id, campaign_id).
CREATE TABLE IF NOT EXISTS campaign_tracking
(
    id                     BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    tenant_id              UUID        NOT NULL,
    campaign_id            UUID        NOT NULL,
    targeted_audience_name TEXT        NOT NULL,
    campaign_creation_date TIMESTAMPTZ NOT NULL,
    user_count             INTEGER     NOT NULL CHECK (user_count >= 0),
    status                 TEXT        NOT NULL,
    error                  TEXT        NULL,
    created_at             TIMESTAMPTZ NOT NULL DEFAULT now(),
    CONSTRAINT uq_campaign_tracking_tenant_campaign UNIQUE (tenant_id, campaign_id)
);

-- Allowed statuses. Dropped and re-added so that an existing database also gets 'Finished'
-- (an older version of this script created the unnamed constraint campaign_tracking_status_check).
ALTER TABLE campaign_tracking DROP CONSTRAINT IF EXISTS campaign_tracking_status_check;
ALTER TABLE campaign_tracking DROP CONSTRAINT IF EXISTS ck_campaign_tracking_status;
ALTER TABLE campaign_tracking
    ADD CONSTRAINT ck_campaign_tracking_status CHECK (status IN ('InProgress', 'Failed', 'Finished'));

-- Channel settings received from the monolith's Internal API, one row per campaign.
-- A retried campaign replaces its previous settings (upsert on the same key).
CREATE TABLE IF NOT EXISTS webhook_settings
(
    id          BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    tenant_id   UUID        NOT NULL,
    campaign_id UUID        NOT NULL,
    channel_id  INTEGER     NOT NULL,
    bucket_name TEXT        NOT NULL,
    bucket_size INTEGER     NOT NULL,
    webhook_url TEXT        NOT NULL,
    saved_at    TIMESTAMPTZ NOT NULL DEFAULT now(),
    CONSTRAINT uq_webhook_settings_tenant_campaign UNIQUE (tenant_id, campaign_id),
    CONSTRAINT fk_webhook_settings_campaign
        FOREIGN KEY (tenant_id, campaign_id) REFERENCES campaign_tracking (tenant_id, campaign_id)
);
