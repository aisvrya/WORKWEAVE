using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using WorkWeave.API.Domain.Entities;

namespace WorkWeave.API.Data.Configurations;

public class WorkflowTransitionConfiguration : IEntityTypeConfiguration<WorkflowTransition>
{
    public void Configure(EntityTypeBuilder<WorkflowTransition> builder)
    {
        builder.ToTable("WorkflowTransitions");
        builder.HasKey(t => t.Id);

        builder.Property(t => t.Name)
            .HasMaxLength(150);

        builder.Property(t => t.TriggerType)
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(t => t.ConditionExpression)
            .HasMaxLength(1000);

        builder.Property(t => t.CreatedAtUtc)
            .IsRequired();

        builder.HasOne(t => t.WorkflowVersion)
            .WithMany(v => v.Transitions)
            .HasForeignKey(t => t.WorkflowVersionId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(t => t.FromStep)
            .WithMany(s => s.OutgoingTransitions)
            .HasForeignKey(t => t.FromStepId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(t => t.ToStep)
            .WithMany(s => s.IncomingTransitions)
            .HasForeignKey(t => t.ToStepId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(t => new { t.WorkflowVersionId, t.FromStepId, t.Priority })
            .HasDatabaseName("IX_WorkflowTransitions_Version_FromStep_Priority");

        builder.HasIndex(t => t.ToStepId)
            .HasDatabaseName("IX_WorkflowTransitions_ToStepId");
    }
}
