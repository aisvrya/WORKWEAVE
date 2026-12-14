using System.ComponentModel.DataAnnotations;

namespace WorkWeave.API.Domain.Entities;

public class User
{
    public Guid Id { get; set; } = Guid.NewGuid();

    [Required]
    public Guid RoleId { get; set; }

    [Required]
    [EmailAddress]
    [MaxLength(256)]
    public string Email { get; set; } = string.Empty;

    [Required]
    [MaxLength(128)]
    public string FullName { get; set; } = string.Empty;

    [Required]
    [MaxLength(512)]
    public string PasswordHash { get; set; } = string.Empty;

    [MaxLength(100)]
    public string? Department { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? UpdatedAtUtc { get; set; }
    public DateTimeOffset? LastLoginAtUtc { get; set; }

    public Role Role { get; set; } = null!;
    public ICollection<WorkflowDefinition> CreatedWorkflowDefinitions { get; set; } = new List<WorkflowDefinition>();
    public ICollection<WorkflowVersion> CreatedWorkflowVersions { get; set; } = new List<WorkflowVersion>();
    public ICollection<WorkflowInstance> StartedWorkflowInstances { get; set; } = new List<WorkflowInstance>();
    public ICollection<StepExecution> ExecutedSteps { get; set; } = new List<StepExecution>();
    public ICollection<HumanTask> AssignedHumanTasks { get; set; } = new List<HumanTask>();
    public ICollection<HumanTask> CompletedHumanTasks { get; set; } = new List<HumanTask>();
    public ICollection<WorkflowEventLog> AuditEvents { get; set; } = new List<WorkflowEventLog>();
    public ICollection<RefreshToken> RefreshTokens { get; set; } = new List<RefreshToken>();
}
