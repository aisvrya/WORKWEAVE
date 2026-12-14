using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using WorkWeave.API.Domain.Enums;
using WorkWeave.API.Workflows.Ai;

namespace WorkWeave.API.Workflows.Models;

public record StartWorkflowInstanceRequest(
    [param: Required]
    Guid WorkflowDefinitionId,
    [param: MaxLength(128)]
    string? CorrelationKey = null,
    WorkflowPriority Priority = WorkflowPriority.Normal,
    JsonElement? InputPayload = null,
    string? InputPayloadJson = null,
    IReadOnlyList<Guid>? AttachmentIds = null
);

public record ReviseWorkflowInstanceRequest(
    JsonElement? InputPayload = null,
    string? InputPayloadJson = null,
    [param: MaxLength(2000)]
    string? RevisionComment = null,
    IReadOnlyList<Guid>? AttachmentIds = null
);

public record RevisionContextDto(
    Guid InstanceId,
    Guid WorkflowDefinitionId,
    string WorkflowCode,
    string WorkflowName,
    int VersionNumber,
    string? CorrelationKey,
    WorkflowPriority Priority,
    WorkflowInstanceStatus Status,
    string? CurrentStepKey,
    string? CurrentStepName,
    string? RevisionNotes,
    string? CurrentInputPayloadJson,
    IReadOnlyList<GeneratedFormFieldDto> FormFields,
    DateTimeOffset? DueAtUtc,
    DateTimeOffset LastUpdatedAtUtc
);

public record WorkflowInstanceSummaryDto(
    Guid Id,
    Guid WorkflowDefinitionId,
    string WorkflowCode,
    string WorkflowName,
    Guid WorkflowVersionId,
    int VersionNumber,
    Guid? CurrentStepId,
    string? CurrentStepKey,
    string? CurrentStepName,
    string? CorrelationKey,
    WorkflowInstanceStatus Status,
    WorkflowPriority Priority,
    Guid StartedByUserId,
    string? OutcomeReason,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? StartedAtUtc,
    DateTimeOffset? DueAtUtc,
    DateTimeOffset? CompletedAtUtc,
    DateTimeOffset LastUpdatedAtUtc
);

public record WorkflowInstanceDetailDto(
    Guid Id,
    Guid WorkflowDefinitionId,
    string WorkflowCode,
    string WorkflowName,
    Guid WorkflowVersionId,
    int VersionNumber,
    Guid? CurrentStepId,
    string? CurrentStepKey,
    string? CurrentStepName,
    string? CorrelationKey,
    WorkflowInstanceStatus Status,
    WorkflowPriority Priority,
    Guid StartedByUserId,
    string? InputPayloadJson,
    string? ContextDataJson,
    string? OutcomeReason,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? StartedAtUtc,
    DateTimeOffset? DueAtUtc,
    DateTimeOffset? CompletedAtUtc,
    DateTimeOffset LastUpdatedAtUtc,
    IReadOnlyList<StepExecutionDto> StepExecutions,
    IReadOnlyList<WorkflowEventLogDto> EventLogs
);

public record StepExecutionDto(
    Guid Id,
    Guid WorkflowStepId,
    string StepKey,
    string StepName,
    WorkflowStepType StepType,
    int AttemptNumber,
    StepExecutionStatus Status,
    Guid? ExecutedByUserId,
    Guid? TakenTransitionId,
    string? InputDataJson,
    string? OutputDataJson,
    string? ErrorMessage,
    long? DurationMs,
    bool IsSlaBreached,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset? CompletedAtUtc
);

public record WorkflowEventLogDto(
    Guid Id,
    WorkflowEventType EventType,
    Guid? ActorUserId,
    Guid? StepExecutionId,
    Guid? HumanTaskId,
    string? StepKey,
    string? FromStepKey,
    string? ToStepKey,
    string Summary,
    string? DetailsJson,
    DateTimeOffset OccurredAtUtc,
    DateTimeOffset RecordedAtUtc
);
