using System.ComponentModel.DataAnnotations;

namespace WorkWeave.API.Domain.Entities;

public class Role
{
    public Guid Id { get; set; } = Guid.NewGuid();

    [Required]
    [MaxLength(64)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(256)]
    public string? Description { get; set; }

    public bool IsSystemRole { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public ICollection<User> Users { get; set; } = new List<User>();
    public ICollection<WorkflowStep> AssignedSteps { get; set; } = new List<WorkflowStep>();
    public ICollection<HumanTask> AssignedHumanTasks { get; set; } = new List<HumanTask>();
}
