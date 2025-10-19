using CopilotVoiceAvatar.Api.Models;
using CopilotVoiceAvatar.Api.Options;
using Microsoft.CognitiveServices.Speech;
using Microsoft.CognitiveServices.Speech.Audio;
using Microsoft.Extensions.Options;

namespace CopilotVoiceAvatar.Api.Services;

public interface ISpeechService
{
    Task<string?> TranscribeAsync(MessageRequest request, CancellationToken cancellationToken);

    Task<SpeechSynthesisPayload?> SynthesizeAsync(string text, CancellationToken cancellationToken);
}

public sealed class SpeechService : ISpeechService
{
    private readonly SpeechOptions _options;
    private readonly ISecretResolver _secretResolver;
    private readonly ILogger<SpeechService> _logger;

    public SpeechService(IOptions<SpeechOptions> options, ISecretResolver secretResolver, ILogger<SpeechService> logger)
    {
        _options = options.Value;
        _secretResolver = secretResolver;
        _logger = logger;
    }

    public async Task<string?> TranscribeAsync(MessageRequest request, CancellationToken cancellationToken)
    {
        if (!request.HasAudio || string.IsNullOrWhiteSpace(request.AudioBase64))
        {
            return null;
        }

        SpeechConfig? speechConfig = await CreateSpeechConfigAsync(cancellationToken);
        if (speechConfig is null)
        {
            return null;
        }

        speechConfig.SpeechRecognitionLanguage = request.Locale ?? _options.RecognitionLocale;

        byte[] audioBytes;
        try
        {
            audioBytes = Convert.FromBase64String(request.AudioBase64);
        }
        catch (FormatException ex)
        {
            _logger.LogWarning(ex, "Failed to decode audio payload for transcription");
            return null;
        }

        if (request.AudioContentType?.Contains("wav", StringComparison.OrdinalIgnoreCase) == true)
        {
            if (audioBytes.Length <= 44)
            {
                _logger.LogWarning("Audio payload too short to strip WAV header.");
                return null;
            }

            byte[] pcmBytes = new byte[audioBytes.Length - 44];
            Buffer.BlockCopy(audioBytes, 44, pcmBytes, 0, pcmBytes.Length);
            audioBytes = pcmBytes;
        }

        using AudioStreamFormat audioFormat = AudioStreamFormat.GetWaveFormatPCM(16000, 16, 1);
        using PushAudioInputStream pushStream = AudioInputStream.CreatePushStream(audioFormat);
        pushStream.Write(audioBytes);
        pushStream.Close();

        using AudioConfig audioConfig = AudioConfig.FromStreamInput(pushStream);
        using var recognizer = new SpeechRecognizer(speechConfig, audioConfig);

        SpeechRecognitionResult result = await recognizer.RecognizeOnceAsync().ConfigureAwait(false);
        if (result.Reason == ResultReason.RecognizedSpeech)
        {
            return result.Text;
        }

        _logger.LogWarning("Speech recognition failed with reason {Reason} and text {Text}", result.Reason, result.Text);
        return null;
    }

    public async Task<SpeechSynthesisPayload?> SynthesizeAsync(string text, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        SpeechConfig? speechConfig = await CreateSpeechConfigAsync(cancellationToken);
        if (speechConfig is null)
        {
            return null;
        }

        speechConfig.SpeechSynthesisVoiceName = _options.VoiceName;
        speechConfig.SetSpeechSynthesisOutputFormat(SpeechSynthesisOutputFormat.Riff24Khz16BitMonoPcm);

        var visemes = new List<SpeechViseme>();
        using var synthesizer = new SpeechSynthesizer(speechConfig, audioConfig: null);
        synthesizer.VisemeReceived += (_, args) =>
        {
            double offsetSeconds = args.AudioOffset / 10_000_000d;
            lock (visemes)
            {
                visemes.Add(new SpeechViseme((int)args.VisemeId, offsetSeconds, 0));
            }
        };

        SpeechSynthesisResult result = await synthesizer.SpeakTextAsync(text).ConfigureAwait(false);
        if (result.Reason != ResultReason.SynthesizingAudioCompleted)
        {
            SpeechSynthesisCancellationDetails? cancellation = SpeechSynthesisCancellationDetails.FromResult(result);
            _logger.LogWarning("Speech synthesis failed with reason {Reason} and error details {Details}", result.Reason, cancellation?.ErrorDetails);
            return null;
        }

        visemes.Sort((a, b) => a.TimeSeconds.CompareTo(b.TimeSeconds));
        for (var i = 0; i < visemes.Count - 1; i++)
        {
            double duration = Math.Max(0, visemes[i + 1].TimeSeconds - visemes[i].TimeSeconds);
            visemes[i] = visemes[i] with { DurationSeconds = duration };
        }

        string base64 = Convert.ToBase64String(result.AudioData);
        return new SpeechSynthesisPayload(base64, _options.OutputFormat, visemes);
    }

    private async Task<SpeechConfig?> CreateSpeechConfigAsync(CancellationToken cancellationToken)
    {
        string? subscriptionKey = await _secretResolver.ResolveAsync(_options.SubscriptionKey, _options.SubscriptionSecretName, cancellationToken);
        string? region = _options.Region;

        if (string.IsNullOrWhiteSpace(subscriptionKey) || string.IsNullOrWhiteSpace(region))
        {
            _logger.LogWarning("Speech services are not fully configured. Region or subscription key missing.");
            return null;
        }

        SpeechConfig speechConfig = SpeechConfig.FromSubscription(subscriptionKey, region);
        if (!string.IsNullOrWhiteSpace(_options.Endpoint))
        {
            speechConfig.EndpointId = _options.Endpoint;
        }
        speechConfig.SpeechRecognitionLanguage = _options.RecognitionLocale;
        return speechConfig;
    }
}
