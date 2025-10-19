using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Azure.Identity;
using Azure.Security.KeyVault.Secrets;
using CopilotVoiceAvatar.Api.Models;
using CopilotVoiceAvatar.Api.Options;
using CopilotVoiceAvatar.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Polly;
using Polly.Extensions.Http;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOptions<CopilotOptions>()
    .Bind(builder.Configuration.GetSection(CopilotOptions.ConfigurationSectionName))
    .ValidateDataAnnotations()
    .Validate(options => !string.IsNullOrWhiteSpace(options.UserId), "Copilot user id must be provided.")
    .ValidateOnStart();

builder.Services.AddOptions<SpeechOptions>()
    .Bind(builder.Configuration.GetSection(SpeechOptions.ConfigurationSectionName))
    .ValidateOnStart();

builder.Services.AddOptions<KeyVaultOptions>()
    .Bind(builder.Configuration.GetSection(KeyVaultOptions.ConfigurationSectionName))
    .ValidateOnStart();

builder.Services.AddApplicationInsightsTelemetry();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddMemoryCache();
builder.Services.AddProblemDetails();

builder.Services.AddCors(options =>
{
    options.AddPolicy("frontend", policy =>
    {
        string? origin = builder.Configuration["Frontend:AllowedOrigin"];
        if (!string.IsNullOrWhiteSpace(origin))
        {
            policy.WithOrigins(origin)
                .AllowAnyHeader()
                .AllowAnyMethod()
                .AllowCredentials();
        }
        else
        {
            policy.AllowAnyHeader().AllowAnyMethod().AllowAnyOrigin();
        }
    });
});

builder.Services.AddSingleton<ISecretResolver>(sp =>
{
    var kvOptions = sp.GetRequiredService<IOptions<KeyVaultOptions>>().Value;
    SecretClient? secretClient = null;
    if (!string.IsNullOrWhiteSpace(kvOptions.VaultUri))
    {
        secretClient = new SecretClient(new Uri(kvOptions.VaultUri), new DefaultAzureCredential());
    }

    var logger = sp.GetRequiredService<ILogger<SecretResolver>>();
    return new SecretResolver(secretClient, logger);
});
builder.Services.AddSingleton<ISpeechService, SpeechService>();
builder.Services.AddSingleton<CopilotConversationService>();

builder.Services.AddHttpClient(CopilotConversationService.DirectLineHttpClientName, client =>
    {
        client.BaseAddress = new Uri("https://directline.botframework.com/v3/directline/");
        client.Timeout = TimeSpan.FromSeconds(30);
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    })
    .AddPolicyHandler((services, _) =>
    {
        var copilotOptions = services.GetRequiredService<IOptions<CopilotOptions>>().Value;
        int retryCount = Math.Max(1, copilotOptions.HttpRetryCount);
        double baseDelay = Math.Clamp(copilotOptions.HttpRetryBaseDelaySeconds, 0.5, 5);

        return HttpPolicyExtensions
            .HandleTransientHttpError()
            .OrResult(response => (int)response.StatusCode == 429)
            .WaitAndRetryAsync(retryCount, attempt =>
            {
                double delaySeconds = Math.Min(30, Math.Pow(baseDelay, attempt));
                return TimeSpan.FromSeconds(delaySeconds);
            });
    });

var directLineJsonOptions = new JsonSerializerOptions
{
    PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
};

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseExceptionHandler();
app.UseHttpsRedirection();
app.UseCors("frontend");

app.MapGet("/healthz", () => Results.Ok(new { status = "Healthy" }));

app.MapPost("/api/messages", async (
    [FromBody] MessageRequest request,
    CopilotConversationService conversationService,
    ISpeechService speechService,
    IOptions<CopilotOptions> options,
    CancellationToken cancellationToken) =>
{
    string? inputText = request.Text?.Trim();
    if (string.IsNullOrWhiteSpace(inputText) && request.HasAudio)
    {
        inputText = await speechService.TranscribeAsync(request, cancellationToken);
    }

    if (string.IsNullOrWhiteSpace(inputText))
    {
        return Results.BadRequest(new { error = "Either text or audio input must be provided." });
    }

    CopilotResponse copilotResponse = await conversationService.SendMessageAsync(request.ConversationId, inputText, cancellationToken);

    string normalizedUserId = options.Value.UserId;
    var activities = copilotResponse.Activities.Select(activity =>
    {
        IReadOnlyList<AttachmentDto> attachments = activity.Attachments is null
            ? Array.Empty<AttachmentDto>()
            : activity.Attachments
                .Select(attachment => new AttachmentDto(
                    attachment.ContentType,
                    attachment.Content is { } content
                        ? JsonSerializer.Deserialize<object>(content.GetRawText(), directLineJsonOptions)
                        : null))
                .ToList();

        return new ActivityDto(
            activity.Id ?? Guid.NewGuid().ToString("N"),
            activity.Type,
            activity.From?.Id,
            activity.Text,
            attachments);
    }).ToList();

    var botMessages = copilotResponse.Activities
        .Where(activity => string.Equals(activity.Type, "message", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(activity.From?.Id, normalizedUserId, StringComparison.OrdinalIgnoreCase))
        .Select(activity => activity.Text)
        .Where(text => !string.IsNullOrWhiteSpace(text))
        .Select(text => text!.Trim())
        .ToList();

    string combinedText = string.Join("\n\n", botMessages);
    SpeechSynthesisPayload? speech = await speechService.SynthesizeAsync(combinedText, cancellationToken);

    var response = new MessageResponse(copilotResponse.ConversationId, combinedText, activities, speech);
    return Results.Ok(response);
})
.WithName("PostMessage")
.WithOpenApi();

app.Run();
