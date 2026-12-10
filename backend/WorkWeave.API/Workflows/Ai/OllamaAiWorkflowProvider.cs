using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace WorkWeave.API.Workflows.Ai;

public sealed class OllamaAiWorkflowProvider(
    IHttpClientFactory httpClientFactory,
    IOptions<WeaveAiOptions> options,
    ILogger<OllamaAiWorkflowProvider> logger) : IAiWorkflowProvider
{
    private const string DefaultEndpoint = "http://localhost:11434";
    private const string DefaultModel = "llama3.2";

    public string ProviderName => WeaveAiProviders.Ollama;
    public bool IsGenerativeAi => true;

    public async Task<AiWorkflowSpec> GenerateWorkflowSpecAsync(
        AiWorkflowGenerationContext context,
        CancellationToken cancellationToken = default)
    {
        var settings = options.Value;
        var endpoint = string.IsNullOrWhiteSpace(settings.Endpoint)
            ? DefaultEndpoint
            : settings.Endpoint.TrimEnd('/');
        var model = string.IsNullOrWhiteSpace(settings.Model)
            ? DefaultModel
            : settings.Model.Trim();

        var requestUri = $"{endpoint}/api/chat";
        var payload = new
        {
            model,
            stream = false,
            format = "json",
            messages = new[]
            {
                new { role = "system", content = AiWorkflowPromptHelper.BuildSystemPrompt() },
                new { role = "user", content = AiWorkflowPromptHelper.BuildUserPrompt(context) }
            }
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, requestUri)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };

        var client = httpClientFactory.CreateClient(nameof(OllamaAiWorkflowProvider));
        client.Timeout = TimeSpan.FromSeconds(settings.TimeoutSeconds > 0 ? settings.TimeoutSeconds : 30);

        HttpResponseMessage response;
        try
        {
            response = await client.SendAsync(request, cancellationToken);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new AiProviderException(
                AiProviderFailureReason.Unavailable,
                "Ollama request timed out before returning a workflow draft.");
        }
        catch (HttpRequestException ex)
        {
            logger.LogWarning("Ollama REST request failed due to transport error: {ErrorType}.", ex.GetType().Name);
            throw new AiProviderException(
                AiProviderFailureReason.Unavailable,
                "Unable to reach local Ollama endpoint.",
                ex);
        }

        using (response)
        {
            logger.LogInformation(
                "Ollama generation completed with status {StatusCode} using model {Model}.",
                (int)response.StatusCode,
                model);

            AiWorkflowPromptHelper.EnsureSuccessStatusCode(response.StatusCode, ProviderName);

            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            var contentText = ExtractOllamaMessageText(body);
            return AiWorkflowPromptHelper.ParseSpecJson(contentText, model, ProviderName);
        }
    }

    private static string ExtractOllamaMessageText(string responseJson)
    {
        if (string.IsNullOrWhiteSpace(responseJson))
        {
            throw new AiProviderException(
                AiProviderFailureReason.InvalidResponse,
                "Ollama returned an empty response body.");
        }

        try
        {
            using var doc = JsonDocument.Parse(responseJson);
            if (doc.RootElement.TryGetProperty("message", out var msg) &&
                msg.TryGetProperty("content", out var contentProp))
            {
                return contentProp.GetString() ?? string.Empty;
            }

            if (doc.RootElement.TryGetProperty("response", out var respProp))
            {
                return respProp.GetString() ?? string.Empty;
            }

            throw new AiProviderException(
                AiProviderFailureReason.InvalidResponse,
                "Ollama response did not contain message content.");
        }
        catch (JsonException ex)
        {
            throw new AiProviderException(
                AiProviderFailureReason.InvalidResponse,
                "Ollama response envelope was not valid JSON.",
                ex);
        }
    }
}
