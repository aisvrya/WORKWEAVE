using System.ComponentModel.DataAnnotations;
using WorkWeave.API.Domain.Enums;

namespace WorkWeave.API.Domain.Entities;

public class WorkflowEventLog
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid? WorkflowInstanceId { get; set; }
    public Guid? WorkflowDefinitionId { get; set; }
    public Guid? StepExecutionId { get; set; }
    public Guid? HumanTaskId { get; set; }
    public Guid? ActorUserId { get; set; }

    public WorkflowEventType EventType { get; set; }

    [MaxLength(64)]
    public string? StepKey { get; set; }

    [MaxLength(64)]
    public string? FromStepKey { get; set; }

    [MaxLength(64)]
    public string? ToStepKey { get; set; }

    [Required]
    [MaxLength(500)]
    public string Summary { get; set; } = string.Empty;

    public string? DetailsJson { get; set; }

    public DateTimeOffset OccurredAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset RecordedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public WorkflowInstance? WorkflowInstance { get; set; }
    public WorkflowDefinition? WorkflowDefinition { get; set; }
    public StepExecution? StepExecution { get; set; }
    public HumanTask? HumanTask { get; set; }
    public User? ActorUser { get; set; }
}
