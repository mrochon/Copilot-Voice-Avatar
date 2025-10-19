namespace CopilotVoiceAvatar.Api.Options;

public sealed class KeyVaultOptions
{
    public const string ConfigurationSectionName = "KeyVault";

    public string? VaultUri { get; set; }
}
