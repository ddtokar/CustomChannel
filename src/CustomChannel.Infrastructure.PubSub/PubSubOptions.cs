namespace CustomChannel.Infrastructure.PubSub;

/// <summary>
/// Settings bound from the "PubSub" configuration section.
/// </summary>
internal sealed class PubSubOptions
{
    public const string SectionName = "PubSub";

    public string ProjectId { get; set; } = string.Empty;

    /// <summary>Outgoing topic for AudienceExport requests.</summary>
    public string AudienceExportTopicId { get; set; } = string.Empty;

    /// <summary>
    /// "host:port" of a Pub/Sub Emulator (e.g. "localhost:8085"). When set, all clients connect to the emulator
    /// without credentials and never to Google Cloud. Empty means Google Cloud with Application Default Credentials.
    /// </summary>
    public string? EmulatorHost { get; set; }

    public bool UsesEmulator => !string.IsNullOrWhiteSpace(EmulatorHost);
}
