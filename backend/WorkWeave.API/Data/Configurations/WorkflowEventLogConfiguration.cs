using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using WorkWeave.API.Domain.Entities;

namespace WorkWeave.API.Data.Configurations;

public class WorkflowEventLogConfiguration : IEntityTypeConfiguration<WorkflowEventLog>
{
    public void Configure(EntityTypeBuilder<WorkflowEventLog> builder)
    {
        builder.ToTable("WorkflowEventLogs");
        builder.HasKey(l => l.Id);

        builder.Property(l => l.EventType)
            .HasConversion<string>()
            .HasMaxLength(48)
            .IsRequired();

        builder.Property(l => l.StepKey)
            .HasMaxLength(64);

        builder.Property(l => l.FromStepKey)
            .HasMaxLength(64);

        builder.Property(l => l.ToStepKey)
            .HasMaxLength(64);

        builder.Property(l => l.Summary)
            .IsRequired()
            .HasMaxLength(500);

        builder.Property(l => l.DetailsJson)
            .HasColumnType("nvarchar(max)");

        builder.Property(l => l.OccurredAtUtc)
            .IsRequired();

        builder.Property(l => l.RecordedAtUtc)
            .IsRequired();

        builder.HasOne(l => l.WorkflowInstance)
            .WithMany(i => i.EventLogs)
            .HasForeignKey(l => l.WorkflowInstanceId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(l => l.WorkflowDefinition)
            .WithMany(d => d.EventLogs)
            .HasForeignKey(l => l.WorkflowDefinitionId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(l => l.StepExecution)
            .WithMany(e => e.EventLogs)
            .HasForeignKey(l => l.StepExecutionId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(l => l.HumanTask)
            .WithMany(t => t.EventLogs)
            .HasForeignKey(l => l.HumanTaskId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(l => l.ActorUser)
            .WithMany(u => u.AuditEvents)
            .HasForeignKey(l => l.ActorUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(l => new { l.WorkflowInstanceId, l.OccurredAtUtc })
            .HasDatabaseName("IX_WorkflowEventLogs_Instance_OccurredAtUtc");

        builder.HasIndex(l => new { l.EventType, l.OccurredAtUtc })
            .HasDatabaseName("IX_WorkflowEventLogs_EventType_OccurredAtUtc");

        builder.HasIndex(l => new { l.WorkflowDefinitionId, l.OccurredAtUtc })
            .HasDatabaseName("IX_WorkflowEventLogs_Definition_OccurredAtUtc");

        builder.HasIndex(l => new { l.ActorUserId, l.OccurredAtUtc })
            .HasDatabaseName("IX_WorkflowEventLogs_ActorUser_OccurredAtUtc");
    }
}
