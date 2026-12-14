using WorkWeave.API.Domain.Enums;

namespace WorkWeave.API.Domain.Entities;

public class WorkflowAttachment
{
    public Guid Id { get; set; }
    public Guid? WorkflowInstanceId { get; set; }
    public string FieldKey { get; set; } = "attachments";
    public string OriginalFileName { get; set; } = string.Empty;
    public string StoredFileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = "application/octet-stream";
    public string FileExtension { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public string Sha256Hash { get; set; } = string.Empty;
    public Guid UploadedByUserId { get; set; }
    public int RevisionAttemptNumber { get; set; } = 1;
    public AttachmentStatus Status { get; set; } = AttachmentStatus.Temporary;
    public bool IsDeleted { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset? AttachedAtUtc { get; set; }
    public DateTimeOffset? RemovedAtUtc { get; set; }
    public DateTimeOffset? ExpiresAtUtc { get; set; }

    public WorkflowInstance? WorkflowInstance { get; set; }
    public User UploadedByUser { get; set; } = null!;
}
