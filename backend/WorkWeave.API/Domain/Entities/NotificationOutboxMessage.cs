using WorkWeave.API.Domain.Enums;

namespace WorkWeave.API.Domain.Entities;

public class NotificationOutboxMessage
{
    public Guid Id { get; set; }
    public string EventKey { get; set; } = string.Empty;
    public NotificationType NotificationType { get; set; }
    public Guid? WorkflowInstanceId { get; set; }
    public Guid? HumanTaskId { get; set; }
    public Guid? RecipientUserId { get; set; }
    public string RecipientEmail { get; set; } = string.Empty;
    public string Subject { get; set; } = string.Empty;
    public string HtmlBody { get; set; } = string.Empty;
    public string TextBody { get; set; } = string.Empty;
    public NotificationDeliveryStatus Status { get; set; } = NotificationDeliveryStatus.Pending;
    public int RetryCount { get; set; }
    public DateTimeOffset NextAttemptAtUtc { get; set; }
    public DateTimeOffset? SentAtUtc { get; set; }
    public string? LastError { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }

    public WorkflowInstance? WorkflowInstance { get; set; }
    public HumanTask? HumanTask { get; set; }
    public User? RecipientUser { get; set; }
}
