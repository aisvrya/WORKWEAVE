namespace WorkWeave.API.Domain.Enums;

public enum WorkflowVersionStatus
{
    Draft = 0,
    Published = 1,
    Archived = 2
}

public enum WorkflowStepType
{
    Start = 0,
    AutomatedTask = 1,
    HumanApproval = 2,
    Decision = 3,
    Notification = 4,
    End = 5,
    EmployeeRevision = 6
}

public enum TransitionTriggerType
{
    Sequential = 0,
    Conditional = 1,
    OnApproved = 2,
    OnRejected = 3,
    OnTimeout = 4
}

public enum WorkflowInstanceStatus
{
    Pending = 0,
    Running = 1,
    WaitingForApproval = 2,
    Completed = 3,
    Rejected = 4,
    Failed = 5,
    Cancelled = 6,
    WaitingForRevision = 7
}

public enum WorkflowPriority
{
    Low = 0,
    Normal = 1,
    High = 2,
    Critical = 3
}

public enum StepExecutionStatus
{
    Pending = 0,
    InProgress = 1,
    WaitingForHuman = 2,
    Completed = 3,
    Approved = 4,
    Rejected = 5,
    Skipped = 6,
    Failed = 7,
    TimedOut = 8,
    WaitingForRevision = 9
}

public enum HumanTaskStatus
{
    Pending = 0,
    Claimed = 1,
    Approved = 2,
    Rejected = 3,
    Expired = 4,
    Cancelled = 5
}

public enum WorkflowEventType
{
    DefinitionCreated = 0,
    VersionPublished = 1,
    InstanceCreated = 2,
    InstanceStarted = 3,
    StepEntered = 4,
    StepCompleted = 5,
    StepFailed = 6,
    TransitionEvaluated = 7,
    TaskAssigned = 8,
    TaskClaimed = 9,
    TaskApproved = 10,
    TaskRejected = 11,
    SlaBreached = 12,
    InstanceCompleted = 13,
    InstanceRejected = 14,
    InstanceCancelled = 15,
    InstanceFailed = 16,
    RevisionRequested = 17,
    RevisionSubmitted = 18,
    WorkflowResumed = 19,
    AttachmentAdded = 20,
    AttachmentRemoved = 21
}

public enum NotificationType
{
    HumanTaskAssigned = 0,
    WorkflowCompleted = 1,
    WorkflowRejected = 2,
    RevisionRequested = 3,
    SlaUpcomingWarning = 4,
    SlaBreachedTimeout = 5,
    WorkflowNotificationStep = 6
}

public enum NotificationDeliveryStatus
{
    Pending = 0,
    Sent = 1,
    Failed = 2
}

public enum AttachmentStatus
{
    Temporary = 0,
    Attached = 1,
    Superseded = 2,
    Deleted = 3
}
