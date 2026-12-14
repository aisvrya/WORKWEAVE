using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using WorkWeave.API.Domain.Entities;

namespace WorkWeave.API.Data.Configurations;

public class WorkflowAttachmentConfiguration : IEntityTypeConfiguration<WorkflowAttachment>
{
    public void Configure(EntityTypeBuilder<WorkflowAttachment> builder)
    {
        builder.ToTable("WorkflowAttachments");
        builder.HasKey(a => a.Id);

        builder.Property(a => a.FieldKey)
            .IsRequired()
            .HasMaxLength(100);

        builder.Property(a => a.OriginalFileName)
            .IsRequired()
            .HasMaxLength(255);

        builder.Property(a => a.StoredFileName)
            .IsRequired()
            .HasMaxLength(260);

        builder.Property(a => a.ContentType)
            .IsRequired()
            .HasMaxLength(120);

        builder.Property(a => a.FileExtension)
            .IsRequired()
            .HasMaxLength(20);

        builder.Property(a => a.Sha256Hash)
            .IsRequired()
            .HasMaxLength(64);

        builder.Property(a => a.Status)
            .HasConversion<string>()
            .HasMaxLength(24)
            .IsRequired();

        builder.HasIndex(a => a.StoredFileName)
            .IsUnique()
            .HasDatabaseName("UX_WorkflowAttachments_StoredFileName");

        builder.HasIndex(a => new { a.WorkflowInstanceId, a.IsDeleted })
            .HasDatabaseName("IX_WorkflowAttachments_Instance_IsDeleted");

        builder.HasIndex(a => new { a.Status, a.ExpiresAtUtc })
            .HasDatabaseName("IX_WorkflowAttachments_Status_ExpiresAtUtc");

        builder.HasOne(a => a.WorkflowInstance)
            .WithMany()
            .HasForeignKey(a => a.WorkflowInstanceId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(a => a.UploadedByUser)
            .WithMany()
            .HasForeignKey(a => a.UploadedByUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
