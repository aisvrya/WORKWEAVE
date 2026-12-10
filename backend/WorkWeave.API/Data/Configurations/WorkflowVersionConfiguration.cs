using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using WorkWeave.API.Domain.Entities;

namespace WorkWeave.API.Data.Configurations;

public class WorkflowVersionConfiguration : IEntityTypeConfiguration<WorkflowVersion>
{
    public void Configure(EntityTypeBuilder<WorkflowVersion> builder)
    {
        builder.ToTable("WorkflowVersions");
        builder.HasKey(v => v.Id);

        builder.Property(v => v.VersionNumber)
            .IsRequired();

        builder.Property(v => v.Status)
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(v => v.ChangeNotes)
            .HasMaxLength(500);

        builder.Property(v => v.CreatedAtUtc)
            .IsRequired();

        builder.HasOne(v => v.WorkflowDefinition)
            .WithMany(d => d.Versions)
            .HasForeignKey(v => v.WorkflowDefinitionId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(v => v.CreatedByUser)
            .WithMany(u => u.CreatedWorkflowVersions)
            .HasForeignKey(v => v.CreatedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(v => new { v.WorkflowDefinitionId, v.VersionNumber })
            .IsUnique()
            .HasDatabaseName("IX_WorkflowVersions_Definition_VersionNumber");

        builder.HasIndex(v => new { v.WorkflowDefinitionId, v.Status })
            .HasDatabaseName("IX_WorkflowVersions_Definition_Status");
    }
}
