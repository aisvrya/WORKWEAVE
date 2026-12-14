using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using WorkWeave.API.Domain.Entities;

namespace WorkWeave.API.Data.Configurations;

public class HumanTaskConfiguration : IEntityTypeConfiguration<HumanTask>
{
    public void Configure(EntityTypeBuilder<HumanTask> builder)
    {
        builder.ToTable("HumanTasks");
        builder.HasKey(t => t.Id);

        builder.Property(t => t.Title)
            .IsRequired()
            .HasMaxLength(200);

        builder.Property(t => t.Instructions)
            .HasMaxLength(2000);

        builder.Property(t => t.Status)
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(t => t.DecisionComment)
            .HasMaxLength(2000);

        builder.Property(t => t.CreatedAtUtc)
            .IsRequired();

        builder.Property(t => t.RowVersion)
            .IsRowVersion();

        builder.HasOne(t => t.WorkflowInstance)
            .WithMany(i => i.HumanTasks)
            .HasForeignKey(t => t.WorkflowInstanceId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(t => t.StepExecution)
            .WithMany(e => e.HumanTasks)
            .HasForeignKey(t => t.StepExecutionId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(t => t.AssignedRole)
            .WithMany(r => r.AssignedHumanTasks)
            .HasForeignKey(t => t.AssignedRoleId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(t => t.AssignedToUser)
            .WithMany(u => u.AssignedHumanTasks)
            .HasForeignKey(t => t.AssignedToUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(t => t.CompletedByUser)
            .WithMany(u => u.CompletedHumanTasks)
            .HasForeignKey(t => t.CompletedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(t => new { t.Status, t.AssignedRoleId, t.DueAtUtc })
            .HasDatabaseName("IX_HumanTasks_Status_AssignedRole_DueAtUtc");

        builder.HasIndex(t => new { t.Status, t.AssignedToUserId })
            .HasDatabaseName("IX_HumanTasks_Status_AssignedToUser");

        builder.HasIndex(t => new { t.WorkflowInstanceId, t.Status })
            .HasDatabaseName("IX_HumanTasks_Instance_Status");

        builder.HasIndex(t => t.StepExecutionId)
            .HasDatabaseName("IX_HumanTasks_StepExecutionId");
    }
}
