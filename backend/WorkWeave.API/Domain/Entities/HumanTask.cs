using System.ComponentModel.DataAnnotations;
using WorkWeave.API.Domain.Enums;

namespace WorkWeave.API.Domain.Entities;

public class HumanTask
{
    public Guid Id { get; set; } = Guid.NewGuid();

    [Required]
    public Guid WorkflowInstanceId { get; set; }

    [Required]
    public Guid StepExecutionId { get; set; }

    [Required]
    [MaxLength(200)]
    public string Title { get; set; } = string.Empty;

    [MaxLength(2000)]
    public string? Instructions { get; set; }

    public HumanTaskStatus Status { get; set; } = HumanTaskStatus.Pending;

    public Guid? AssignedRoleId { get; set; }
    public Guid? AssignedToUserId { get; set; }
    public Guid? CompletedByUserId { get; set; }

    [MaxLength(2000)]
    public string? DecisionComment { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ClaimedAtUtc { get; set; }
    public DateTimeOffset? DueAtUtc { get; set; }
    public DateTimeOffset? CompletedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];

    public WorkflowInstance WorkflowInstance { get; set; } = null!;
    public StepExecution StepExecution { get; set; } = null!;
    public Role? AssignedRole { get; set; }
    public User? AssignedToUser { get; set; }
    public User? CompletedByUser { get; set; }
    public ICollection<WorkflowEventLog> EventLogs { get; set; } = new List<WorkflowEventLog>();
}
