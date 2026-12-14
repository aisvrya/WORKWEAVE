using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Serialization;
using WorkWeave.API.Workflows.Models;
using WorkWeave.API.Workflows.Validation;

namespace WorkWeave.API.Workflows.Ai;

public record GenerateWorkflowDraftRequest(
    [param: Required, MinLength(10), MaxLength(4000)]
    string Description,
    [param: MaxLength(64), RegularExpression("^[A-Za-z0-9_-]*$", ErrorMessage = "WorkflowCodeHint may contain only letters, digits, hyphens, and underscores.")]
    string? WorkflowCodeHint = null,
    [param: MaxLength(100)]
    string? CategoryHint = null,
    [param: Range(1, int.MaxValue)]
    int? DefaultSlaMinutes = null
);

public record GeneratedFormValidationDto(
    bool Required,
    double? Min = null,
    double? Max = null,
    int? MinLength = null,
    int? MaxLength = null,
    string? Pattern = null
);

public record GeneratedFormFieldDto(
    string Key,
    string Label,
    string Type,
    GeneratedFormValidationDto Validation,
    IReadOnlyList<string>? Options = null,
    [property: JsonConverter(typeof(LenientOptionalStringJsonConverter))]
    string? DefaultValue = null,
    string? Description = null,
    bool? AllowMultiple = null,
    IReadOnlyList<string>? AllowedExtensions = null,
    long? MaxFileSizeBytes = null,
    int? MaxFiles = null
);

public sealed class LenientOptionalStringJsonConverter : JsonConverter<string?>
{
    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        return reader.TokenType switch
        {
            JsonTokenType.Null => null,
            JsonTokenType.String => reader.GetString(),
            JsonTokenType.True => "true",
            JsonTokenType.False => "false",
            JsonTokenType.Number => JsonDocument.ParseValue(ref reader).RootElement.GetRawText(),
            _ => throw new JsonException($"Unsupported token '{reader.TokenType}' for optional string property.")
        };
    }

    public override void Write(Utf8JsonWriter writer, string? value, JsonSerializerOptions options)
    {
        if (value is null)
        {
            writer.WriteNullValue();
        }
        else
        {
            writer.WriteStringValue(value);
        }
    }
}

public record AiGenerationProvenanceDto(
    string ProviderUsed,
    string GenerationMode,
    bool IsGenerativeAi,
    bool FallbackUsed,
    string? ModelUsed
);

public record GeneratedWorkflowDraftResponse(
    CreateWorkflowRequest Draft,
    IReadOnlyList<GeneratedFormFieldDto> FormFields,
    GraphValidationResult Validation,
    AiGenerationProvenanceDto Provenance,
    IReadOnlyList<string> Warnings
);
