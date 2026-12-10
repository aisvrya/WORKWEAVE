using System.ComponentModel.DataAnnotations;
using WorkWeave.API.Domain.Enums;

namespace WorkWeave.API.Workflows.Models;

public record CreateWorkflowRequest(
    [param: Required, MaxLength(64), RegularExpression("^[A-Za-z0-9_-]+$", ErrorMessage = "Code may contain only letters, digits, hyphens, and underscores.")]
    string Code,
    [param: Required, MaxLength(150)]
    string Name,
    [param: MaxLength(1000)]
    string? Description,
    [param: MaxLength(100)]
    string? Category,
    CreateWorkflowVersionRequest? InitialVersion = null
);

public record CreateWorkflowVersionRequest(
    [param: MaxLength(500)]
    string? ChangeNotes,
    [param: Range(1, int.MaxValue)]
    int? DefaultSlaMinutes,
    [param: Required, MinLength(1)]
    IReadOnlyList<CreateWorkflowStepRequest> Steps,
    IReadOnlyList<CreateWorkflowTransitionRequest>? Transitions = null
);

public record CreateWorkflowStepRequest(
    [param: Required, MaxLength(64)]
    string StepKey,
    [param: Required, MaxLength(150)]
    string Name,
    [param: MaxLength(500)]
    string? Description,
    WorkflowStepType StepType,
    [param: Range(0, int.MaxValue)]
    int SequenceOrder,
    Guid? AssignedRoleId,
    [param: Range(1, int.MaxValue)]
    int? SlaMinutes,
    bool RequiresApproval,
    bool AllowRejection,
    string? ConfigurationJson,
    double PositionX,
    double PositionY
);

public record CreateWorkflowTransitionRequest(
    [param: Required, MaxLength(64)]
    string FromStepKey,
    [param: Required, MaxLength(64)]
    string ToStepKey,
    [param: MaxLength(150)]
    string? Name = null,
    TransitionTriggerType TriggerType = TransitionTriggerType.Sequential,
    [param: MaxLength(1000)]
    string? ConditionExpression = null,
    int Priority = 0,
    bool IsDefault = false
);

public record WorkflowDefinitionSummaryDto(
    Guid Id,
    string Code,
    string Name,
    string? Description,
    string? Category,
    bool IsActive,
    Guid CreatedByUserId,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? UpdatedAtUtc,
    int? LatestVersionNumber,
    int? PublishedVersionNumber,
    Guid? PublishedVersionId,
    int VersionCount
);

public record WorkflowDefinitionDetailDto(
    Guid Id,
    string Code,
    string Name,
    string? Description,
    string? Category,
    bool IsActive,
    Guid CreatedByUserId,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? UpdatedAtUtc,
    IReadOnlyList<WorkflowVersionDetailDto> Versions
);

public record WorkflowVersionDetailDto(
    Guid Id,
    Guid WorkflowDefinitionId,
    int VersionNumber,
    WorkflowVersionStatus Status,
    string? ChangeNotes,
    int? DefaultSlaMinutes,
    Guid CreatedByUserId,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? PublishedAtUtc,
    DateTimeOffset? ArchivedAtUtc,
    IReadOnlyList<WorkflowStepDto> Steps,
    IReadOnlyList<WorkflowTransitionDto> Transitions
);

public record WorkflowStepDto(
    Guid Id,
    string StepKey,
    string Name,
    string? Description,
    WorkflowStepType StepType,
    int SequenceOrder,
    Guid? AssignedRoleId,
    string? AssignedRoleName,
    int? SlaMinutes,
    bool RequiresApproval,
    bool AllowRejection,
    string? ConfigurationJson,
    double PositionX,
    double PositionY,
    DateTimeOffset CreatedAtUtc
);

public record WorkflowTransitionDto(
    Guid Id,
    Guid FromStepId,
    string FromStepKey,
    Guid ToStepId,
    string ToStepKey,
    string? Name,
    TransitionTriggerType TriggerType,
    string? ConditionExpression,
    int Priority,
    bool IsDefault,
    DateTimeOffset CreatedAtUtc
);
