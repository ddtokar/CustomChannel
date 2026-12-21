using CustomChannel.Application.Abstractions.Results;

namespace CustomChannel.Application.Campaigns;

public static class CampaignErrors
{
    public const string AlreadyFinishedCode = "campaign_already_finished";
    public const string RegistrationFailedCode = "campaign_registration_failed";
    public const string ChannelSettingsUnavailableCode = "channel_settings_unavailable";
    public const string WebhookSettingsSaveFailedCode = "webhook_settings_save_failed";
    public const string AudienceExportPublishFailedCode = "audience_export_publish_failed";

    public static Error AlreadyFinished() =>
        Error.Conflict(AlreadyFinishedCode, "The campaign has already been processed.");

    public static Error RegistrationFailed(Exception exception) =>
        Error.Unexpected(RegistrationFailedCode, $"Campaign registration failed: {exception.Message}");

    public static Error ChannelSettingsUnavailable(Exception exception) =>
        Error.Unexpected(ChannelSettingsUnavailableCode, $"Internal API call for channel settings failed: {exception.Message}");

    public static Error WebhookSettingsSaveFailed(Exception exception) =>
        Error.Unexpected(WebhookSettingsSaveFailedCode, $"Saving webhook_settings failed: {exception.Message}");

    public static Error AudienceExportPublishFailed(Exception exception) =>
        Error.Unexpected(AudienceExportPublishFailedCode, $"Publishing the AudienceExport message failed: {exception.Message}");
}
