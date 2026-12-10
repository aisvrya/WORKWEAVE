using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using WorkWeave.API.Domain.Entities;

namespace WorkWeave.API.Data.Configurations;

public class StepExecutionConfiguration : IEntityTypeConfiguration<StepExecution>
{
    public void Configure(EntityTypeBuilder<StepExecution> builder)
    {
        builder.ToTable("StepExecutions");
        builder.HasKey(e => e.Id);

        builder.Property(e => e.AttemptNumber)
            .IsRequired();

        builder.Property(e => e.Status)
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(e => e.InputDataJson)
            .HasColumnType("nvarchar(max)");

        builder.Property(e => e.OutputDataJson)
            .HasColumnType("nvarchar(max)");

        builder.Property(e => e.ErrorMessage)
            .HasMaxLength(2000);

        builder.Property(e => e.StartedAtUtc)
            .IsRequired();

        builder.HasOne(e => e.WorkflowInstance)
            .WithMany(i => i.StepExecutions)
            .HasForeignKey(e => e.WorkflowInstanceId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(e => e.WorkflowStep)
            .WithMany(s => s.StepExecutions)
            .HasForeignKey(e => e.WorkflowStepId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(e => e.ExecutedByUser)
            .WithMany(u => u.ExecutedSteps)
            .HasForeignKey(e => e.ExecutedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(e => e.TakenTransition)
            .WithMany(t => t.TakenByStepExecutions)
            .HasForeignKey(e => e.TakenTransitionId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(e => new { e.WorkflowInstanceId, e.StartedAtUtc })
            .HasDatabaseName("IX_StepExecutions_Instance_StartedAtUtc");

        builder.HasIndex(e => new { e.WorkflowStepId, e.Status })
            .HasDatabaseName("IX_StepExecutions_Step_Status");

        builder.HasIndex(e => new { e.WorkflowInstanceId, e.WorkflowStepId, e.AttemptNumber })
            .IsUnique()
            .HasDatabaseName("IX_StepExecutions_Instance_Step_Attempt");
    }
}
