using WorkWeave.API.Domain.Entities;
using WorkWeave.API.Domain.Enums;
using WorkWeave.API.Workflows.Models;

namespace WorkWeave.API.Workflows.Engine;

public enum EngineFailureReason
{
    None = 0,
    ValidationError = 1,
    NotFound = 2,
    Conflict = 3,
    Forbidden = 4
}

public sealed record EngineServiceResult<T>(
    bool Succeeded,
    T? Data = default,
    EngineFailureReason FailureReason = EngineFailureReason.None,
    string? ErrorMessage = null)
{
    public static EngineServiceResult<T> Success(T data) => new(true, data);

    public static EngineServiceResult<T> Fail(EngineFailureReason reason, string message) =>
        new(false, default, reason, message);
}

public interface IWorkflowEngineService
{
    Task<EngineServiceResult<WorkflowInstanceDetailDto>> StartWorkflowAsync(
        StartWorkflowInstanceRequest request,
        Guid actorUserId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<WorkflowInstanceSummaryDto>> GetInstancesAsync(
        Guid actorUserId,
        string actorRole,
        CancellationToken cancellationToken = default);

    Task<EngineServiceResult<WorkflowInstanceDetailDto>> GetInstanceByIdAsync(
        Guid instanceId,
        Guid actorUserId,
        string actorRole,
        CancellationToken cancellationToken = default);

    void ResumeAfterHumanStep(
        WorkflowInstance instance,
        WorkflowVersion version,
        WorkflowStep completedHumanStep,
        StepExecution completedStepExecution,
        TransitionTriggerType triggerType,
        Guid? actorUserId,
        string? outcomeComment = null);

    Task<EngineServiceResult<RevisionContextDto>> GetRevisionContextAsync(
        Guid instanceId,
        Guid actorUserId,
        CancellationToken cancellationToken = default);

    Task<EngineServiceResult<WorkflowInstanceDetailDto>> ReviseAndResubmitAsync(
        Guid instanceId,
        ReviseWorkflowInstanceRequest request,
        Guid actorUserId,
        CancellationToken cancellationToken = default);
}
