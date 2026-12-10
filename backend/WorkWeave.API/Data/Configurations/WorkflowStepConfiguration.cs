using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using WorkWeave.API.Domain.Entities;

namespace WorkWeave.API.Data.Configurations;

public class WorkflowStepConfiguration : IEntityTypeConfiguration<WorkflowStep>
{
    public void Configure(EntityTypeBuilder<WorkflowStep> builder)
    {
        builder.ToTable("WorkflowSteps");
        builder.HasKey(s => s.Id);

        builder.Property(s => s.StepKey)
            .IsRequired()
            .HasMaxLength(64);

        builder.Property(s => s.Name)
            .IsRequired()
            .HasMaxLength(150);

        builder.Property(s => s.Description)
            .HasMaxLength(500);

        builder.Property(s => s.StepType)
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(s => s.ConfigurationJson)
            .HasColumnType("nvarchar(max)");

        builder.Property(s => s.CreatedAtUtc)
            .IsRequired();

        builder.HasOne(s => s.WorkflowVersion)
            .WithMany(v => v.Steps)
            .HasForeignKey(s => s.WorkflowVersionId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(s => s.AssignedRole)
            .WithMany(r => r.AssignedSteps)
            .HasForeignKey(s => s.AssignedRoleId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(s => new { s.WorkflowVersionId, s.StepKey })
            .IsUnique()
            .HasDatabaseName("IX_WorkflowSteps_Version_StepKey");

        builder.HasIndex(s => new { s.WorkflowVersionId, s.SequenceOrder })
            .HasDatabaseName("IX_WorkflowSteps_Version_SequenceOrder");
    }
}
