using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace CustomChannel.IntegrationTests.Infrastructure;

/// <summary>
/// Hosts the real application in memory with its real DI graph, pointed at the test containers:
/// PostgreSQL (Testcontainers) and the Pub/Sub Emulator (PubSub:EmulatorHost — never Google Cloud).
/// Environment "Testing" keeps the developer's appsettings.Development.json out of the tests.
/// Every factory gets its own AudienceExport topic ID (usually <see cref="AudienceExportTopicProbe.TopicId"/>), so the
/// application in one test never publishes into another test's topic. The value is added to configuration before the
/// host starts; the publisher reads it from options on each publish.
/// The Internal API is the application's own demo stub unless a test replaces it.
/// </summary>
public sealed class CustomChannelApiFactory(
    string audienceExportTopicId,
    Action<IServiceCollection>? configureServices = null,
    IReadOnlyDictionary<string, string?>? settings = null)
    : WebApplicationFactory<Program>
{
    public const int StubChannelId = 42;
    public const string StubBucketName = "test-bucket";
    public const int StubBucketSize = 5000;
    public const string StubWebhookUrl = "https://example.invalid/test-webhook";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        var configuration = new Dictionary<string, string?>
        {
            ["ConnectionStrings:PostgreSql"] = PostgreSqlContainerSetup.ConnectionString,
            ["PubSub:EmulatorHost"] = PubSubEmulatorSetup.EmulatorHost,
            ["PubSub:ProjectId"] = PubSubEmulatorSetup.ProjectId,
            ["PubSub:AudienceExportTopicId"] = audienceExportTopicId,
            ["MonolithApiStub:ChannelId"] = StubChannelId.ToString(),
            ["MonolithApiStub:BucketName"] = StubBucketName,
            ["MonolithApiStub:BucketSize"] = StubBucketSize.ToString(),
            ["MonolithApiStub:WebhookUrl"] = StubWebhookUrl,
        };

        foreach (var (key, value) in settings ?? new Dictionary<string, string?>())
        {
            configuration[key] = value;
        }

        builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(configuration));

        if (configureServices is not null)
        {
            builder.ConfigureTestServices(configureServices);
        }
    }
}
