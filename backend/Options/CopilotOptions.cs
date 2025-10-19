namespace CopilotVoiceAvatar.Api.Options;

public sealed class CopilotOptions
{
    public const string ConfigurationSectionName = "Copilot";

    public string? BotId { get; set; }

    public string? DirectLineTokenEndpoint { get; set; }

    public string? DirectLineSecret { get; set; }

    public string? DirectLineSecretName { get; set; }

    public string UserId { get; set; } = "web-user";

    public string UserName { get; set; } = "Web User";

    public string DefaultLocale { get; set; } = "en-US";

    public int ConversationCacheMinutes { get; set; } = 25;

    public int HttpRetryCount { get; set; } = 3;

    public double HttpRetryBaseDelaySeconds { get; set; } = 1.5;
}
