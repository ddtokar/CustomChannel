using System.Net;
using System.Net.Http.Json;
using CustomChannel.Application.Abstractions.Results;
using CustomChannel.Application.Campaigns;
using CustomChannel.Domain.Campaigns;
using CustomChannel.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CustomChannel.IntegrationTests.Campaigns;

/// <summary>
/// Failure branches and compensation. PostgreSQL and the Pub/Sub Emulator are real; the Internal API is replaced
/// by <see cref="RecordingMonolithApiClient"/> to observe "set Failed" calls, and where a failure cannot be caused
/// through real infrastructure, one dependency is replaced by a failing test double (named in each test).
/// </summary>
[TestFixture]
public sealed class StartCampaignFailureTests
{
    private const string StartUrl = "/api/campaigns/start";

    [Test]
    public async Task Start_WhenTrackingRecordCannotBeCreated_MarksFailedLocally_AndNotifiesMonolith()
    {
        // Double: the tracking insert throws (FailingStartTrackingRepository); its MarkFailedAsync is the real one.
        var monolith = new RecordingMonolithApiClient();
        await using var topic = await AudienceExportTopicProbe.CreateAsync();
        await using var factory = new CustomChannelApiFactory(topic.TopicId, services =>
        {
            FailingStartTrackingRepository.Decorate(services);
            services.AddSingleton<IMonolithApiClient>(monolith);
        });
        var request = StartCampaignApiTests.NewRequest(audience: "Step 1 fails");

        using HttpResponseMessage response = await factory.CreateClient().PostAsJsonAsync(StartUrl, request);

        await AssertProblemAsync(response, HttpStatusCode.InternalServerError, CampaignErrors.RegistrationFailedCode);
        var row = (await CampaignTrackingTable.GetAsync(request.TenantId!.Value, request.CampaignId!.Value)).Single();
        Assert.That(row.Status, Is.EqualTo(nameof(CampaignStatus.Failed)));
        Assert.That(row.Error, Does.StartWith(CampaignErrors.RegistrationFailedCode));
        Assert.That(monolith.SetFailedCalls, Is.EqualTo(new[] { (request.TenantId.Value, request.CampaignId.Value) }));
        Assert.That(await topic.CollectAsync(), Is.Empty);
    }

    [Test]
    public async Task Start_WhenInternalApiReturnsNoSettings_MarksFailed_NotifiesMonolith_DoesNotPublish()
    {
        var monolith = new RecordingMonolithApiClient
        {
            SettingsResult = Result.Failure<ChannelSettings>(
                Error.Failure("channel_settings_not_found", "The monolith has no channel settings for the campaign.")),
        };
        await using var topic = await AudienceExportTopicProbe.CreateAsync();
        await using var factory = new CustomChannelApiFactory(
            topic.TopicId, services => services.AddSingleton<IMonolithApiClient>(monolith));
        var request = StartCampaignApiTests.NewRequest(audience: "No settings");

        using HttpResponseMessage response = await factory.CreateClient().PostAsJsonAsync(StartUrl, request);

        await AssertProblemAsync(response, HttpStatusCode.UnprocessableEntity, "channel_settings_not_found");
        await AssertCompensatedAsync(request.TenantId!.Value, request.CampaignId!.Value, "channel_settings_not_found", monolith);
        Assert.That(await CampaignTrackingTable.GetWebhookSettingsAsync(request.TenantId.Value, request.CampaignId.Value),
            Is.Empty);
        Assert.That(await topic.CollectAsync(), Is.Empty);
    }

    [Test]
    public async Task Start_WhenSavingWebhookSettingsFails_MarksFailed_NotifiesMonolith_DoesNotPublish()
    {
        // Double: webhook_settings write throws (FailingWebhookSettingsRepository).
        var monolith = new RecordingMonolithApiClient();
        await using var topic = await AudienceExportTopicProbe.CreateAsync();
        await using var factory = new CustomChannelApiFactory(topic.TopicId, services =>
        {
            services.AddSingleton<IMonolithApiClient>(monolith);
            services.AddSingleton<IWebhookSettingsRepository, FailingWebhookSettingsRepository>();
        });
        var request = StartCampaignApiTests.NewRequest(audience: "Settings not saved");

        using HttpResponseMessage response = await factory.CreateClient().PostAsJsonAsync(StartUrl, request);

        await AssertProblemAsync(response, HttpStatusCode.InternalServerError, CampaignErrors.WebhookSettingsSaveFailedCode);
        await AssertCompensatedAsync(
            request.TenantId!.Value, request.CampaignId!.Value, CampaignErrors.WebhookSettingsSaveFailedCode, monolith);
        Assert.That(await topic.CollectAsync(), Is.Empty);
    }

    [Test]
    public async Task Start_WhenPublishFails_MarksFailed_NotifiesMonolith_ReturnsPublishError()
    {
        // Real failure: the configured topic is never created in the emulator (no probe on purpose),
        // so the real publisher gets NotFound.
        var monolith = new RecordingMonolithApiClient();
        await using var factory = new CustomChannelApiFactory(
            AudienceExportTopicProbe.NewTopicId(), services => services.AddSingleton<IMonolithApiClient>(monolith));
        var request = StartCampaignApiTests.NewRequest(audience: "Publish fails");

        using HttpResponseMessage response = await factory.CreateClient().PostAsJsonAsync(StartUrl, request);

        await AssertProblemAsync(response, HttpStatusCode.InternalServerError, CampaignErrors.AudienceExportPublishFailedCode);
        await AssertCompensatedAsync(
            request.TenantId!.Value, request.CampaignId!.Value, CampaignErrors.AudienceExportPublishFailedCode, monolith);
        Assert.That(await CampaignTrackingTable.GetWebhookSettingsAsync(request.TenantId.Value, request.CampaignId.Value),
            Has.Count.EqualTo(1), "Step 2 had completed before the publish failed.");
    }

    [Test]
    public async Task Start_WhenCompensationFails_ReturnsOriginalError_AndLogsCompensationFailureSeparately()
    {
        // Step 2 fails (no settings) and the compensating Internal API call throws as well.
        var monolith = new RecordingMonolithApiClient
        {
            SettingsResult = Result.Failure<ChannelSettings>(
                Error.Failure("channel_settings_not_found", "The monolith has no channel settings for the campaign.")),
            ThrowOnSetFailed = true,
        };
        var logs = new CapturingLoggerProvider();
        // Step 2 fails, nothing is published: the unique topic is not created and would only fail a stray publish.
        await using var factory = new CustomChannelApiFactory(AudienceExportTopicProbe.NewTopicId(), services =>
        {
            services.AddSingleton<IMonolithApiClient>(monolith);
            services.AddSingleton<ILoggerProvider>(logs);
        });
        var request = StartCampaignApiTests.NewRequest(audience: "Compensation fails");

        using HttpResponseMessage response = await factory.CreateClient().PostAsJsonAsync(StartUrl, request);

        await AssertProblemAsync(response, HttpStatusCode.UnprocessableEntity, "channel_settings_not_found");
        var compensationError = logs.Entries.SingleOrDefault(e =>
            e.Level == LogLevel.Error && e.Message.StartsWith("Compensation failed: Internal API"));
        Assert.That(compensationError, Is.Not.Null, "The compensation failure is logged as its own error.");
        Assert.That(compensationError!.Exception, Is.TypeOf<HttpRequestException>());
        Assert.That(compensationError.Message, Does.Contain("channel_settings_not_found"));

        // The other compensation (local status) is independent and still happened.
        var row = (await CampaignTrackingTable.GetAsync(request.TenantId!.Value, request.CampaignId!.Value)).Single();
        Assert.That(row.Status, Is.EqualTo(nameof(CampaignStatus.Failed)));
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.That(response.StatusCode, Is.EqualTo(status));
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.That(problem!.Extensions["code"]!.ToString(), Is.EqualTo(code));
    }

    private static async Task AssertCompensatedAsync(
        Guid tenantId,
        Guid campaignId,
        string errorCode,
        RecordingMonolithApiClient monolith)
    {
        var row = (await CampaignTrackingTable.GetAsync(tenantId, campaignId)).Single();
        Assert.That(row.Status, Is.EqualTo(nameof(CampaignStatus.Failed)));
        Assert.That(row.Error, Does.StartWith(errorCode));
        Assert.That(monolith.SetFailedCalls, Is.EqualTo(new[] { (tenantId, campaignId) }));
    }
}
