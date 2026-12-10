using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using WorkWeave.API.Domain.Entities;

namespace WorkWeave.API.Data.Configurations;

public class WorkflowDefinitionConfiguration : IEntityTypeConfiguration<WorkflowDefinition>
{
    public void Configure(EntityTypeBuilder<WorkflowDefinition> builder)
    {
        builder.ToTable("WorkflowDefinitions");
        builder.HasKey(d => d.Id);

        builder.Property(d => d.Code)
            .IsRequired()
            .HasMaxLength(64);

        builder.Property(d => d.Name)
            .IsRequired()
            .HasMaxLength(150);

        builder.Property(d => d.Description)
            .HasMaxLength(1000);

        builder.Property(d => d.Category)
            .HasMaxLength(100);

        builder.Property(d => d.CreatedAtUtc)
            .IsRequired();

        builder.HasOne(d => d.CreatedByUser)
            .WithMany(u => u.CreatedWorkflowDefinitions)
            .HasForeignKey(d => d.CreatedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(d => d.Code)
            .IsUnique()
            .HasDatabaseName("IX_WorkflowDefinitions_Code");

        builder.HasIndex(d => new { d.IsActive, d.Category })
            .HasDatabaseName("IX_WorkflowDefinitions_IsActive_Category");
    }
}
