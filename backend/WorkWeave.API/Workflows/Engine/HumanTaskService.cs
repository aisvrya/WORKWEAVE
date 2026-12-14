using System.Text.Json;
using WorkWeave.API.Domain.Constants;
using WorkWeave.API.Domain.Entities;
using WorkWeave.API.Domain.Enums;
using WorkWeave.API.Workflows.Models;
using WorkWeave.API.Workflows.Notifications;

namespace WorkWeave.API.Workflows.Engine;

public class HumanTaskService(
    IWorkflowExecutionStore store,
    IWorkflowEngineService engineService,
    ILogger<HumanTaskService> logger,
    IWorkflowNotificationService? notificationService = null) : IHumanTaskService
{
    public async Task<IReadOnlyList<HumanTaskDto>> GetAccessibleTasksAsync(
        Guid actorUserId,
        string actorRole,
        CancellationToken cancellationToken = default)
    {
        var actorRoleId = await store.GetUserRoleIdAsync(actorUserId, cancellationToken);
        return await store.GetAccessibleTasksAsync(actorUserId, actorRole, actorRoleId, cancellationToken);
    }

    public async Task<EngineServiceResult<HumanTaskDto>> ClaimTaskAsync(
        Guid taskId,
        Guid actorUserId,
        string actorRole,
        CancellationToken cancellationToken = default)
    {
        var actorRoleId = await store.GetUserRoleIdAsync(actorUserId, cancellationToken);
        EngineServiceResult<HumanTaskDto>? result = null;

        try
        {
            await store.ExecuteInTransactionAsync(async ct =>
        {
            var task = await store.GetTrackedHumanTaskForActionAsync(taskId, ct);
            if (task is null)
            {
                result = EngineServiceResult<HumanTaskDto>.Fail(
                    EngineFailureReason.NotFound,
                    "Human task not found.");
                return;
            }

            if (!HasRoleOrDirectAccess(task, actorUserId, actorRole, actorRoleId))
            {
                result = EngineServiceResult<HumanTaskDto>.Fail(
                    EngineFailureReason.Forbidden,
                    "You do not have permission to claim this task.");
                return;
            }

            if (task.Status != HumanTaskStatus.Pending)
            {
                result = EngineServiceResult<HumanTaskDto>.Fail(
                    EngineFailureReason.Conflict,
                    $"Task cannot be claimed because its current status is '{task.Status}'.");
                return;
            }

            var now = DateTimeOffset.UtcNow;
            task.Status = HumanTaskStatus.Claimed;
            task.AssignedToUserId = actorUserId;
            task.ClaimedAtUtc = now;
            task.WorkflowInstance.LastUpdatedAtUtc = now;

            store.AddEventLog(new WorkflowEventLog
            {
                Id = Guid.NewGuid(),
                WorkflowInstanceId = task.WorkflowInstanceId,
                WorkflowDefinitionId = task.WorkflowInstance.WorkflowDefinitionId,
                StepExecutionId = task.StepExecutionId,
                HumanTaskId = task.Id,
                ActorUserId = actorUserId,
                EventType = WorkflowEventType.TaskClaimed,
                StepKey = task.StepExecution.WorkflowStep.StepKey,
                Summary = $"Task '{task.Title}' claimed by user {actorUserId}.",
                OccurredAtUtc = now,
                RecordedAtUtc = DateTimeOffset.UtcNow
            });

            await store.SaveChangesAsync(ct);

                logger.LogInformation("Task {TaskId} claimed by user {ActorUserId}.", task.Id, actorUserId);
                result = EngineServiceResult<HumanTaskDto>.Success(MapToDto(task));
            }, cancellationToken);
        }
        catch (Exception ex) when (ConcurrencyConflictClassifier.IsWorkflowConcurrencyConflict(ex))
        {
            logger.LogWarning(ex, "Concurrent modification detected while claiming task {TaskId}.", taskId);
            return EngineServiceResult<HumanTaskDto>.Fail(
                EngineFailureReason.Conflict,
                "This task was modified concurrently. Refresh and retry.");
        }

        return result!;
    }

    public Task<EngineServiceResult<TaskActionResponseDto>> ApproveTaskAsync(
        Guid taskId,
        TaskDecisionRequest? request,
        Guid actorUserId,
        string actorRole,
        CancellationToken cancellationToken = default) =>
        CompleteDecisionAsync(taskId, isApproval: true, request, actorUserId, actorRole, cancellationToken);

    public Task<EngineServiceResult<TaskActionResponseDto>> RejectTaskAsync(
        Guid taskId,
        TaskDecisionRequest? request,
        Guid actorUserId,
        string actorRole,
        CancellationToken cancellationToken = default) =>
        CompleteDecisionAsync(taskId, isApproval: false, request, actorUserId, actorRole, cancellationToken);

    private async Task<EngineServiceResult<TaskActionResponseDto>> CompleteDecisionAsync(
        Guid taskId,
        bool isApproval,
        TaskDecisionRequest? request,
        Guid actorUserId,
        string actorRole,
        CancellationToken cancellationToken)
    {
        var actorRoleId = await store.GetUserRoleIdAsync(actorUserId, cancellationToken);
        EngineServiceResult<TaskActionResponseDto>? result = null;
        Guid? finalizedInstanceId = null;

        try
        {
            await store.ExecuteInTransactionAsync(async ct =>
        {
            var task = await store.GetTrackedHumanTaskForActionAsync(taskId, ct);
            if (task is null)
            {
                result = EngineServiceResult<TaskActionResponseDto>.Fail(
                    EngineFailureReason.NotFound,
                    "Human task not found.");
                return;
            }

            if (!HasRoleOrDirectAccess(task, actorUserId, actorRole, actorRoleId))
            {
                result = EngineServiceResult<TaskActionResponseDto>.Fail(
                    EngineFailureReason.Forbidden,
                    "You do not have permission to act on this task.");
                return;
            }

            if (task.Status is HumanTaskStatus.Approved or HumanTaskStatus.Rejected or HumanTaskStatus.Expired or HumanTaskStatus.Cancelled)
            {
                result = EngineServiceResult<TaskActionResponseDto>.Fail(
                    EngineFailureReason.Conflict,
                    $"Task has already been finalized with status '{task.Status}'.");
                return;
            }

            if (task.Status != HumanTaskStatus.Claimed)
            {
                result = EngineServiceResult<TaskActionResponseDto>.Fail(
                    EngineFailureReason.Conflict,
                    "Task must be claimed before a decision can be submitted.");
                return;
            }

            if (task.AssignedToUserId != actorUserId)
            {
                result = EngineServiceResult<TaskActionResponseDto>.Fail(
                    EngineFailureReason.Forbidden,
                    "Only the user who claimed this task can submit a decision.");
                return;
            }

            var step = task.StepExecution.WorkflowStep;
            if (!isApproval && !step.AllowRejection)
            {
                result = EngineServiceResult<TaskActionResponseDto>.Fail(
                    EngineFailureReason.ValidationError,
                    $"Rejection is not allowed for step '{step.StepKey}'.");
                return;
            }

            var now = DateTimeOffset.UtcNow;
            var comment = string.IsNullOrWhiteSpace(request?.Comment) ? null : request.Comment.Trim();

            task.Status = isApproval ? HumanTaskStatus.Approved : HumanTaskStatus.Rejected;
            task.CompletedByUserId = actorUserId;
            task.DecisionComment = comment;
            task.CompletedAtUtc = now;

            var stepExecution = task.StepExecution;
            stepExecution.Status = isApproval ? StepExecutionStatus.Approved : StepExecutionStatus.Rejected;
            stepExecution.ExecutedByUserId = actorUserId;
            stepExecution.CompletedAtUtc = now;
            stepExecution.DurationMs = Math.Max(0, (long)(now - stepExecution.StartedAtUtc).TotalMilliseconds);
            if (task.DueAtUtc.HasValue && now > task.DueAtUtc.Value)
            {
                stepExecution.IsSlaBreached = true;
            }

            stepExecution.OutputDataJson = JsonSerializer.Serialize(new
            {
                decision = isApproval ? "Approved" : "Rejected",
                comment,
                completedByUserId = actorUserId,
                completedAtUtc = now
            });

            var eventType = isApproval ? WorkflowEventType.TaskApproved : WorkflowEventType.TaskRejected;
            store.AddEventLog(new WorkflowEventLog
            {
                Id = Guid.NewGuid(),
                WorkflowInstanceId = task.WorkflowInstanceId,
                WorkflowDefinitionId = task.WorkflowInstance.WorkflowDefinitionId,
                StepExecutionId = stepExecution.Id,
                HumanTaskId = task.Id,
                ActorUserId = actorUserId,
                EventType = eventType,
                StepKey = step.StepKey,
                Summary = isApproval
                    ? $"Task '{task.Title}' approved."
                    : $"Task '{task.Title}' rejected.",
                DetailsJson = JsonSerializer.Serialize(new
                {
                    comment,
                    durationMs = stepExecution.DurationMs,
                    isSlaBreached = stepExecution.IsSlaBreached
                }),
                OccurredAtUtc = now,
                RecordedAtUtc = DateTimeOffset.UtcNow
            });

            var triggerType = isApproval
                ? TransitionTriggerType.OnApproved
                : TransitionTriggerType.OnRejected;

            engineService.ResumeAfterHumanStep(
                task.WorkflowInstance,
                task.WorkflowInstance.WorkflowVersion,
                step,
                stepExecution,
                triggerType,
                actorUserId,
                comment);

            await store.SaveChangesAsync(ct);
            finalizedInstanceId = task.WorkflowInstanceId;

            var nextStepKey = task.WorkflowInstance.CurrentStepId.HasValue
                ? task.WorkflowInstance.WorkflowVersion.Steps
                    .FirstOrDefault(s => s.Id == task.WorkflowInstance.CurrentStepId.Value)?.StepKey
                : null;

            logger.LogInformation(
                "Task {TaskId} {Decision} by user {ActorUserId}; instance {InstanceId} now {InstanceStatus}.",
                task.Id, isApproval ? "approved" : "rejected", actorUserId,
                task.WorkflowInstanceId, task.WorkflowInstance.Status);

                result = EngineServiceResult<TaskActionResponseDto>.Success(
                    new TaskActionResponseDto(
                        MapToDto(task),
                        task.WorkflowInstance.Status,
                        nextStepKey));
            }, cancellationToken);
        }
        catch (Exception ex) when (ConcurrencyConflictClassifier.IsWorkflowConcurrencyConflict(ex))
        {
            logger.LogWarning(ex, "Concurrent modification detected while finalizing task {TaskId}.", taskId);
            return EngineServiceResult<TaskActionResponseDto>.Fail(
                EngineFailureReason.Conflict,
                "This task or workflow instance was modified concurrently. Refresh and inspect the current task status.");
        }

        if (result?.Succeeded == true && finalizedInstanceId.HasValue && notificationService is not null)
        {
            await notificationService.TryEnqueuePostExecutionNotificationsAsync(finalizedInstanceId.Value, cancellationToken);
        }

        return result!;
    }

    private static bool HasRoleOrDirectAccess(
        HumanTask task,
        Guid actorUserId,
        string actorRole,
        Guid? actorRoleId)
    {
        if (string.Equals(actorRole, SystemRoles.Admin, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!string.Equals(actorRole, SystemRoles.Approver, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (task.AssignedToUserId.HasValue)
        {
            return task.AssignedToUserId.Value == actorUserId;
        }

        return task.AssignedRoleId.HasValue && actorRoleId.HasValue && task.AssignedRoleId.Value == actorRoleId.Value;
    }

    private static HumanTaskDto MapToDto(HumanTask task) => new(
        task.Id,
        task.WorkflowInstanceId,
        task.WorkflowInstance.WorkflowDefinition.Code,
        task.WorkflowInstance.WorkflowDefinition.Name,
        task.StepExecutionId,
        task.StepExecution.WorkflowStep.StepKey,
        task.StepExecution.WorkflowStep.Name,
        task.Title,
        task.Instructions,
        task.Status,
        task.AssignedRoleId,
        task.AssignedRole?.Name,
        task.AssignedToUserId,
        task.AssignedToUser?.Email,
        task.CompletedByUserId,
        task.DecisionComment,
        task.StepExecution.WorkflowStep.AllowRejection,
        task.StepExecution.IsSlaBreached,
        task.CreatedAtUtc,
        task.ClaimedAtUtc,
        task.DueAtUtc,
        task.CompletedAtUtc);
}
