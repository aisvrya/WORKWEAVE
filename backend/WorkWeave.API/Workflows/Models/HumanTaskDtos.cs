using System.ComponentModel.DataAnnotations;
using WorkWeave.API.Domain.Enums;

namespace WorkWeave.API.Workflows.Models;

public record TaskDecisionRequest(
    [param: MaxLength(2000)]
    string? Comment = null
);

public record HumanTaskDto(
    Guid Id,
    Guid WorkflowInstanceId,
    string WorkflowCode,
    string WorkflowName,
    Guid StepExecutionId,
    string StepKey,
    string StepName,
    string Title,
    string? Instructions,
    HumanTaskStatus Status,
    Guid? AssignedRoleId,
    string? AssignedRoleName,
    Guid? AssignedToUserId,
    string? AssignedToEmail,
    Guid? CompletedByUserId,
    string? DecisionComment,
    bool AllowRejection,
    bool IsSlaBreached,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? ClaimedAtUtc,
    DateTimeOffset? DueAtUtc,
    DateTimeOffset? CompletedAtUtc
);

public record TaskActionResponseDto(
    HumanTaskDto Task,
    WorkflowInstanceStatus InstanceStatus,
    string? NextStepKey
);
