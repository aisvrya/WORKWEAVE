using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace WorkWeave.API.Workflows.Ai;

public sealed class GeminiAiWorkflowProvider(
    IHttpClientFactory httpClientFactory,
    IOptions<WeaveAiOptions> options,
    ILogger<GeminiAiWorkflowProvider> logger) : IAiWorkflowProvider
{
    private const string DefaultEndpoint = "https://generativelanguage.googleapis.com";
    private const string DefaultModel = "gemini-3.5-flash-lite";

    public string ProviderName => WeaveAiProviders.Gemini;
    public bool IsGenerativeAi => true;

    public async Task<AiWorkflowSpec> GenerateWorkflowSpecAsync(
        AiWorkflowGenerationContext context,
        CancellationToken cancellationToken = default)
    {
        var settings = options.Value;
        if (string.IsNullOrWhiteSpace(settings.ApiKey))
        {
            throw new AiProviderException(
                AiProviderFailureReason.NotConfigured,
                "Gemini provider is selected, but WeaveAi__ApiKey is not configured in backend environment variables.");
        }

        var endpoint = string.IsNullOrWhiteSpace(settings.Endpoint)
            ? DefaultEndpoint
            : settings.Endpoint.TrimEnd('/');
        var model = string.IsNullOrWhiteSpace(settings.Model)
            ? DefaultModel
            : settings.Model.Trim();
        if (model.StartsWith("models/", StringComparison.OrdinalIgnoreCase))
        {
            model = model["models/".Length..];
        }

        var requestUri = $"{endpoint}/v1beta/models/{Uri.EscapeDataString(model)}:generateContent";

        var payload = new
        {
            systemInstruction = new
            {
                parts = new[] { new { text = AiWorkflowPromptHelper.BuildSystemPrompt() } }
            },
            contents = new[]
            {
                new
                {
                    role = "user",
                    parts = new[] { new { text = AiWorkflowPromptHelper.BuildUserPrompt(context) } }
                }
            },
            generationConfig = new
            {
                temperature = 0.2,
                responseMimeType = "application/json"
            }
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, requestUri)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };
        // Send API key strictly in header (never in URL query string) so logs never contain credentials.
        request.Headers.TryAddWithoutValidation("x-goog-api-key", settings.ApiKey.Trim());

        var client = httpClientFactory.CreateClient(nameof(GeminiAiWorkflowProvider));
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
                "Gemini request timed out before returning a workflow draft.");
        }
        catch (HttpRequestException ex)
        {
            logger.LogWarning("Gemini REST request failed due to network/transport error: {ErrorType}.", ex.GetType().Name);
            throw new AiProviderException(
                AiProviderFailureReason.Unavailable,
                "Unable to reach Gemini API endpoint.",
                ex);
        }

        using (response)
        {
            logger.LogInformation(
                "Gemini generation completed with status {StatusCode} using model {Model}.",
                (int)response.StatusCode,
                model);

            AiWorkflowPromptHelper.EnsureSuccessStatusCode(response.StatusCode, ProviderName);

            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            var generatedText = ExtractGeminiCandidateText(body);
            return AiWorkflowPromptHelper.ParseSpecJson(generatedText, model, ProviderName);
        }
    }

    private static string ExtractGeminiCandidateText(string responseJson)
    {
        if (string.IsNullOrWhiteSpace(responseJson))
        {
            throw new AiProviderException(
                AiProviderFailureReason.InvalidResponse,
                "Gemini returned an empty response body.");
        }

        try
        {
            using var doc = JsonDocument.Parse(responseJson);
            if (!doc.RootElement.TryGetProperty("candidates", out var candidates) ||
                candidates.ValueKind != JsonValueKind.Array ||
                candidates.GetArrayLength() == 0)
            {
                throw new AiProviderException(
                    AiProviderFailureReason.InvalidResponse,
                    "Gemini response did not include any generation candidates.");
            }

            var first = candidates[0];
            if (!first.TryGetProperty("content", out var content) ||
                !content.TryGetProperty("parts", out var parts) ||
                parts.ValueKind != JsonValueKind.Array ||
                parts.GetArrayLength() == 0)
            {
                throw new AiProviderException(
                    AiProviderFailureReason.InvalidResponse,
                    "Gemini candidate did not include text output.");
            }

            string? fallbackText = null;
            foreach (var part in parts.EnumerateArray())
            {
                if (!part.TryGetProperty("text", out var textProp) || textProp.ValueKind != JsonValueKind.String)
                {
                    continue;
                }

                var candidateText = textProp.GetString();
                if (string.IsNullOrWhiteSpace(candidateText))
                {
                    continue;
                }

                fallbackText = candidateText;
                var isThought = part.TryGetProperty("thought", out var thoughtProp)
                    && thoughtProp.ValueKind == JsonValueKind.True;
                if (!isThought)
                {
                    return candidateText;
                }
            }

            if (fallbackText is not null)
            {
                return fallbackText;
            }

            throw new AiProviderException(
                AiProviderFailureReason.InvalidResponse,
                "Gemini candidate did not include text output.");
        }
        catch (JsonException ex)
        {
            throw new AiProviderException(
                AiProviderFailureReason.InvalidResponse,
                "Gemini response envelope was not valid JSON.",
                ex);
        }
    }
}
