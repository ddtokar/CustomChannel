using CustomChannel.Application.Abstractions.Messaging;
using CustomChannel.Application.Campaigns;
using CustomChannel.Application.Campaigns.StartCampaign;
using Microsoft.Extensions.DependencyInjection;

namespace CustomChannel.Application;

public static class ApplicationServiceCollectionExtensions
{
    /// <summary>
    /// Registers command handlers. Their ports (repositories, Internal API client, Pub/Sub publisher)
    /// are registered by the Infrastructure projects.
    /// </summary>
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddScoped<ICommandHandler<StartCampaignCommand, CampaignRegistration>, StartCampaignCommandHandler>();

        return services;
    }
}
