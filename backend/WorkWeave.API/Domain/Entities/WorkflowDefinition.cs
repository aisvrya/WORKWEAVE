using System.ComponentModel.DataAnnotations;

namespace WorkWeave.API.Domain.Entities;

public class WorkflowDefinition
{
    public Guid Id { get; set; } = Guid.NewGuid();

    [Required]
    [MaxLength(64)]
    public string Code { get; set; } = string.Empty;

    [Required]
    [MaxLength(150)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(1000)]
    public string? Description { get; set; }

    [MaxLength(100)]
    public string? Category { get; set; }

    public bool IsActive { get; set; } = true;

    [Required]
    public Guid CreatedByUserId { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? UpdatedAtUtc { get; set; }

    public User CreatedByUser { get; set; } = null!;
    public ICollection<WorkflowVersion> Versions { get; set; } = new List<WorkflowVersion>();
    public ICollection<WorkflowInstance> Instances { get; set; } = new List<WorkflowInstance>();
    public ICollection<WorkflowEventLog> EventLogs { get; set; } = new List<WorkflowEventLog>();
}
