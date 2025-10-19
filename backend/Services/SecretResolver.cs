using Azure;
using Azure.Security.KeyVault.Secrets;

namespace CopilotVoiceAvatar.Api.Services;

public interface ISecretResolver
{
    Task<string?> ResolveAsync(string? directValue, string? secretName, CancellationToken cancellationToken);
}

public sealed class SecretResolver : ISecretResolver
{
    private readonly SecretClient? _secretClient;
    private readonly ILogger<SecretResolver> _logger;

    public SecretResolver(SecretClient? secretClient, ILogger<SecretResolver> logger)
    {
        _secretClient = secretClient;
        _logger = logger;
    }

    public async Task<string?> ResolveAsync(string? directValue, string? secretName, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(directValue))
        {
            return directValue;
        }

        if (string.IsNullOrWhiteSpace(secretName))
        {
            return null;
        }

        if (_secretClient is null)
        {
            _logger.LogWarning("Secret name {SecretName} requested but Key Vault client is not configured.", secretName);
            return null;
        }

        try
        {
            KeyVaultSecret secret = await _secretClient.GetSecretAsync(secretName, cancellationToken: cancellationToken);
            return secret.Value;
        }
        catch (RequestFailedException ex)
        {
            _logger.LogError(ex, "Failed to retrieve secret {SecretName} from Key Vault.", secretName);
            throw;
        }
    }
}
