namespace WorkWeave.API.Workflows.Ai;

public enum AiProviderFailureReason
{
    NotConfigured,
    Unauthorized,
    RateLimited,
    Unavailable,
    InvalidResponse
}

public sealed class AiProviderException(
    AiProviderFailureReason reason,
    string message,
    Exception? innerException = null) : Exception(message, innerException)
{
    public AiProviderFailureReason Reason { get; } = reason;
}

public sealed record AiWorkflowGenerationContext(
    string Description,
    string? WorkflowCodeHint,
    string? CategoryHint,
    int? DefaultSlaMinutes,
    IReadOnlyList<string> AvailableRoleNames
);

public sealed record AiStepSpec(
    string StepKey,
    string Name,
    string? Description,
    string StepType,
    int SequenceOrder,
    string? AssignedRoleName,
    int? SlaMinutes,
    bool RequiresApproval,
    bool AllowRejection
);

public sealed record AiTransitionSpec(
    string FromStepKey,
    string ToStepKey,
    string? Name,
    string TriggerType,
    string? ConditionExpression,
    int Priority,
    bool IsDefault
);

public sealed record AiWorkflowSpec(
    string Code,
    string Name,
    string Description,
    string Category,
    int DefaultSlaMinutes,
    string ChangeNotes,
    IReadOnlyList<GeneratedFormFieldDto> FormFields,
    IReadOnlyList<AiStepSpec> Steps,
    IReadOnlyList<AiTransitionSpec> Transitions,
    string? ModelUsed
);

public interface IAiWorkflowProvider
{
    string ProviderName { get; }
    bool IsGenerativeAi { get; }

    Task<AiWorkflowSpec> GenerateWorkflowSpecAsync(
        AiWorkflowGenerationContext context,
        CancellationToken cancellationToken = default);
}
