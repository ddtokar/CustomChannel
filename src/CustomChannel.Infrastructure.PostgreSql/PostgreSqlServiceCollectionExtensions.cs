using CustomChannel.Application.Campaigns;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;

namespace CustomChannel.Infrastructure.PostgreSql;

public static class PostgreSqlServiceCollectionExtensions
{
    /// <summary>
    /// Registers the PostgreSQL data source and repositories. The connection string is read from
    /// <c>ConnectionStrings:PostgreSql</c> (or the environment variable <c>ConnectionStrings__PostgreSql</c>)
    /// and validated when the host starts. No connection is opened here.
    /// </summary>
    public static IServiceCollection AddPostgreSql(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<PostgreSqlOptions>()
            .Configure(options => options.ConnectionString =
                configuration.GetConnectionString(PostgreSqlOptions.ConnectionStringName) ?? string.Empty)
            .Validate(
                options => !string.IsNullOrWhiteSpace(options.ConnectionString),
                $"Required configuration key 'ConnectionStrings:{PostgreSqlOptions.ConnectionStringName}' is missing or empty. " +
                $"Set it in appsettings.Development.json (not committed) or the environment variable " +
                $"'ConnectionStrings__{PostgreSqlOptions.ConnectionStringName}'.")
            .ValidateOnStart();

        services.AddSingleton(provider =>
            NpgsqlDataSource.Create(provider.GetRequiredService<IOptions<PostgreSqlOptions>>().Value.ConnectionString));

        services.AddSingleton<ICampaignTrackingRepository, DapperCampaignTrackingRepository>();
        services.AddSingleton<IWebhookSettingsRepository, DapperWebhookSettingsRepository>();

        return services;
    }
}
