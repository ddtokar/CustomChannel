using System.Collections.Concurrent;
using CustomChannel.Application.Abstractions.Results;
using CustomChannel.Application.Campaigns;
using CustomChannel.Domain.Campaigns;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CustomChannel.IntegrationTests.Infrastructure;

/// <summary>
/// Test replacement of the Internal API: returns configurable settings and records "set Failed" calls,
/// so tests can assert that compensation reached the monolith.
/// </summary>
public sealed class RecordingMonolithApiClient : IMonolithApiClient
{
    public Result<ChannelSettings> SettingsResult { get; init; } =
        Result.Success(new ChannelSettings(7, "fake-bucket", 100, "https://example.invalid/fake-webhook"));

    public bool ThrowOnSetFailed { get; init; }

    public ConcurrentQueue<(Guid TenantId, Guid CampaignId)> SetFailedCalls { get; } = new();

    public Task<Result<ChannelSettings>> GetChannelSettingsAsync(Guid tenantId, Guid campaignId, CancellationToken cancellationToken) =>
        Task.FromResult(SettingsResult);

    public Task<Result> SetCampaignFailedAsync(Guid tenantId, Guid campaignId, CancellationToken cancellationToken)
    {
        SetFailedCalls.Enqueue((tenantId, campaignId));
        if (ThrowOnSetFailed)
        {
            throw new HttpRequestException("Simulated Internal API outage");
        }

        return Task.FromResult(Result.Success());
    }
}

/// <summary>Real tracking repository whose step-1 operation fails; compensation (MarkFailedAsync) stays real.</summary>
public sealed class FailingStartTrackingRepository(ICampaignTrackingRepository inner) : ICampaignTrackingRepository
{
    public Task<CampaignRegistration> TryStartAsync(Campaign campaign, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("Simulated tracking insert failure");

    public Task<bool> MarkFailedAsync(Campaign campaign, string error, CancellationToken cancellationToken) =>
        inner.MarkFailedAsync(campaign, error, cancellationToken);

    /// <summary>Wraps the application's own registration of <see cref="ICampaignTrackingRepository"/>.</summary>
    public static void Decorate(IServiceCollection services)
    {
        ServiceDescriptor original = services.Single(d => d.ServiceType == typeof(ICampaignTrackingRepository));
        services.Remove(original);
        services.AddSingleton<ICampaignTrackingRepository>(provider => new FailingStartTrackingRepository(
            (ICampaignTrackingRepository)ActivatorUtilities.CreateInstance(provider, original.ImplementationType!)));
    }
}

public sealed class FailingWebhookSettingsRepository : IWebhookSettingsRepository
{
    public Task SaveAsync(Guid tenantId, Guid campaignId, ChannelSettings settings, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("Simulated webhook_settings write failure");
}

/// <summary>Captures log entries of the application under test.</summary>
public sealed class CapturingLoggerProvider : ILoggerProvider
{
    public ConcurrentQueue<CapturedLog> Entries { get; } = new();

    public ILogger CreateLogger(string categoryName) => new CapturingLogger(categoryName, Entries);

    public void Dispose()
    {
    }

    private sealed class CapturingLogger(string category, ConcurrentQueue<CapturedLog> entries) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            entries.Enqueue(new CapturedLog(category, logLevel, formatter(state, exception), exception));
    }
}

public sealed record CapturedLog(string Category, LogLevel Level, string Message, Exception? Exception);
