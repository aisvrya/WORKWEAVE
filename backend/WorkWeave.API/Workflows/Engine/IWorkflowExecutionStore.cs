using WorkWeave.API.Domain.Entities;
using WorkWeave.API.Workflows.Models;

namespace WorkWeave.API.Workflows.Engine;

public sealed record InstanceAccessRecord(
    WorkflowInstanceDetailDto Detail,
    IReadOnlyList<TaskAssignmentInfo> TaskAssignments
);

public sealed record TaskAssignmentInfo(
    Guid? AssignedRoleId,
    Guid? AssignedToUserId,
    Guid? CompletedByUserId
);

public interface IWorkflowExecutionStore
{
    Task<WorkflowDefinition?> GetActiveWorkflowWithPublishedVersionAsync(
        Guid workflowDefinitionId,
        CancellationToken cancellationToken = default);

    Task<Guid?> GetUserRoleIdAsync(Guid userId, CancellationToken cancellationToken = default);

    Task ExecuteInTransactionAsync(
        Func<CancellationToken, Task> action,
        CancellationToken cancellationToken = default);

    void AddInstance(WorkflowInstance instance);
    void AddStepExecution(StepExecution stepExecution);
    void AddHumanTask(HumanTask humanTask);
    void AddEventLog(WorkflowEventLog eventLog);
    Task SaveChangesAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<WorkflowInstanceSummaryDto>> GetAccessibleInstancesAsync(
        Guid actorUserId,
        string actorRole,
        Guid? actorRoleId,
        CancellationToken cancellationToken = default);

    Task<InstanceAccessRecord?> GetInstanceWithDetailsAsync(
        Guid instanceId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<HumanTaskDto>> GetAccessibleTasksAsync(
        Guid actorUserId,
        string actorRole,
        Guid? actorRoleId,
        CancellationToken cancellationToken = default);

    Task<HumanTask?> GetTrackedHumanTaskForActionAsync(
        Guid taskId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Guid>> GetOverdueTaskIdsAsync(
        DateTimeOffset asOfUtc,
        CancellationToken cancellationToken = default);

    Task<WorkflowInstance?> GetInstanceForRevisionReadAsync(
        Guid instanceId,
        CancellationToken cancellationToken = default);

    Task<WorkflowInstance?> GetTrackedInstanceForRevisionAsync(
        Guid instanceId,
        CancellationToken cancellationToken = default);
}
