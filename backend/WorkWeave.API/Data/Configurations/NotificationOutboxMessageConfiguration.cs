using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using WorkWeave.API.Domain.Entities;

namespace WorkWeave.API.Data.Configurations;

public class NotificationOutboxMessageConfiguration : IEntityTypeConfiguration<NotificationOutboxMessage>
{
    public void Configure(EntityTypeBuilder<NotificationOutboxMessage> builder)
    {
        builder.ToTable("NotificationOutboxMessages");
        builder.HasKey(m => m.Id);

        builder.Property(m => m.EventKey)
            .IsRequired()
            .HasMaxLength(200);

        builder.Property(m => m.NotificationType)
            .HasConversion<string>()
            .HasMaxLength(48)
            .IsRequired();

        builder.Property(m => m.RecipientEmail)
            .IsRequired()
            .HasMaxLength(256);

        builder.Property(m => m.Subject)
            .IsRequired()
            .HasMaxLength(300);

        builder.Property(m => m.HtmlBody)
            .HasColumnType("nvarchar(max)")
            .IsRequired();

        builder.Property(m => m.TextBody)
            .HasColumnType("nvarchar(max)")
            .IsRequired();

        builder.Property(m => m.Status)
            .HasConversion<string>()
            .HasMaxLength(24)
            .IsRequired();

        builder.Property(m => m.LastError)
            .HasMaxLength(1000);

        builder.HasIndex(m => m.EventKey)
            .IsUnique()
            .HasDatabaseName("UX_NotificationOutboxMessages_EventKey");

        builder.HasIndex(m => new { m.Status, m.NextAttemptAtUtc })
            .HasDatabaseName("IX_NotificationOutboxMessages_Status_NextAttemptAtUtc");

        builder.HasIndex(m => m.WorkflowInstanceId)
            .HasDatabaseName("IX_NotificationOutboxMessages_WorkflowInstanceId");

        builder.HasOne(m => m.WorkflowInstance)
            .WithMany()
            .HasForeignKey(m => m.WorkflowInstanceId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(m => m.HumanTask)
            .WithMany()
            .HasForeignKey(m => m.HumanTaskId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(m => m.RecipientUser)
            .WithMany()
            .HasForeignKey(m => m.RecipientUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
