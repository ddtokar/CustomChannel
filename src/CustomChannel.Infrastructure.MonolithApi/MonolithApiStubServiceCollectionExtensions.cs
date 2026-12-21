using CustomChannel.Application.Campaigns;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace CustomChannel.Infrastructure.MonolithApi;

public static class MonolithApiStubServiceCollectionExtensions
{
    /// <summary>
    /// Registers the DEMO STUB of the Internal API (<see cref="IMonolithApiClient"/>).
    /// There is no real Internal API client; replace this registration when one exists.
    /// </summary>
    public static IServiceCollection AddMonolithApiStub(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<StubMonolithApiOptions>()
            .Bind(configuration.GetSection(StubMonolithApiOptions.SectionName));

        services.AddSingleton<IMonolithApiClient, StubMonolithApiClient>();

        return services;
    }
}
