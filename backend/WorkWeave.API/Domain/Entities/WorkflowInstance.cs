using System.ComponentModel.DataAnnotations;
using WorkWeave.API.Domain.Enums;

namespace WorkWeave.API.Domain.Entities;

public class WorkflowInstance
{
    public Guid Id { get; set; } = Guid.NewGuid();

    [Required]
    public Guid WorkflowDefinitionId { get; set; }

    [Required]
    public Guid WorkflowVersionId { get; set; }

    public Guid? CurrentStepId { get; set; }

    [MaxLength(128)]
    public string? CorrelationKey { get; set; }

    public WorkflowInstanceStatus Status { get; set; } = WorkflowInstanceStatus.Pending;

    public WorkflowPriority Priority { get; set; } = WorkflowPriority.Normal;

    [Required]
    public Guid StartedByUserId { get; set; }

    public string? InputPayloadJson { get; set; }
    public string? ContextDataJson { get; set; }

    [MaxLength(1000)]
    public string? OutcomeReason { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? StartedAtUtc { get; set; }
    public DateTimeOffset? DueAtUtc { get; set; }
    public DateTimeOffset? CompletedAtUtc { get; set; }
    public DateTimeOffset LastUpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public byte[] RowVersion { get; set; } = [];

    public WorkflowDefinition WorkflowDefinition { get; set; } = null!;
    public WorkflowVersion WorkflowVersion { get; set; } = null!;
    public WorkflowStep? CurrentStep { get; set; }
    public User StartedByUser { get; set; } = null!;
    public ICollection<StepExecution> StepExecutions { get; set; } = new List<StepExecution>();
    public ICollection<HumanTask> HumanTasks { get; set; } = new List<HumanTask>();
    public ICollection<WorkflowEventLog> EventLogs { get; set; } = new List<WorkflowEventLog>();
}
