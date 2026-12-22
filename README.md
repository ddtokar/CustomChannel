# CustomChannel

> **Status:** HTTP API for starting a campaign: tracking in PostgreSQL → channel settings from the Internal API
> (**demo stub**, no real client) → publish an AudienceExport request to Pub/Sub. Integration tests use
> PostgreSQL and the Pub/Sub Emulator. AudienceExport / Notification Service responses and the `Finished` status are not implemented.

A .NET 10 (LTS) solution built using Onion Architecture.

## Directory structure

```
CustomChannel.slnx
Directory.Build.props        # shared build settings (net10.0, Nullable, ImplicitUsings)
.editorconfig
.gitignore
src/
  CustomChannel.Domain/          # core: entities and domain rules
  CustomChannel.Application/     # use cases and interfaces (ports)
  CustomChannel.Infrastructure.PostgreSql/   # Dapper + Npgsql: campaign_tracking and webhook_settings repositories
  CustomChannel.Infrastructure.MonolithApi/  # monolith Internal API (currently a demo stub only)
  CustomChannel.Infrastructure.PubSub/       # Google Pub/Sub: AudienceExport publisher
  CustomChannel.Worker/          # entry point, composition root, appsettings.json
tests/
  CustomChannel.UnitTests/
  CustomChannel.IntegrationTests/
```

## Onion Architecture layers

Dependencies point inward only:

```
Worker ──► Infrastructure ──► Application ──► Domain
   └──────────────────────────►┘
```

| Layer | Purpose | References |
|------|-----------|--------------|
| **Domain** | Center of the architecture: entities, value objects, and domain rules. Has no dependencies. | — |
| **Application** | Use cases and interfaces the application needs from the outside world. | Domain |
| **Infrastructure** | Concrete interface implementations: Pub/Sub, PostgreSQL, and Cloud Storage. | Application, Domain |
| **Worker** | Outer layer: process startup, configuration, and dependency composition (DI). | Application, Infrastructure |

`CustomChannel.Infrastructure.PubSub` is a separate Google Pub/Sub adapter. It only publishes requests to AudienceExport.
The application does not read incoming Pub/Sub messages.
`CustomChannel.Worker` is an ASP.NET Core host: HTTP API and composition root.

## HTTP API: start a campaign

`POST /api/campaigns/start` (locally: `http://localhost:5080`, `CustomChannel.Worker` profile):

```json
{
  "tenantId": "8f6a1c2e-1d3b-4c5a-9e7f-0a1b2c3d4e5f",
  "campaignId": "3c2b1a09-8f7e-4d6c-5b4a-392817161514",
  "targetedAudienceName": "Loyal customers",
  "campaignCreationDate": "2026-12-01T10:30:00+00:00",
  "userCount": 1500
}
```

| Response | What it confirms |
|---|---|
| `202 Accepted` (`outcome: Started` / `Restarted`) | A new campaign or a retry after `Failed`: the `InProgress` record is stored, settings are saved to `webhook_settings`, and the AudienceExport request has been accepted by the Pub/Sub broker. AudienceExport has not completed its work yet. |
| `200 OK` (`outcome: AlreadyInProgress`) | The campaign is already being processed; nothing is started or changed. |
| `409 Conflict` (`code: campaign_already_finished`) | The campaign has status `Finished`; nothing is changed. |
| `400` | The request is invalid (`ValidationProblem`); nothing is stored. |
| `422` / `500` (`code` in ProblemDetails) | A step failed (expected / unexpected error); compensation was attempted: local status set to `Failed` + a `Failed` status request sent to the monolith (best effort). A subsequent request restarts the campaign. |

Flow (`StartCampaignCommandHandler`, steps are explicit methods):
1. `campaign_tracking`: atomic upsert — no record → `InProgress`; `Failed` → back to `InProgress` with the request data;
   `InProgress` / `Finished` → no changes.
2. Internal API (`IMonolithApiClient`, currently `StubMonolithApiClient`) → channel settings → upsert into `webhook_settings`.
3. Publish `AudienceExportRequestMessage` to `PubSub:AudienceExportTopicId`.

If a step fails, the handler runs compensation: `MarkFailedAsync` (locally) and `SetCampaignFailedAsync` (monolith);
compensation errors are logged separately, and the original step error is returned to the client.

## Tests

`tests/CustomChannel.IntegrationTests` — NUnit + `WebApplicationFactory<Program>` + Testcontainers:
PostgreSQL (`postgres:17`, schema from `init.sql`) and Pub/Sub Emulator (`google-cloud-cli:595.0.0-emulators`).
Docker must be running; Google Cloud and production resources are not used.

Containers are shared for the whole test run; tests run in parallel (`Parallelization.cs`). Data is isolated using
new GUIDs, a separate `CustomChannelApiFactory` per test, and a per-test topic named `audience-export-{guid}` with a subscription
(`AudienceExportTopicProbe`). Its ID is passed to the application through `PubSub:AudienceExportTopicId`. There is no shared topic:
a subscription does not isolate tests on a shared topic, because each subscription receives copies of messages published to that topic.

```powershell
dotnet test CustomChannel.slnx
```

## Local settings and GCP credentials

Settings template: `src/CustomChannel.Worker/appsettings.json`. It contains no secrets:
only `PubSub:ProjectId` is set; the other values are empty (`PubSub:AudienceExportTopicId`, `PubSub:EmulatorHost`,
Cloud Storage bucket, PostgreSQL connection string).
**Do not put real values in this file.**

Set values later as follows:

- **Local values:** `appsettings.Development.json` next to `appsettings.json`
  (the Generic Host loads it only when `DOTNET_ENVIRONMENT=Development` is set).
  This file is excluded through `.gitignore`.
- **Environment variables:** for example, `PubSub__ProjectId`, `PubSub__AudienceExportTopicId`,
  `ConnectionStrings__PostgreSql`. They override values from JSON files.
  `.env` files are ignored by Git; if needed, you can add a secret-free `.env.example`.
- **GCP credentials:** locally, use Application Default Credentials
  (`gcloud auth application-default login`) or the `GOOGLE_APPLICATION_CREDENTIALS` environment variable
  pointing to a key file **outside the repository**. In the cloud, use an attached service account without a key file.

Never commit passwords, tokens, service account JSON files, or `.env` files containing secrets.

## Local PostgreSQL

Tables (schema: `init.sql` in the repository root; access: Dapper + Npgsql):

- `campaign_tracking` — campaigns started by the monolith; `UNIQUE (tenant_id, campaign_id)`,
  statuses `InProgress` / `Failed` / `Finished`.
- `webhook_settings` — channel settings from the Internal API (ChannelId, bucket, webhook URL); `UNIQUE (tenant_id, campaign_id)`,
  foreign key to `campaign_tracking`.

### Start

The password is not stored in the repository. Set it in the current PowerShell session (or in a local `.env`
next to `docker-compose.yml` — this file is ignored by Git) and start the container from the repository root:

```powershell
$env:POSTGRES_PASSWORD = "<your-local-password>"
docker compose up -d postgres
docker compose ps                     # container status
docker compose logs postgres          # on first startup, the log shows 001-init.sql being run
docker compose exec postgres psql -U customchannel -d customchannel -c "\d campaign_tracking"
```

If the volume was created earlier, it does not contain the new tables or the `Finished` status: recreate the database (see below)
or apply `init.sql` manually — it is idempotent (`CREATE TABLE IF NOT EXISTS`, status CHECK constraint is recreated)
and does not delete data:

```powershell
Get-Content init.sql | docker compose exec -T postgres psql -U customchannel -d customchannel
```

### When `init.sql` is applied

`init.sql` is mounted in `/docker-entrypoint-initdb.d`. The postgres image runs scripts from this directory
**only when initializing an empty data volume** (`postgres-data`). On later `up` commands or restarts,
the script is not run, and changes to `init.sql` are not applied to the existing database.

To recreate the local database and apply `init.sql` again:

```powershell
docker compose down -v                # WARNING: deletes the postgres-data volume and ALL local database data
docker compose up -d postgres
```

### Connection string

Key: `ConnectionStrings:PostgreSql` (environment variable: `ConnectionStrings__PostgreSql`).
It is checked when the host starts: if empty, the application will not start and will name the missing key.

- Application launched from the IDE (Debug) on the host — use `Host=localhost`:
  `Host=localhost;Port=5432;Database=customchannel;Username=customchannel;Password=<your-local-password>`
  Set it in `appsettings.Development.json` (not committed) or as an environment variable.
- Application launched inside the same Compose project — hostname = service name `postgres`:
  `Host=postgres;Port=5432;Database=customchannel;Username=customchannel;Password=...`

## Local Pub/Sub Emulator

If `PubSub:EmulatorHost` is set, all Pub/Sub clients connect only to the emulator (without credentials)
and never to Google Cloud. In `appsettings.Development.json`: `"EmulatorHost": "localhost:8085"`,
`"AudienceExportTopicId": "audience-export-requests"`. In `appsettings.json` (template), both values are empty:
the production topic name has not been defined.

The emulator stores data in memory: the topic must be created again after each start (using the emulator REST API).
To view published messages, create a subscription and pull messages:

```powershell
docker compose up -d pubsub-emulator
$project = "customchannel-lab"   # PubSub:ProjectId from appsettings.Development.json
Invoke-RestMethod -Method Put "http://localhost:8085/v1/projects/$project/topics/audience-export-requests"
Invoke-RestMethod -Method Put "http://localhost:8085/v1/projects/$project/subscriptions/audience-export-debug" `
  -ContentType "application/json" -Body (@{ topic = "projects/$project/topics/audience-export-requests" } | ConvertTo-Json)

# after POST /api/campaigns/start:
$pulled = Invoke-RestMethod -Method Post "http://localhost:8085/v1/projects/$project/subscriptions/audience-export-debug:pull" `
  -ContentType "application/json" -Body '{"maxMessages":10}'
$pulled.receivedMessages | ForEach-Object { [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($_.message.data)) }
```

If the emulator or topic is not running/available, step 3 fails: the campaign becomes `Failed`, and the response is `500 audience_export_publish_failed`.

## Monolith Internal API — demo stub

`StubMonolithApiClient` (registered explicitly through `AddMonolithApiStub` in `Program.cs`) **does not call the monolith**:
it returns the same channel settings for all campaigns (values from the `MonolithApiStub` section, with defaults in code)
and only writes a log entry saying “set status to Failed”. This is not a production integration.
