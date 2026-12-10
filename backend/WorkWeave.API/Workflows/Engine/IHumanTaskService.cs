using WorkWeave.API.Workflows.Models;

namespace WorkWeave.API.Workflows.Engine;

public interface IHumanTaskService
{
    Task<IReadOnlyList<HumanTaskDto>> GetAccessibleTasksAsync(
        Guid actorUserId,
        string actorRole,
        CancellationToken cancellationToken = default);

    Task<EngineServiceResult<HumanTaskDto>> ClaimTaskAsync(
        Guid taskId,
        Guid actorUserId,
        string actorRole,
        CancellationToken cancellationToken = default);

    Task<EngineServiceResult<TaskActionResponseDto>> ApproveTaskAsync(
        Guid taskId,
        TaskDecisionRequest? request,
        Guid actorUserId,
        string actorRole,
        CancellationToken cancellationToken = default);

    Task<EngineServiceResult<TaskActionResponseDto>> RejectTaskAsync(
        Guid taskId,
        TaskDecisionRequest? request,
        Guid actorUserId,
        string actorRole,
        CancellationToken cancellationToken = default);
}
