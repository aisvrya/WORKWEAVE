using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using WorkWeave.API.Data;
using WorkWeave.API.Domain.Constants;
using WorkWeave.API.Domain.Enums;
using WorkWeave.API.Workflows.Engine;
using WorkWeave.API.Workflows.Models;
using WorkWeave.API.Workflows.Validation;

namespace WorkWeave.API.Workflows.Ai;

public interface IWeaveAiWorkflowGenerator
{
    Task<WeaveAiGenerationResult> GenerateDraftPreviewAsync(
        GenerateWorkflowDraftRequest request,
        CancellationToken cancellationToken = default);
}

public sealed record WeaveAiGenerationResult(
    bool Succeeded,
    GeneratedWorkflowDraftResponse? Data = null,
    string? ErrorMessage = null,
    IReadOnlyList<string>? ValidationErrors = null);

public sealed partial class WeaveAiWorkflowGenerator(
    IEnumerable<IAiWorkflowProvider> providers,
    WorkWeaveDbContext dbContext,
    IWorkflowGraphValidator graphValidator,
    IConditionEvaluator conditionEvaluator,
    IOptions<WeaveAiOptions> options,
    ILogger<WeaveAiWorkflowGenerator> logger) : IWeaveAiWorkflowGenerator
{
    private static readonly JsonSerializerOptions CamelJsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<WeaveAiGenerationResult> GenerateDraftPreviewAsync(
        GenerateWorkflowDraftRequest request,
        CancellationToken cancellationToken = default)
    {
        var roles = await dbContext.Roles
            .AsNoTracking()
            .OrderBy(r => r.Name)
            .ToListAsync(cancellationToken);

        var roleIdByName = roles.ToDictionary(r => r.Name, r => r.Id, StringComparer.OrdinalIgnoreCase);
        var validRoleIds = roles.Select(r => r.Id).ToHashSet();

        var context = new AiWorkflowGenerationContext(
            request.Description,
            request.WorkflowCodeHint,
            request.CategoryHint,
            request.DefaultSlaMinutes,
            roles.Select(r => r.Name).ToList());

        var settings = options.Value;
        var providerList = providers.ToList();
        var requestedProviderName = string.IsNullOrWhiteSpace(settings.Provider)
            ? WeaveAiProviders.LocalHeuristic
            : settings.Provider.Trim();

        var primaryProvider = providerList.FirstOrDefault(p =>
            string.Equals(p.ProviderName, requestedProviderName, StringComparison.OrdinalIgnoreCase));

        if (primaryProvider is null)
        {
            throw new AiProviderException(
                AiProviderFailureReason.NotConfigured,
                $"Configured WEAVE AI provider '{requestedProviderName}' is not registered.");
        }

        AiWorkflowSpec spec;
        IAiWorkflowProvider actualProvider = primaryProvider;
        var fallbackUsed = false;
        var warnings = new List<string>();

        try
        {
            spec = await primaryProvider.GenerateWorkflowSpecAsync(context, cancellationToken);
        }
        catch (AiProviderException ex) when (
            settings.AllowLocalFallback &&
            !string.Equals(primaryProvider.ProviderName, WeaveAiProviders.LocalHeuristic, StringComparison.OrdinalIgnoreCase))
        {
            var fallbackProvider = providerList.FirstOrDefault(p =>
                string.Equals(p.ProviderName, WeaveAiProviders.LocalHeuristic, StringComparison.OrdinalIgnoreCase));

            if (fallbackProvider is null)
            {
                throw;
            }

            logger.LogWarning(
                "Generative AI provider {Provider} failed ({Reason}); using deterministic LocalHeuristic fallback.",
                primaryProvider.ProviderName,
                ex.Reason);

            actualProvider = fallbackProvider;
            fallbackUsed = true;
            warnings.Add($"Generative AI provider '{primaryProvider.ProviderName}' was unavailable ({ex.Message}); generated using deterministic LocalHeuristic rules instead.");
            spec = await fallbackProvider.GenerateWorkflowSpecAsync(context, cancellationToken);
        }

        if (!actualProvider.IsGenerativeAi && !fallbackUsed)
        {
            warnings.Add("Generated using deterministic LocalHeuristic rule engine (Generative AI provider is not active).");
        }

        var normalizedFormFields = NormalizeFormFields(spec.FormFields);
        var startStepConfigJson = normalizedFormFields.Count > 0
            ? JsonSerializer.Serialize(new { formFields = normalizedFormFields }, CamelJsonOptions)
            : null;

        var defaultApproverRoleId = roleIdByName.GetValueOrDefault(SystemRoles.Approver);
        if (defaultApproverRoleId == Guid.Empty)
        {
            defaultApproverRoleId = validRoleIds.FirstOrDefault();
        }

        var stepRequests = BuildStepRequests(
            spec.Steps,
            roleIdByName,
            defaultApproverRoleId,
            startStepConfigJson,
            warnings);

        var transitionRequests = BuildTransitionRequests(spec.Transitions, warnings);

        var validation = graphValidator.Validate(stepRequests, transitionRequests, validRoleIds);
        if (!validation.IsValid)
        {
            return new WeaveAiGenerationResult(
                Succeeded: false,
                ErrorMessage: "AI-generated workflow failed graph validation.",
                ValidationErrors: validation.Errors);
        }

        var code = SanitizeCode(!string.IsNullOrWhiteSpace(request.WorkflowCodeHint)
            ? request.WorkflowCodeHint
            : spec.Code);
        var name = string.IsNullOrWhiteSpace(spec.Name)
            ? "AI Generated Workflow"
            : spec.Name.Trim()[..Math.Min(150, spec.Name.Trim().Length)];
        var category = NormalizeOptional(request.CategoryHint ?? spec.Category, 100);
        var description = NormalizeOptional(spec.Description ?? request.Description, 1000);
        var defaultSla = request.DefaultSlaMinutes ?? (spec.DefaultSlaMinutes > 0 ? spec.DefaultSlaMinutes : 1440);
        var changeNotes = NormalizeOptional(
            string.IsNullOrWhiteSpace(spec.ChangeNotes)
                ? $"Generated by WEAVE AI ({actualProvider.ProviderName}) — Draft pending Admin review"
                : spec.ChangeNotes,
            500);

        var createWorkflowRequest = new CreateWorkflowRequest(
            Code: code,
            Name: name,
            Description: description,
            Category: category,
            InitialVersion: new CreateWorkflowVersionRequest(
                ChangeNotes: changeNotes,
                DefaultSlaMinutes: defaultSla,
                Steps: stepRequests,
                Transitions: transitionRequests));

        var provenance = new AiGenerationProvenanceDto(
            ProviderUsed: actualProvider.ProviderName,
            GenerationMode: actualProvider.IsGenerativeAi ? "GenerativeAi" : "RuleBasedFallback",
            IsGenerativeAi: actualProvider.IsGenerativeAi,
            FallbackUsed: fallbackUsed,
            ModelUsed: spec.ModelUsed);

        return new WeaveAiGenerationResult(
            Succeeded: true,
            Data: new GeneratedWorkflowDraftResponse(
                createWorkflowRequest,
                normalizedFormFields,
                validation,
                provenance,
                warnings));
    }

    private List<CreateWorkflowStepRequest> BuildStepRequests(
        IReadOnlyList<AiStepSpec> rawSteps,
        IReadOnlyDictionary<string, Guid> roleIdByName,
        Guid defaultApproverRoleId,
        string? startStepConfigJson,
        List<string> warnings)
    {
        var steps = new List<CreateWorkflowStepRequest>(rawSteps.Count);

        for (var i = 0; i < rawSteps.Count; i++)
        {
            var raw = rawSteps[i];
            if (!Enum.TryParse<WorkflowStepType>(raw.StepType?.Trim(), ignoreCase: true, out var stepType))
            {
                stepType = WorkflowStepType.AutomatedTask;
                warnings.Add($"Unrecognized stepType '{raw.StepType}' on '{raw.StepKey}' defaulted to AutomatedTask.");
            }

            Guid? assignedRoleId = null;
            if (!string.IsNullOrWhiteSpace(raw.AssignedRoleName))
            {
                if (roleIdByName.TryGetValue(raw.AssignedRoleName.Trim(), out var resolvedId))
                {
                    assignedRoleId = resolvedId;
                }
                else if (stepType == WorkflowStepType.HumanApproval && defaultApproverRoleId != Guid.Empty)
                {
                    assignedRoleId = defaultApproverRoleId;
                    warnings.Add($"Role '{raw.AssignedRoleName}' on step '{raw.StepKey}' does not exist; mapped to '{SystemRoles.Approver}'.");
                }
            }
            else if (stepType == WorkflowStepType.HumanApproval && defaultApproverRoleId != Guid.Empty)
            {
                assignedRoleId = defaultApproverRoleId;
            }

            var stepKey = SanitizeStepKey(raw.StepKey, i + 1);
            var name = string.IsNullOrWhiteSpace(raw.Name) ? stepKey : raw.Name.Trim()[..Math.Min(150, raw.Name.Trim().Length)];

            steps.Add(new CreateWorkflowStepRequest(
                StepKey: stepKey,
                Name: name,
                Description: NormalizeOptional(raw.Description, 500),
                StepType: stepType,
                SequenceOrder: raw.SequenceOrder > 0 ? raw.SequenceOrder : i + 1,
                AssignedRoleId: assignedRoleId,
                SlaMinutes: raw.SlaMinutes is > 0 ? raw.SlaMinutes : null,
                RequiresApproval: raw.RequiresApproval || stepType == WorkflowStepType.HumanApproval,
                AllowRejection: raw.AllowRejection,
                ConfigurationJson: stepType == WorkflowStepType.Start ? startStepConfigJson : null,
                PositionX: i * 240,
                PositionY: 0));
        }

        return steps;
    }

    private List<CreateWorkflowTransitionRequest> BuildTransitionRequests(
        IReadOnlyList<AiTransitionSpec> rawTransitions,
        List<string> warnings)
    {
        var transitions = new List<CreateWorkflowTransitionRequest>(rawTransitions.Count);

        foreach (var raw in rawTransitions)
        {
            if (!Enum.TryParse<TransitionTriggerType>(raw.TriggerType?.Trim(), ignoreCase: true, out var triggerType))
            {
                triggerType = TransitionTriggerType.Sequential;
                warnings.Add($"Unrecognized triggerType '{raw.TriggerType}' defaulted to Sequential.");
            }

            var condition = string.IsNullOrWhiteSpace(raw.ConditionExpression)
                ? null
                : raw.ConditionExpression.Trim();

            if (!string.IsNullOrEmpty(condition))
            {
                try
                {
                    // Dry-run syntax verification against empty JSON object using existing ConditionEvaluator.
                    conditionEvaluator.Evaluate(condition, "{}");
                }
                catch (ConditionEvaluationException ex)
                {
                    warnings.Add($"Removed invalid condition '{condition}' on transition '{raw.FromStepKey} -> {raw.ToStepKey}': {ex.Message}");
                    condition = null;
                }
            }

            transitions.Add(new CreateWorkflowTransitionRequest(
                FromStepKey: raw.FromStepKey?.Trim() ?? string.Empty,
                ToStepKey: raw.ToStepKey?.Trim() ?? string.Empty,
                Name: NormalizeOptional(raw.Name, 150),
                TriggerType: triggerType,
                ConditionExpression: condition,
                Priority: raw.Priority,
                IsDefault: raw.IsDefault));
        }

        return transitions;
    }

    private static List<GeneratedFormFieldDto> NormalizeFormFields(IReadOnlyList<GeneratedFormFieldDto> fields)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var normalized = new List<GeneratedFormFieldDto>();

        foreach (var field in fields)
        {
            var key = string.IsNullOrWhiteSpace(field.Key) ? null : field.Key.Trim();
            if (key is null || !seen.Add(key))
            {
                continue;
            }

            var type = field.Type?.Trim().ToLowerInvariant() switch
            {
                "number" or "boolean" or "date" or "select" or "string" => field.Type.Trim().ToLowerInvariant(),
                _ => "string"
            };

            normalized.Add(field with
            {
                Key = key,
                Label = string.IsNullOrWhiteSpace(field.Label) ? key : field.Label.Trim(),
                Type = type,
                Validation = field.Validation ?? new GeneratedFormValidationDto(Required: false)
            });
        }

        return normalized;
    }

    private static string SanitizeStepKey(string? raw, int index)
    {
        var candidate = string.IsNullOrWhiteSpace(raw) ? $"step_{index}" : raw.Trim();
        return candidate[..Math.Min(64, candidate.Length)];
    }

    private static string SanitizeCode(string? raw)
    {
        var cleaned = CodeSanitizeRegex().Replace((raw ?? "AI_WORKFLOW").Trim().ToUpperInvariant(), "_");
        if (string.IsNullOrWhiteSpace(cleaned))
        {
            cleaned = "AI_WORKFLOW";
        }
        return cleaned[..Math.Min(64, cleaned.Length)];
    }

    private static string? NormalizeOptional(string? value, int maxLen)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }
        var trimmed = value.Trim();
        return trimmed.Length <= maxLen ? trimmed : trimmed[..maxLen];
    }

    [GeneratedRegex("[^A-Z0-9_-]", RegexOptions.CultureInvariant)]
    private static partial Regex CodeSanitizeRegex();
}
