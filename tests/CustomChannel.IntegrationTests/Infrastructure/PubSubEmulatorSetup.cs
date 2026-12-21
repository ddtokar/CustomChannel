using Google.Cloud.PubSub.V1;
using Grpc.Core;
using Testcontainers.PubSub;

// Root namespace on purpose: an NUnit SetUpFixture applies only to tests in its namespace and below.
namespace CustomChannel.IntegrationTests;

/// <summary>
/// Starts one disposable Pub/Sub Emulator container for the whole test run and creates the AudienceExport topic.
/// The application under test is pointed at it through PubSub:EmulatorHost, so tests never reach Google Cloud.
/// </summary>
[SetUpFixture]
public sealed class PubSubEmulatorSetup
{
    public const string ProjectId = "integration-tests";
    public const string AudienceExportTopicId = "audience-export-requests";

    private static PubSubContainer? _container;

    public static string EmulatorHost =>
        _container?.GetEmulatorEndpoint() ?? throw new InvalidOperationException("Pub/Sub Emulator is not started.");

    [OneTimeSetUp]
    public async Task StartAsync()
    {
        // Same image as docker-compose.yml.
        _container = new PubSubBuilder("gcr.io/google.com/cloudsdktool/google-cloud-cli:595.0.0-emulators").Build();
        await _container.StartAsync();

        PublisherServiceApiClient publisher = await new PublisherServiceApiClientBuilder
        {
            Endpoint = EmulatorHost,
            ChannelCredentials = ChannelCredentials.Insecure,
        }.BuildAsync();

        await publisher.CreateTopicAsync(TopicName.FromProjectTopic(ProjectId, AudienceExportTopicId));
    }

    [OneTimeTearDown]
    public async Task StopAsync()
    {
        if (_container is not null)
        {
            await _container.DisposeAsync();
        }
    }
}
