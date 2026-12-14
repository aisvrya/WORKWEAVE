using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using WorkWeave.API.Domain.Entities;
using WorkWeave.API.Domain.Enums;
using WorkWeave.API.Workflows.Ai;

namespace WorkWeave.API.Workflows.Validation;

public static class FormPayloadValidator
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    private sealed class StartStepConfigWrapper
    {
        public List<GeneratedFormFieldDto>? FormFields { get; set; }
    }

    public static IReadOnlyList<GeneratedFormFieldDto> ExtractStartFormFields(WorkflowVersion version)
    {
        var startStep = version.Steps.FirstOrDefault(s => s.StepType == WorkflowStepType.Start);
        if (startStep is null || string.IsNullOrWhiteSpace(startStep.ConfigurationJson))
        {
            return [];
        }

        try
        {
            var wrapper = JsonSerializer.Deserialize<StartStepConfigWrapper>(startStep.ConfigurationJson, JsonOptions);
            if (wrapper?.FormFields is null || wrapper.FormFields.Count == 0)
            {
                return [];
            }

            return wrapper.FormFields
                .Where(f => !string.IsNullOrWhiteSpace(f.Key))
                .ToList();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public static IReadOnlyList<string> ValidatePayloadAgainstFormFields(
        string? payloadJson,
        IReadOnlyList<GeneratedFormFieldDto> formFields)
    {
        if (formFields.Count == 0)
        {
            return [];
        }

        var errors = new List<string>();
        JsonDocument? doc = null;

        if (!string.IsNullOrWhiteSpace(payloadJson))
        {
            try
            {
                doc = JsonDocument.Parse(payloadJson);
            }
            catch (JsonException)
            {
                errors.Add("Form payload must be valid JSON.");
                return errors;
            }
        }

        using (doc)
        {
            if (doc is not null && doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                errors.Add("Form payload must be a JSON object.");
                return errors;
            }

            var root = doc?.RootElement;

            foreach (var field in formFields)
            {
                var label = string.IsNullOrWhiteSpace(field.Label) ? field.Key : field.Label;
                var validation = field.Validation ?? new GeneratedFormValidationDto(Required: false);
                JsonElement element = default;
                var hasValue = root.HasValue && TryGetNestedElement(root.Value, field.Key, out element);
                var isEmpty = !hasValue || IsElementEmpty(element);

                if (validation.Required && isEmpty)
                {
                    errors.Add($"Field '{label}' ({field.Key}) is required.");
                    continue;
                }

                if (isEmpty)
                {
                    continue;
                }

                var fieldType = field.Type?.Trim().ToLowerInvariant() ?? "string";
                switch (fieldType)
                {
                    case "number":
                        ValidateNumberField(element, label, field.Key, validation, errors);
                        break;
                    case "boolean":
                        ValidateBooleanField(element, label, field.Key, errors);
                        break;
                    case "date":
                        ValidateDateField(element, label, field.Key, errors);
                        break;
                    case "select":
                        ValidateStringField(element, label, field.Key, validation, field.Options, errors);
                        break;
                    case "file":
                        ValidateFileField(element, label, field, validation, errors);
                        break;
                    default:
                        ValidateStringField(element, label, field.Key, validation, null, errors);
                        break;
                }
            }
        }

        return errors;
    }

    public static IReadOnlyList<string> ComputeChangedFieldNames(string? previousJson, string? revisedJson)
    {
        var previousMap = FlattenJsonFieldKeys(previousJson);
        var revisedMap = FlattenJsonFieldKeys(revisedJson);

        var allKeys = new SortedSet<string>(previousMap.Keys, StringComparer.OrdinalIgnoreCase);
        foreach (var k in revisedMap.Keys)
        {
            allKeys.Add(k);
        }

        var changed = new List<string>();
        foreach (var key in allKeys)
        {
            previousMap.TryGetValue(key, out var oldVal);
            revisedMap.TryGetValue(key, out var newVal);
            if (!string.Equals(oldVal, newVal, StringComparison.Ordinal))
            {
                changed.Add(key);
            }
        }

        return changed;
    }

    private static void ValidateNumberField(
        JsonElement element,
        string label,
        string key,
        GeneratedFormValidationDto validation,
        List<string> errors)
    {
        double num;
        if (element.ValueKind == JsonValueKind.Number)
        {
            if (!element.TryGetDouble(out num))
            {
                errors.Add($"Field '{label}' ({key}) must be a valid number.");
                return;
            }
        }
        else if (element.ValueKind == JsonValueKind.String &&
                 double.TryParse(element.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out num))
        {
            // Accept numeric strings cleanly
        }
        else
        {
            errors.Add($"Field '{label}' ({key}) must be a number.");
            return;
        }

        if (validation.Min.HasValue && num < validation.Min.Value)
        {
            errors.Add($"Field '{label}' ({key}) must be at least {validation.Min.Value}.");
        }

        if (validation.Max.HasValue && num > validation.Max.Value)
        {
            errors.Add($"Field '{label}' ({key}) must not exceed {validation.Max.Value}.");
        }
    }

    private static void ValidateBooleanField(
        JsonElement element,
        string label,
        string key,
        List<string> errors)
    {
        if (element.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            return;
        }

        if (element.ValueKind == JsonValueKind.String &&
            bool.TryParse(element.GetString(), out _))
        {
            return;
        }

        errors.Add($"Field '{label}' ({key}) must be a boolean.");
    }

    private static void ValidateDateField(
        JsonElement element,
        string label,
        string key,
        List<string> errors)
    {
        if (element.ValueKind != JsonValueKind.String ||
            !DateTimeOffset.TryParse(element.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out _))
        {
            errors.Add($"Field '{label}' ({key}) must be a valid date.");
        }
    }

    private static void ValidateStringField(
        JsonElement element,
        string label,
        string key,
        GeneratedFormValidationDto validation,
        IReadOnlyList<string>? allowedOptions,
        List<string> errors)
    {
        string text;
        if (element.ValueKind == JsonValueKind.String)
        {
            text = element.GetString() ?? string.Empty;
        }
        else
        {
            text = element.GetRawText();
        }

        if (validation.MinLength.HasValue && text.Length < validation.MinLength.Value)
        {
            errors.Add($"Field '{label}' ({key}) must be at least {validation.MinLength.Value} characters.");
        }

        if (validation.MaxLength.HasValue && text.Length > validation.MaxLength.Value)
        {
            errors.Add($"Field '{label}' ({key}) must not exceed {validation.MaxLength.Value} characters.");
        }

        if (!string.IsNullOrWhiteSpace(validation.Pattern))
        {
            try
            {
                if (!Regex.IsMatch(text, validation.Pattern, RegexOptions.None, TimeSpan.FromMilliseconds(200)))
                {
                    errors.Add($"Field '{label}' ({key}) does not match required format.");
                }
            }
            catch (ArgumentException)
            {
                // Ignore malformed configured regex cleanly
            }
        }

        if (allowedOptions is { Count: > 0 } &&
            !allowedOptions.Contains(text, StringComparer.OrdinalIgnoreCase))
        {
            errors.Add($"Field '{label}' ({key}) must be one of the allowed options.");
        }
    }

    private static void ValidateFileField(
        JsonElement element,
        string label,
        GeneratedFormFieldDto field,
        GeneratedFormValidationDto validation,
        List<string> errors)
    {
        var ids = new List<Guid>();
        if (element.ValueKind == JsonValueKind.String)
        {
            if (!Guid.TryParse(element.GetString(), out var singleId))
            {
                errors.Add($"Field '{label}' ({field.Key}) must contain a valid attachment identifier.");
                return;
            }
            ids.Add(singleId);
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.String || !Guid.TryParse(item.GetString(), out var itemId))
                {
                    errors.Add($"Field '{label}' ({field.Key}) contains an invalid attachment identifier.");
                    return;
                }
                ids.Add(itemId);
            }
        }
        else
        {
            errors.Add($"Field '{label}' ({field.Key}) must be an attachment ID or array of attachment IDs.");
            return;
        }

        if (validation.Required && ids.Count == 0)
        {
            errors.Add($"Field '{label}' ({field.Key}) requires at least one attachment.");
            return;
        }

        if (field.AllowMultiple == false && ids.Count > 1)
        {
            errors.Add($"Field '{label}' ({field.Key}) allows only a single attachment.");
        }

        var maxFiles = field.MaxFiles ?? 5;
        if (maxFiles > 0 && ids.Count > maxFiles)
        {
            errors.Add($"Field '{label}' ({field.Key}) supports at most {maxFiles} attachments.");
        }
    }

    private static bool TryGetNestedElement(JsonElement root, string path, out JsonElement value)
    {
        var current = root;
        foreach (var part in path.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            if (current.ValueKind != JsonValueKind.Object)
            {
                value = default;
                return false;
            }

            if (current.TryGetProperty(part, out var exact))
            {
                current = exact;
                continue;
            }

            var matched = false;
            foreach (var prop in current.EnumerateObject())
            {
                if (string.Equals(prop.Name, part, StringComparison.OrdinalIgnoreCase))
                {
                    current = prop.Value;
                    matched = true;
                    break;
                }
            }

            if (!matched)
            {
                value = default;
                return false;
            }
        }

        value = current;
        return true;
    }

    private static bool IsElementEmpty(JsonElement element) =>
        element.ValueKind switch
        {
            JsonValueKind.Null or JsonValueKind.Undefined => true,
            JsonValueKind.String => string.IsNullOrWhiteSpace(element.GetString()),
            _ => false
        };

    private static Dictionary<string, string> FlattenJsonFieldKeys(string? json)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(json))
        {
            return map;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                CollectLeaves(doc.RootElement, string.Empty, map);
            }
        }
        catch (JsonException)
        {
            // Ignore malformed JSON gracefully during audit diff
        }

        return map;
    }

    private static void CollectLeaves(JsonElement element, string prefix, Dictionary<string, string> map)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in element.EnumerateObject())
            {
                var nextKey = string.IsNullOrEmpty(prefix) ? prop.Name : $"{prefix}.{prop.Name}";
                CollectLeaves(prop.Value, nextKey, map);
            }
            return;
        }

        if (!string.IsNullOrEmpty(prefix))
        {
            map[prefix] = element.GetRawText();
        }
    }

    public static IReadOnlyList<Guid> ExtractFileAttachmentIds(
        string? payloadJson,
        IReadOnlyList<GeneratedFormFieldDto> formFields)
    {
        var fileKeys = formFields
            .Where(f => string.Equals(f.Type?.Trim(), "file", StringComparison.OrdinalIgnoreCase))
            .Select(f => f.Key)
            .ToList();

        if (fileKeys.Count == 0 || string.IsNullOrWhiteSpace(payloadJson))
        {
            return [];
        }

        try
        {
            using var doc = JsonDocument.Parse(payloadJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return [];
            }

            var ids = new HashSet<Guid>();
            foreach (var key in fileKeys)
            {
                if (!TryGetNestedElement(doc.RootElement, key, out var element))
                {
                    continue;
                }

                if (element.ValueKind == JsonValueKind.String && Guid.TryParse(element.GetString(), out var singleId))
                {
                    ids.Add(singleId);
                }
                else if (element.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in element.EnumerateArray())
                    {
                        if (item.ValueKind == JsonValueKind.String && Guid.TryParse(item.GetString(), out var id))
                        {
                            ids.Add(id);
                        }
                    }
                }
            }

            return ids.ToList();
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
