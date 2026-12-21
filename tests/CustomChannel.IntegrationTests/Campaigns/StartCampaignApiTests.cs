using System.Net;
using System.Net.Http.Json;
using CustomChannel.Application.Campaigns;
using CustomChannel.Domain.Campaigns;
using CustomChannel.IntegrationTests.Infrastructure;
using CustomChannel.Worker.Campaigns;
using Microsoft.AspNetCore.Mvc;

namespace CustomChannel.IntegrationTests.Campaigns;

/// <summary>
/// Integration tests without test doubles: HTTP boundary (WebApplicationFactory, real DI graph),
/// real PostgreSQL (Testcontainers), real Pub/Sub Emulator (Testcontainers) and the application's own
/// Internal API demo stub (fixed settings from configuration).
/// Every test uses new GUIDs, its own application instance and its own emulator topic + subscription,
/// so tests do not share data and can run in parallel.
/// </summary>
[TestFixture]
public sealed class StartCampaignApiTests
{
    private const string StartUrl = "/api/campaigns/start";

    [Test]
    public async Task Start_NewCampaign_Returns202_StoresTrackingAndSettings_PublishesAudienceExportMessage()
    {
        await using var topic = await AudienceExportTopicProbe.CreateAsync();
        await using var factory = new CustomChannelApiFactory(topic.TopicId);
        using HttpClient client = factory.CreateClient();
        var request = NewRequest(audience: "Loyal customers");

        using HttpResponseMessage response = await client.PostAsJsonAsync(StartUrl, request);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Accepted));
        var body = await response.Content.ReadFromJsonAsync<StartCampaignResponse>();
        Assert.That(body!.Outcome, Is.EqualTo(nameof(StartOutcome.Started)));
        Assert.That(body.Status, Is.EqualTo(nameof(CampaignStatus.InProgress)));

        var row = (await CampaignTrackingTable.GetAsync(request.TenantId!.Value, request.CampaignId!.Value)).Single();
        Assert.Multiple(() =>
        {
            Assert.That(row.Status, Is.EqualTo(nameof(CampaignStatus.InProgress)),
                "Publishing does not finish the campaign: AudienceExport has not completed yet.");
            Assert.That(row.TargetedAudienceName, Is.EqualTo("Loyal customers"));
            Assert.That(new DateTimeOffset(row.CampaignCreationDate, TimeSpan.Zero),
                Is.EqualTo(request.CampaignCreationDate!.Value));
            Assert.That(row.UserCount, Is.EqualTo(request.UserCount));
            Assert.That(row.Error, Is.Null);
            Assert.That(row.CreatedAt, Is.EqualTo(DateTime.UtcNow).Within(TimeSpan.FromMinutes(1)));
        });

        var settings = (await CampaignTrackingTable.GetWebhookSettingsAsync(request.TenantId.Value, request.CampaignId.Value)).Single();
        Assert.Multiple(() =>
        {
            Assert.That(settings.ChannelId, Is.EqualTo(CustomChannelApiFactory.StubChannelId));
            Assert.That(settings.BucketName, Is.EqualTo(CustomChannelApiFactory.StubBucketName));
            Assert.That(settings.BucketSize, Is.EqualTo(CustomChannelApiFactory.StubBucketSize));
            Assert.That(settings.WebhookUrl, Is.EqualTo(CustomChannelApiFactory.StubWebhookUrl));
        });

        var message = (await topic.CollectAsync()).Single();
        Assert.Multiple(() =>
        {
            Assert.That(message.TenantId, Is.EqualTo(request.TenantId.Value));
            Assert.That(message.CampaignId, Is.EqualTo(request.CampaignId.Value));
            Assert.That(message.ChannelId, Is.EqualTo(CustomChannelApiFactory.StubChannelId));
            Assert.That(message.BucketName, Is.EqualTo(CustomChannelApiFactory.StubBucketName));
            Assert.That(message.BucketSize, Is.EqualTo(CustomChannelApiFactory.StubBucketSize));
            Assert.That(message.WebhookUrl, Is.EqualTo(CustomChannelApiFactory.StubWebhookUrl));
        });
    }

    [Test]
    public async Task Start_RepeatWhileInProgress_Returns200AlreadyInProgress_ChangesNothing_PublishesOnce()
    {
        await using var topic = await AudienceExportTopicProbe.CreateAsync();
        await using var factory = new CustomChannelApiFactory(topic.TopicId);
        using HttpClient client = factory.CreateClient();
        var first = NewRequest(audience: "Original audience");
        var repeated = first with { TargetedAudienceName = "Changed audience", UserCount = 999 };

        using HttpResponseMessage firstResponse = await client.PostAsJsonAsync(StartUrl, first);
        using HttpResponseMessage repeatedResponse = await client.PostAsJsonAsync(StartUrl, repeated);

        Assert.That(firstResponse.StatusCode, Is.EqualTo(HttpStatusCode.Accepted));
        Assert.That(repeatedResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        StartCampaignResponse? repeatedBody = await repeatedResponse.Content.ReadFromJsonAsync<StartCampaignResponse>();
        Assert.That(repeatedBody!.Outcome, Is.EqualTo(nameof(StartOutcome.AlreadyInProgress)));
        Assert.That(repeatedBody.TargetedAudienceName, Is.EqualTo("Original audience"));

        CampaignTrackingRow row = (await CampaignTrackingTable.GetAsync(first.TenantId!.Value, first.CampaignId!.Value)).Single();
        Assert.That(row.TargetedAudienceName, Is.EqualTo("Original audience"));
        Assert.That(row.UserCount, Is.EqualTo(first.UserCount));
        Assert.That(row.Status, Is.EqualTo(nameof(CampaignStatus.InProgress)));

        Assert.That(await topic.CollectAsync(), Has.Count.EqualTo(1), "Only the first request publishes.");
    }

    [Test]
    public async Task Start_ConcurrentIdenticalRequests_RunTheFlowOnce()
    {
        await using var topic = await AudienceExportTopicProbe.CreateAsync();
        await using var factory = new CustomChannelApiFactory(topic.TopicId);
        using HttpClient client = factory.CreateClient();
        var request = NewRequest(audience: "Concurrent");

        HttpResponseMessage[] responses = await Task.WhenAll(
            Enumerable.Range(0, 10).Select(_ => client.PostAsJsonAsync(StartUrl, request)));

        try
        {
            Assert.That(responses.Count(r => r.StatusCode == HttpStatusCode.Accepted), Is.EqualTo(1));
            Assert.That(responses.Count(r => r.StatusCode == HttpStatusCode.OK), Is.EqualTo(9));
            Assert.That(await CampaignTrackingTable.GetAsync(request.TenantId!.Value, request.CampaignId!.Value),
                Has.Count.EqualTo(1));
            Assert.That(await topic.CollectAsync(), Has.Count.EqualTo(1));
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }
    }

    [Test]
    public async Task Start_RetryOfFailedCampaign_ReusesRecord_RunsStepsAgain()
    {
        await using var topic = await AudienceExportTopicProbe.CreateAsync();
        await using var factory = new CustomChannelApiFactory(topic.TopicId);
        using HttpClient client = factory.CreateClient();
        var request = NewRequest(audience: "New attempt audience");
        await CampaignTrackingTable.SeedAsync(
            request.TenantId!.Value, request.CampaignId!.Value, "Old attempt audience", "Failed", "previous_error: boom");

        using HttpResponseMessage response = await client.PostAsJsonAsync(StartUrl, request);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Accepted));
        var body = await response.Content.ReadFromJsonAsync<StartCampaignResponse>();
        Assert.That(body!.Outcome, Is.EqualTo(nameof(StartOutcome.Restarted)));

        var row = (await CampaignTrackingTable.GetAsync(request.TenantId.Value, request.CampaignId.Value)).Single();
        Assert.Multiple(() =>
        {
            Assert.That(row.Status, Is.EqualTo(nameof(CampaignStatus.InProgress)));
            Assert.That(row.Error, Is.Null, "The previous error is cleared.");
            Assert.That(row.TargetedAudienceName, Is.EqualTo("New attempt audience"),
                "A retry uses the data of the current request.");
            Assert.That(row.CreatedAt, Is.EqualTo(new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc)),
                "The existing record is reused, not recreated.");
        });

        Assert.That(await CampaignTrackingTable.GetWebhookSettingsAsync(request.TenantId.Value, request.CampaignId.Value),
            Has.Count.EqualTo(1));
        Assert.That(await topic.CollectAsync(), Has.Count.EqualTo(1));
    }

    [Test]
    public async Task Start_FinishedCampaign_Returns409_ChangesNothing_DoesNotPublish()
    {
        await using var topic = await AudienceExportTopicProbe.CreateAsync();
        await using var factory = new CustomChannelApiFactory(topic.TopicId);
        using HttpClient client = factory.CreateClient();
        var request = NewRequest(audience: "Changed audience");
        await CampaignTrackingTable.SeedAsync(
            request.TenantId!.Value, request.CampaignId!.Value, "Finished audience", "Finished");

        using HttpResponseMessage response = await client.PostAsJsonAsync(StartUrl, request);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.That(problem!.Extensions["code"]!.ToString(), Is.EqualTo(CampaignErrors.AlreadyFinishedCode));

        var row = (await CampaignTrackingTable.GetAsync(request.TenantId.Value, request.CampaignId.Value)).Single();
        Assert.That(row.Status, Is.EqualTo(nameof(CampaignStatus.Finished)));
        Assert.That(row.TargetedAudienceName, Is.EqualTo("Finished audience"));
        Assert.That(await CampaignTrackingTable.GetWebhookSettingsAsync(request.TenantId.Value, request.CampaignId.Value),
            Is.Empty);
        Assert.That(await topic.CollectAsync(), Is.Empty);
    }

    [Test]
    public async Task Start_SameCampaignIdForDifferentTenants_CreatesIndependentCampaigns()
    {
        await using var topic = await AudienceExportTopicProbe.CreateAsync();
        await using var factory = new CustomChannelApiFactory(topic.TopicId);
        using HttpClient client = factory.CreateClient();
        var tenantA = NewRequest(audience: "Tenant A audience");
        var tenantB = tenantA with { TenantId = Guid.NewGuid(), TargetedAudienceName = "Tenant B audience" };

        using HttpResponseMessage responseA = await client.PostAsJsonAsync(StartUrl, tenantA);
        using HttpResponseMessage responseB = await client.PostAsJsonAsync(StartUrl, tenantB);

        Assert.That(responseA.StatusCode, Is.EqualTo(HttpStatusCode.Accepted));
        Assert.That(responseB.StatusCode, Is.EqualTo(HttpStatusCode.Accepted));

        var rowsA = await CampaignTrackingTable.GetAsync(tenantA.TenantId!.Value, tenantA.CampaignId!.Value);
        var rowsB = await CampaignTrackingTable.GetAsync(tenantB.TenantId!.Value, tenantB.CampaignId!.Value);
        Assert.That(rowsA.Single().TargetedAudienceName, Is.EqualTo("Tenant A audience"));
        Assert.That(rowsB.Single().TargetedAudienceName, Is.EqualTo("Tenant B audience"));

        var messages = await topic.CollectAsync();
        Assert.That(messages.Select(m => m.TenantId),
            Is.EquivalentTo(new[] { tenantA.TenantId.Value, tenantB.TenantId.Value }));
    }

    [Test]
    public async Task Start_InvalidRequest_Returns400_StoresNothing()
    {
        // Rejected before any step runs: the topic is not created.
        await using var factory = new CustomChannelApiFactory(AudienceExportTopicProbe.NewTopicId());
        using HttpClient client = factory.CreateClient();
        var request = NewRequest(audience: " ") with { UserCount = -1 };

        using HttpResponseMessage response = await client.PostAsJsonAsync(StartUrl, request);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        var body = await response.Content.ReadAsStringAsync();
        Assert.That(body, Does.Contain(nameof(StartCampaignRequest.TargetedAudienceName)));
        Assert.That(body, Does.Contain(nameof(StartCampaignRequest.UserCount)));
        Assert.That(await CampaignTrackingTable.GetAsync(request.TenantId!.Value, request.CampaignId!.Value), Is.Empty);
    }

    internal static StartCampaignRequest NewRequest(string audience) =>
        new(
            TenantId: Guid.NewGuid(),
            CampaignId: Guid.NewGuid(),
            TargetedAudienceName: audience,
            // Whole seconds and UTC: PostgreSQL stores microseconds and timestamptz is returned in UTC.
            CampaignCreationDate: new DateTimeOffset(2026, 12, 1, 10, 30, 0, TimeSpan.Zero),
            UserCount: 1500);
}
