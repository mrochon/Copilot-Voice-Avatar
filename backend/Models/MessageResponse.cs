namespace CopilotVoiceAvatar.Api.Models;

public sealed record MessageResponse(
    string ConversationId,
    string Text,
    IReadOnlyList<ActivityDto> Activities,
    SpeechSynthesisPayload? Speech
);

public sealed record SpeechSynthesisPayload(
    string AudioBase64,
    string ContentType,
    IReadOnlyList<SpeechViseme> Visemes
);

public sealed record SpeechViseme(
    int Id,
    double TimeSeconds,
    double DurationSeconds
);

public sealed record ActivityDto(
    string Id,
    string Type,
    string? From,
    string? Text,
    IReadOnlyList<AttachmentDto> Attachments
);

public sealed record AttachmentDto(
    string ContentType,
    object? Content
);
