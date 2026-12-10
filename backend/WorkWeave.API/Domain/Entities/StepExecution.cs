using System.ComponentModel.DataAnnotations;
using WorkWeave.API.Domain.Enums;

namespace WorkWeave.API.Domain.Entities;

public class StepExecution
{
    public Guid Id { get; set; } = Guid.NewGuid();

    [Required]
    public Guid WorkflowInstanceId { get; set; }

    [Required]
    public Guid WorkflowStepId { get; set; }

    [Range(1, int.MaxValue)]
    public int AttemptNumber { get; set; } = 1;

    public StepExecutionStatus Status { get; set; } = StepExecutionStatus.Pending;

    public Guid? ExecutedByUserId { get; set; }
    public Guid? TakenTransitionId { get; set; }

    public string? InputDataJson { get; set; }
    public string? OutputDataJson { get; set; }

    [MaxLength(2000)]
    public string? ErrorMessage { get; set; }

    public long? DurationMs { get; set; }
    public bool IsSlaBreached { get; set; }

    public DateTimeOffset StartedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? CompletedAtUtc { get; set; }

    public WorkflowInstance WorkflowInstance { get; set; } = null!;
    public WorkflowStep WorkflowStep { get; set; } = null!;
    public User? ExecutedByUser { get; set; }
    public WorkflowTransition? TakenTransition { get; set; }
    public ICollection<HumanTask> HumanTasks { get; set; } = new List<HumanTask>();
    public ICollection<WorkflowEventLog> EventLogs { get; set; } = new List<WorkflowEventLog>();
}
