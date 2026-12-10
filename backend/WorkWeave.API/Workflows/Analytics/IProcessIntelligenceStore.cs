using WorkWeave.API.Domain.Enums;

namespace WorkWeave.API.Workflows.Analytics;

public sealed record WorkflowAccessInfo(
    Guid Id,
    string Code,
    string Name,
    bool IsActive,
    bool HasPublishedVersion
);

public sealed record InstanceAggregateStats(
    int TotalInstances,
    int PendingCount,
    int RunningCount,
    int WaitingForApprovalCount,
    int WaitingForRevisionCount,
    int CompletedCount,
    int RejectedCount,
    int FailedCount,
    int CancelledCount,
    double? AverageCompletionTimeMs,
    int SlaBreachedInstanceCount,
    int InstancesWithReworkCount
);

public sealed record StepAggregateRow(
    Guid? WorkflowDefinitionId,
    string? WorkflowCode,
    string StepKey,
    string StepName,
    WorkflowStepType StepType,
    int ExecutionCount,
    int CompletedCount,
    double? AverageDurationMs,
    long? MinDurationMs,
    long? MaxDurationMs,
    int SlaBreachCount,
    int ReworkCount,
    int MaxAttemptNumber
);

public sealed record DfgEdgeAggregateRow(
    string SourceStepKey,
    string TargetStepKey,
    int Frequency,
    double? AverageSourceDurationMs
);

public sealed record StepSequenceRow(
    Guid WorkflowInstanceId,
    Guid StepExecutionId,
    string StepKey,
    int AttemptNumber,
    Guid? TakenTransitionId,
    Guid WorkflowStepId,
    Guid? TargetStepId,
    DateTimeOffset StartedAtUtc
);

public interface IProcessIntelligenceStore
{
    Task<Guid?> GetUserRoleIdAsync(Guid userId, CancellationToken cancellationToken = default);

    Task<WorkflowAccessInfo?> GetWorkflowAccessInfoAsync(
        Guid workflowDefinitionId,
        CancellationToken cancellationToken = default);

    Task<bool> HasAnyAccessibleInstancesForWorkflowAsync(
        Guid workflowDefinitionId,
        Guid actorUserId,
        string actorRole,
        Guid? actorRoleId,
        CancellationToken cancellationToken = default);

    Task<int> GetAccessibleWorkflowCountAsync(
        Guid actorUserId,
        string actorRole,
        Guid? actorRoleId,
        CancellationToken cancellationToken = default);

    Task<InstanceAggregateStats> GetInstanceAggregateStatsAsync(
        AnalyticsFilterRequest filter,
        Guid actorUserId,
        string actorRole,
        Guid? actorRoleId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<WorkflowBreakdownDto>> GetWorkflowBreakdownsAsync(
        AnalyticsFilterRequest filter,
        Guid actorUserId,
        string actorRole,
        Guid? actorRoleId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<StepAggregateRow>> GetStepAggregatesAsync(
        AnalyticsFilterRequest filter,
        Guid actorUserId,
        string actorRole,
        Guid? actorRoleId,
        bool groupByWorkflow,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DfgEdgeAggregateRow>> GetDfgEdgesAsync(
        AnalyticsFilterRequest filter,
        Guid actorUserId,
        string actorRole,
        Guid? actorRoleId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<StepSequenceRow>> GetBoundedStepSequencesForPathsAsync(
        AnalyticsFilterRequest filter,
        Guid actorUserId,
        string actorRole,
        Guid? actorRoleId,
        int maxInstances,
        CancellationToken cancellationToken = default);
}
