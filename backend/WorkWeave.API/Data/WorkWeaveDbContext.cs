using Microsoft.EntityFrameworkCore;
using WorkWeave.API.Domain.Entities;

namespace WorkWeave.API.Data;

public class WorkWeaveDbContext : DbContext
{
    public WorkWeaveDbContext(DbContextOptions<WorkWeaveDbContext> options)
        : base(options)
    {
    }

    public DbSet<Role> Roles => Set<Role>();
    public DbSet<User> Users => Set<User>();
    public DbSet<WorkflowDefinition> WorkflowDefinitions => Set<WorkflowDefinition>();
    public DbSet<WorkflowVersion> WorkflowVersions => Set<WorkflowVersion>();
    public DbSet<WorkflowStep> WorkflowSteps => Set<WorkflowStep>();
    public DbSet<WorkflowTransition> WorkflowTransitions => Set<WorkflowTransition>();
    public DbSet<WorkflowInstance> WorkflowInstances => Set<WorkflowInstance>();
    public DbSet<StepExecution> StepExecutions => Set<StepExecution>();
    public DbSet<HumanTask> HumanTasks => Set<HumanTask>();
    public DbSet<WorkflowEventLog> WorkflowEventLogs => Set<WorkflowEventLog>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<NotificationOutboxMessage> NotificationOutboxMessages => Set<NotificationOutboxMessage>();
    public DbSet<WorkflowAttachment> WorkflowAttachments => Set<WorkflowAttachment>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(WorkWeaveDbContext).Assembly);
    }
}
