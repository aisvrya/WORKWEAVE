using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using WorkWeave.API.Domain.Entities;

namespace WorkWeave.API.Data.Configurations;

public class WorkflowInstanceConfiguration : IEntityTypeConfiguration<WorkflowInstance>
{
    public void Configure(EntityTypeBuilder<WorkflowInstance> builder)
    {
        builder.ToTable("WorkflowInstances");
        builder.HasKey(i => i.Id);

        builder.Property(i => i.CorrelationKey)
            .HasMaxLength(128);

        builder.Property(i => i.Status)
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(i => i.Priority)
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(i => i.InputPayloadJson)
            .HasColumnType("nvarchar(max)");

        builder.Property(i => i.ContextDataJson)
            .HasColumnType("nvarchar(max)");

        builder.Property(i => i.OutcomeReason)
            .HasMaxLength(1000);

        builder.Property(i => i.CreatedAtUtc)
            .IsRequired();

        builder.Property(i => i.LastUpdatedAtUtc)
            .IsRequired();

        builder.Property(i => i.RowVersion)
            .IsRowVersion();

        builder.HasOne(i => i.WorkflowDefinition)
            .WithMany(d => d.Instances)
            .HasForeignKey(i => i.WorkflowDefinitionId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(i => i.WorkflowVersion)
            .WithMany(v => v.Instances)
            .HasForeignKey(i => i.WorkflowVersionId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(i => i.CurrentStep)
            .WithMany(s => s.CurrentInstances)
            .HasForeignKey(i => i.CurrentStepId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(i => i.StartedByUser)
            .WithMany(u => u.StartedWorkflowInstances)
            .HasForeignKey(i => i.StartedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(i => new { i.Status, i.CreatedAtUtc })
            .HasDatabaseName("IX_WorkflowInstances_Status_CreatedAtUtc");

        builder.HasIndex(i => new { i.WorkflowVersionId, i.Status })
            .HasDatabaseName("IX_WorkflowInstances_Version_Status");

        builder.HasIndex(i => new { i.WorkflowDefinitionId, i.StartedAtUtc })
            .HasDatabaseName("IX_WorkflowInstances_Definition_StartedAtUtc");

        builder.HasIndex(i => i.CorrelationKey)
            .HasDatabaseName("IX_WorkflowInstances_CorrelationKey");
    }
}
