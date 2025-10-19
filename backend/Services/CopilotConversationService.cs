using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Mime;
using System.Text.Json;
using System.Text.Json.Serialization;
using CopilotVoiceAvatar.Api.Models;
using CopilotVoiceAvatar.Api.Options;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace CopilotVoiceAvatar.Api.Services;

public sealed class CopilotConversationService
{
    public const string DirectLineHttpClientName = "directline";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IMemoryCache _cache;
    private readonly ISecretResolver _secretResolver;
    private readonly CopilotOptions _options;
    private readonly ILogger<CopilotConversationService> _logger;

    public CopilotConversationService(
        IHttpClientFactory httpClientFactory,
        IMemoryCache cache,
        ISecretResolver secretResolver,
        IOptions<CopilotOptions> options,
        ILogger<CopilotConversationService> logger)
    {
        _httpClientFactory = httpClientFactory;
        _cache = cache;
        _secretResolver = secretResolver;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<CopilotResponse> SendMessageAsync(string? conversationId, string userText, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(userText))
        {
            throw new ArgumentException("Message text cannot be null or whitespace.", nameof(userText));
        }

    DirectLineSession session = await EnsureSessionAsync(conversationId, cancellationToken);
        HttpClient httpClient = _httpClientFactory.CreateClient(DirectLineHttpClientName);

    await RefreshTokenIfRequiredAsync(session, cancellationToken);

        var activity = new DirectLineActivity
        {
            Type = "message",
            From = new DirectLineChannelAccount { Id = _options.UserId, Name = _options.UserName },
            Text = userText,
            Locale = _options.DefaultLocale
        };

        var sendRequest = new HttpRequestMessage(HttpMethod.Post, $"conversations/{session.ConversationId}/activities")
        {
            Content = JsonContent.Create(activity, options: JsonOptions)
        };
        sendRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session.Token);

        using (HttpResponseMessage response = await httpClient.SendAsync(sendRequest, cancellationToken))
        {
            if (!response.IsSuccessStatusCode)
            {
                string body = await response.Content.ReadAsStringAsync(cancellationToken);
                _logger.LogError("Failed to post activity. StatusCode: {StatusCode}, Body: {Body}", response.StatusCode, body);
                response.EnsureSuccessStatusCode();
            }
        }

        IReadOnlyList<DirectLineActivity> messages = await ReceiveActivitiesAsync(session, httpClient, cancellationToken);
        return new CopilotResponse(session.ConversationId, messages);
    }

    private async Task<IReadOnlyList<DirectLineActivity>> ReceiveActivitiesAsync(DirectLineSession session, HttpClient httpClient, CancellationToken cancellationToken)
    {
        string relativeUri = string.IsNullOrEmpty(session.Watermark)
            ? $"conversations/{session.ConversationId}/activities"
            : $"conversations/{session.ConversationId}/activities?watermark={session.Watermark}";

        var getRequest = new HttpRequestMessage(HttpMethod.Get, relativeUri);
        getRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session.Token);

        using HttpResponseMessage response = await httpClient.SendAsync(getRequest, cancellationToken);
        response.EnsureSuccessStatusCode();

        DirectLineActivityEnvelope? envelope = await response.Content.ReadFromJsonAsync<DirectLineActivityEnvelope>(JsonOptions, cancellationToken);
        if (envelope is null)
        {
            return Array.Empty<DirectLineActivity>();
        }

        if (!string.IsNullOrEmpty(envelope.Watermark))
        {
            session.Watermark = envelope.Watermark;
        }

        return envelope.Activities ?? Array.Empty<DirectLineActivity>();
    }

    private async Task<DirectLineSession> EnsureSessionAsync(string? conversationId, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrEmpty(conversationId) && _cache.TryGetValue(conversationId, out DirectLineSession? cached) && cached is not null)
        {
            return cached;
        }

        DirectLineSession session = await CreateSessionAsync(cancellationToken);

        var cacheEntryOptions = new MemoryCacheEntryOptions
        {
            SlidingExpiration = TimeSpan.FromMinutes(Math.Max(5, _options.ConversationCacheMinutes))
        };
        _cache.Set(session.ConversationId, session, cacheEntryOptions);
        return session;
    }

    private async Task<DirectLineSession> CreateSessionAsync(CancellationToken cancellationToken)
    {
        HttpClient httpClient = _httpClientFactory.CreateClient(DirectLineHttpClientName);
        DirectLineToken token = await AcquireTokenAsync(httpClient, null, null, cancellationToken);

        if (string.IsNullOrWhiteSpace(token.Token))
        {
            throw new InvalidOperationException("Direct Line token acquisition returned an empty token.");
        }

        var startRequest = new HttpRequestMessage(HttpMethod.Post, "conversations");
        startRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);

        using HttpResponseMessage response = await httpClient.SendAsync(startRequest, cancellationToken);
        response.EnsureSuccessStatusCode();

        DirectLineConversation? conversation = await response.Content.ReadFromJsonAsync<DirectLineConversation>(JsonOptions, cancellationToken);
        if (conversation?.ConversationId is null)
        {
            throw new InvalidOperationException("Direct Line conversation start did not return a conversation id.");
        }

        return new DirectLineSession(conversation.ConversationId, token.Token, DateTimeOffset.UtcNow.AddSeconds(token.ExpiresIn), null);
    }

    private async Task RefreshTokenIfRequiredAsync(DirectLineSession session, CancellationToken cancellationToken)
    {
        if (session.TokenExpiresOn > DateTimeOffset.UtcNow.AddMinutes(5))
        {
            return;
        }

        HttpClient httpClient = _httpClientFactory.CreateClient(DirectLineHttpClientName);
    DirectLineToken token = await AcquireTokenAsync(httpClient, session.ConversationId, session.Token, cancellationToken);
        if (!string.IsNullOrWhiteSpace(token.Token))
        {
            session.Token = token.Token;
            session.TokenExpiresOn = DateTimeOffset.UtcNow.AddSeconds(token.ExpiresIn);
        }
    }

    private async Task<DirectLineToken> AcquireTokenAsync(HttpClient httpClient, string? conversationId, string? currentToken, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(_options.DirectLineTokenEndpoint))
        {
            using HttpResponseMessage response = await httpClient.GetAsync(_options.DirectLineTokenEndpoint, cancellationToken);
            response.EnsureSuccessStatusCode();
            DirectLineToken? token = await response.Content.ReadFromJsonAsync<DirectLineToken>(JsonOptions, cancellationToken);
            if (token is null)
            {
                throw new InvalidOperationException("Unable to deserialize token response from Copilot Studio token endpoint.");
            }
            if (!string.IsNullOrEmpty(conversationId) && string.IsNullOrEmpty(token.ConversationId))
            {
                token = token with { ConversationId = conversationId };
            }
            return token;
        }

        string? secret = await _secretResolver.ResolveAsync(_options.DirectLineSecret, _options.DirectLineSecretName, cancellationToken);
        if (string.IsNullOrWhiteSpace(secret))
        {
            throw new InvalidOperationException("Direct Line secret is not configured.");
        }

        string path = string.IsNullOrWhiteSpace(currentToken) ? "tokens/generate" : "tokens/refresh";
        var request = new HttpRequestMessage(HttpMethod.Post, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", string.IsNullOrWhiteSpace(currentToken) ? secret : currentToken);

        using HttpResponseMessage responseMessage = await httpClient.SendAsync(request, cancellationToken);
        responseMessage.EnsureSuccessStatusCode();
        DirectLineToken? refreshedToken = await responseMessage.Content.ReadFromJsonAsync<DirectLineToken>(JsonOptions, cancellationToken);
        if (refreshedToken is null)
        {
            throw new InvalidOperationException("Failed to obtain Direct Line token from direct line service.");
        }

        if (!string.IsNullOrEmpty(conversationId) && string.IsNullOrEmpty(refreshedToken.ConversationId))
        {
            refreshedToken = refreshedToken with { ConversationId = conversationId };
        }

        return refreshedToken;
    }

    private sealed record DirectLineActivityEnvelope
    {
        [JsonPropertyName("activities")]
        public IReadOnlyList<DirectLineActivity>? Activities { get; init; }

        [JsonPropertyName("watermark")]
        public string? Watermark { get; init; }
    }

    private sealed record DirectLineConversation
    {
        [JsonPropertyName("conversationId")]
        public string? ConversationId { get; init; }
    }

    private sealed record DirectLineToken
    {
        [JsonPropertyName("conversationId")]
        public string? ConversationId { get; init; }

        [JsonPropertyName("token")]
        public string? Token { get; init; }

        [JsonPropertyName("expires_in")]
        public int ExpiresIn { get; init; } = 1800;
    }

    public sealed record DirectLineActivity
    {
        [JsonPropertyName("id")]
        public string? Id { get; init; }

        [JsonPropertyName("type")]
        public string Type { get; init; } = string.Empty;

        [JsonPropertyName("from")]
        public DirectLineChannelAccount? From { get; init; }

        [JsonPropertyName("text")]
        public string? Text { get; init; }

        [JsonPropertyName("locale")]
        public string? Locale { get; init; }

        [JsonPropertyName("timestamp")]
        public DateTimeOffset? Timestamp { get; init; }

        [JsonPropertyName("attachments")]
        public IReadOnlyList<DirectLineAttachment>? Attachments { get; init; }

        [JsonPropertyName("channelData")]
        public JsonElement? ChannelData { get; init; }
    }

    public sealed record DirectLineChannelAccount
    {
        [JsonPropertyName("id")]
        public string? Id { get; init; }

        [JsonPropertyName("name")]
        public string? Name { get; init; }
    }

    public sealed record DirectLineAttachment
    {
        [JsonPropertyName("contentType")]
        public string ContentType { get; init; } = MediaTypeNames.Text.Plain;

        [JsonPropertyName("content")]
        public JsonElement? Content { get; init; }
    }

    private sealed class DirectLineSession
    {
        public DirectLineSession(string conversationId, string token, DateTimeOffset tokenExpiresOn, string? watermark)
        {
            ConversationId = conversationId;
            Token = token;
            TokenExpiresOn = tokenExpiresOn;
            Watermark = watermark;
        }

        public string ConversationId { get; }

        public string Token { get; set; }

        public DateTimeOffset TokenExpiresOn { get; set; }

        public string? Watermark { get; set; }
    }
}

public sealed record CopilotResponse(string ConversationId, IReadOnlyList<CopilotConversationService.DirectLineActivity> Activities);
