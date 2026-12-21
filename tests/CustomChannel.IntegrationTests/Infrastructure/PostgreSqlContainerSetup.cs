using Testcontainers.PostgreSql;

// Root namespace on purpose: an NUnit SetUpFixture applies only to tests in its namespace and below.
namespace CustomChannel.IntegrationTests;

/// <summary>
/// Starts one disposable PostgreSQL container for the whole test run and applies init.sql.
/// Requires a running Docker engine. Tests isolate data by using new GUIDs, so no cleanup between tests is needed.
/// </summary>
[SetUpFixture]
public sealed class PostgreSqlContainerSetup
{
    private static PostgreSqlContainer? _container;

    public static string ConnectionString =>
        _container?.GetConnectionString() ?? throw new InvalidOperationException("PostgreSQL container is not started.");

    [OneTimeSetUp]
    public async Task StartAsync()
    {
        // Same image as docker-compose.yml.
        _container = new PostgreSqlBuilder("postgres:17").Build();

        await _container.StartAsync();

        string script = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "init.sql"));
        var result = await _container.ExecScriptAsync(script);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException($"init.sql failed: {result.Stderr}");
        }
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
