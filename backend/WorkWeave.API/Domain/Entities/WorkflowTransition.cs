using System.ComponentModel.DataAnnotations;
using WorkWeave.API.Domain.Enums;

namespace WorkWeave.API.Domain.Entities;

public class WorkflowTransition
{
    public Guid Id { get; set; } = Guid.NewGuid();

    [Required]
    public Guid WorkflowVersionId { get; set; }

    [Required]
    public Guid FromStepId { get; set; }

    [Required]
    public Guid ToStepId { get; set; }

    [MaxLength(150)]
    public string? Name { get; set; }

    public TransitionTriggerType TriggerType { get; set; } = TransitionTriggerType.Sequential;

    [MaxLength(1000)]
    public string? ConditionExpression { get; set; }

    public int Priority { get; set; }
    public bool IsDefault { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public WorkflowVersion WorkflowVersion { get; set; } = null!;
    public WorkflowStep FromStep { get; set; } = null!;
    public WorkflowStep ToStep { get; set; } = null!;
    public ICollection<StepExecution> TakenByStepExecutions { get; set; } = new List<StepExecution>();
}
