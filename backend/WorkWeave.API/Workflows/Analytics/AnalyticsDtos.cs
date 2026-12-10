using WorkWeave.API.Domain.Enums;

namespace WorkWeave.API.Workflows.Analytics;

public record AnalyticsFilterRequest(
    Guid? WorkflowDefinitionId = null,
    DateTimeOffset? FromUtc = null,
    DateTimeOffset? ToUtc = null,
    WorkflowInstanceStatus? Status = null
);

public record WorkflowAnalyticsSummaryDto(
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
    double CompletionRatePercent,
    int SlaBreachCount,
    int SlaBreachedInstanceCount,
    double SlaBreachPercentage,
    int ReworkCount
);

public record WorkflowBreakdownDto(
    Guid WorkflowDefinitionId,
    string WorkflowCode,
    string WorkflowName,
    int TotalInstances,
    int CompletedCount,
    double CompletionRatePercent,
    int SlaBreachCount,
    int ReworkCount
);

public record StepBottleneckDto(
    int Rank,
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
    int ReworkCount
);

public record ExecutionPathDto(
    string Path,
    IReadOnlyList<string> Steps,
    int Frequency,
    double Percentage
);

public record AnalyticsOverviewDto(
    int AccessibleWorkflowCount,
    WorkflowAnalyticsSummaryDto Summary,
    IReadOnlyList<StepBottleneckDto> TopBottlenecks,
    IReadOnlyList<WorkflowBreakdownDto> WorkflowBreakdowns
);

public record WorkflowDetailAnalyticsDto(
    Guid WorkflowDefinitionId,
    string WorkflowCode,
    string WorkflowName,
    WorkflowAnalyticsSummaryDto Summary,
    IReadOnlyList<StepBottleneckDto> StepMetrics,
    IReadOnlyList<ExecutionPathDto> FrequentPaths
);

public record WorkflowBottlenecksDto(
    Guid WorkflowDefinitionId,
    string WorkflowCode,
    string WorkflowName,
    IReadOnlyList<StepBottleneckDto> Bottlenecks
);

public record ProcessGraphNodeDto(
    string StepKey,
    string StepName,
    WorkflowStepType StepType,
    int ExecutionCount,
    double? AverageDurationMs,
    int SlaBreachCount,
    int ReworkCount
);

public record ProcessGraphEdgeDto(
    string SourceStepKey,
    string TargetStepKey,
    int Frequency,
    double PercentageOfTransitions,
    double? AverageSourceDurationMs
);

public record ProcessGraphDto(
    Guid WorkflowDefinitionId,
    string WorkflowCode,
    string WorkflowName,
    int TotalInstancesAnalyzed,
    IReadOnlyList<ProcessGraphNodeDto> Nodes,
    IReadOnlyList<ProcessGraphEdgeDto> Edges
);

public record StepReworkDto(
    string StepKey,
    string StepName,
    int TotalExecutions,
    int ReworkCount,
    int MaxAttemptNumber,
    double ReworkRatePercent
);

public record WorkflowReworkReportDto(
    Guid WorkflowDefinitionId,
    string WorkflowCode,
    string WorkflowName,
    int TotalInstances,
    int InstancesWithReworkCount,
    double ReworkRatePercent,
    int TotalReworkExecutions,
    IReadOnlyList<StepReworkDto> Steps
);
