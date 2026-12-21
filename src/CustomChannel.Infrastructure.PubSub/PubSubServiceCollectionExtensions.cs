using CustomChannel.Application.Campaigns;
using CustomChannel.Infrastructure.PubSub.AudienceExport;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace CustomChannel.Infrastructure.PubSub;

public static class PubSubServiceCollectionExtensions
{
    /// <summary>
    /// Registers Google Cloud Pub/Sub settings and the AudienceExport publisher (<see cref="IAudienceExportPublisher"/>).
    /// Settings are validated when the host starts; the client is created on first publish.
    /// With PubSub:EmulatorHost set, the publisher connects to the emulator only.
    /// </summary>
    public static IServiceCollection AddGooglePubSub(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<PubSubOptions>()
            .Bind(configuration.GetSection(PubSubOptions.SectionName))
            .ValidateOnStart();

        services.AddSingleton<IValidateOptions<PubSubOptions>, PubSubOptionsValidator>();
        services.AddSingleton<IAudienceExportPublisher, PubSubAudienceExportPublisher>();

        return services;
    }
}
