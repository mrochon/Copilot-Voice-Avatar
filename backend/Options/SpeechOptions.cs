namespace CopilotVoiceAvatar.Api.Options;

public sealed class SpeechOptions
{
    public const string ConfigurationSectionName = "Speech";

    public string? Region { get; set; }

    public string? Endpoint { get; set; }

    public string VoiceName { get; set; } = "en-US-JennyMultilingualNeural";

    public string RecognitionLocale { get; set; } = "en-US";

    public string? SubscriptionKey { get; set; }

    public string? SubscriptionSecretName { get; set; }

    public string OutputFormat { get; set; } = "audio/wav";
}
