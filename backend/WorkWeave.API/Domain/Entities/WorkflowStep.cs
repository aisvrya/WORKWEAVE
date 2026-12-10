using System.ComponentModel.DataAnnotations;
using WorkWeave.API.Domain.Enums;

namespace WorkWeave.API.Domain.Entities;

public class WorkflowStep
{
    public Guid Id { get; set; } = Guid.NewGuid();

    [Required]
    public Guid WorkflowVersionId { get; set; }

    [Required]
    [MaxLength(64)]
    public string StepKey { get; set; } = string.Empty;

    [Required]
    [MaxLength(150)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(500)]
    public string? Description { get; set; }

    public WorkflowStepType StepType { get; set; } = WorkflowStepType.AutomatedTask;

    [Range(0, int.MaxValue)]
    public int SequenceOrder { get; set; }

    public Guid? AssignedRoleId { get; set; }

    [Range(1, int.MaxValue)]
    public int? SlaMinutes { get; set; }

    public bool RequiresApproval { get; set; }
    public bool AllowRejection { get; set; }

    public string? ConfigurationJson { get; set; }

    public double PositionX { get; set; }
    public double PositionY { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public WorkflowVersion WorkflowVersion { get; set; } = null!;
    public Role? AssignedRole { get; set; }
    public ICollection<WorkflowTransition> OutgoingTransitions { get; set; } = new List<WorkflowTransition>();
    public ICollection<WorkflowTransition> IncomingTransitions { get; set; } = new List<WorkflowTransition>();
    public ICollection<WorkflowInstance> CurrentInstances { get; set; } = new List<WorkflowInstance>();
    public ICollection<StepExecution> StepExecutions { get; set; } = new List<StepExecution>();
}
