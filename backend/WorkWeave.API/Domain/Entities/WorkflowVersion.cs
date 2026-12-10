using System.ComponentModel.DataAnnotations;
using WorkWeave.API.Domain.Enums;

namespace WorkWeave.API.Domain.Entities;

public class WorkflowVersion
{
    public Guid Id { get; set; } = Guid.NewGuid();

    [Required]
    public Guid WorkflowDefinitionId { get; set; }

    [Range(1, int.MaxValue)]
    public int VersionNumber { get; set; } = 1;

    public WorkflowVersionStatus Status { get; set; } = WorkflowVersionStatus.Draft;

    [MaxLength(500)]
    public string? ChangeNotes { get; set; }

    [Range(1, int.MaxValue)]
    public int? DefaultSlaMinutes { get; set; }

    [Required]
    public Guid CreatedByUserId { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? PublishedAtUtc { get; set; }
    public DateTimeOffset? ArchivedAtUtc { get; set; }

    public WorkflowDefinition WorkflowDefinition { get; set; } = null!;
    public User CreatedByUser { get; set; } = null!;
    public ICollection<WorkflowStep> Steps { get; set; } = new List<WorkflowStep>();
    public ICollection<WorkflowTransition> Transitions { get; set; } = new List<WorkflowTransition>();
    public ICollection<WorkflowInstance> Instances { get; set; } = new List<WorkflowInstance>();
}
