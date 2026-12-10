using WorkWeave.API.Workflows.Models;

namespace WorkWeave.API.Workflows.Services;

public enum WorkflowFailureReason
{
    None = 0,
    ValidationError = 1,
    NotFound = 2,
    Conflict = 3
}

public sealed record WorkflowServiceResult<T>(
    bool Succeeded,
    T? Data = default,
    WorkflowFailureReason FailureReason = WorkflowFailureReason.None,
    string? ErrorMessage = null,
    IReadOnlyList<string>? Errors = null)
{
    public static WorkflowServiceResult<T> Success(T data) => new(true, data);

    public static WorkflowServiceResult<T> Fail(
        WorkflowFailureReason reason,
        string message,
        IReadOnlyList<string>? errors = null) =>
        new(false, default, reason, message, errors);
}

public interface IWorkflowDefinitionService
{
    Task<IReadOnlyList<WorkflowDefinitionSummaryDto>> GetWorkflowsAsync(
        bool includeAllVersions,
        CancellationToken cancellationToken = default);

    Task<WorkflowDefinitionDetailDto?> GetWorkflowByIdAsync(
        Guid workflowId,
        bool includeAllVersions,
        CancellationToken cancellationToken = default);

    Task<WorkflowServiceResult<WorkflowDefinitionDetailDto>> CreateWorkflowAsync(
        CreateWorkflowRequest request,
        Guid actorUserId,
        CancellationToken cancellationToken = default);

    Task<WorkflowServiceResult<WorkflowVersionDetailDto>> CreateDraftVersionAsync(
        Guid workflowId,
        CreateWorkflowVersionRequest request,
        Guid actorUserId,
        CancellationToken cancellationToken = default);

    Task<WorkflowServiceResult<WorkflowVersionDetailDto>> UpdateDraftVersionAsync(
        Guid workflowId,
        Guid versionId,
        CreateWorkflowVersionRequest request,
        Guid actorUserId,
        CancellationToken cancellationToken = default);

    Task<WorkflowServiceResult<WorkflowVersionDetailDto>> PublishVersionAsync(
        Guid workflowId,
        Guid versionId,
        Guid actorUserId,
        CancellationToken cancellationToken = default);
}
