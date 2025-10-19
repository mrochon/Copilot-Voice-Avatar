using System.ComponentModel.DataAnnotations;

namespace CopilotVoiceAvatar.Api.Models;

public sealed record MessageRequest(
    string? ConversationId,
    string? Text,
    string? Locale,
    string? AudioContentType,
    string? AudioBase64
)
{
    public bool HasAudio => !string.IsNullOrWhiteSpace(AudioBase64);
}
