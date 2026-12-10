using WorkWeave.API.Workflows.Engine;

namespace WorkWeave.API.Workflows.Analytics;

public interface IProcessIntelligenceService
{
    Task<EngineServiceResult<AnalyticsOverviewDto>> GetOverviewAsync(
        AnalyticsFilterRequest filter,
        Guid actorUserId,
        string actorRole,
        CancellationToken cancellationToken = default);

    Task<EngineServiceResult<WorkflowDetailAnalyticsDto>> GetWorkflowAnalyticsAsync(
        Guid workflowId,
        AnalyticsFilterRequest filter,
        Guid actorUserId,
        string actorRole,
        CancellationToken cancellationToken = default);

    Task<EngineServiceResult<WorkflowBottlenecksDto>> GetWorkflowBottlenecksAsync(
        Guid workflowId,
        AnalyticsFilterRequest filter,
        Guid actorUserId,
        string actorRole,
        CancellationToken cancellationToken = default);

    Task<EngineServiceResult<ProcessGraphDto>> GetWorkflowProcessGraphAsync(
        Guid workflowId,
        AnalyticsFilterRequest filter,
        Guid actorUserId,
        string actorRole,
        CancellationToken cancellationToken = default);

    Task<EngineServiceResult<WorkflowReworkReportDto>> GetWorkflowReworkAsync(
        Guid workflowId,
        AnalyticsFilterRequest filter,
        Guid actorUserId,
        string actorRole,
        CancellationToken cancellationToken = default);
}
