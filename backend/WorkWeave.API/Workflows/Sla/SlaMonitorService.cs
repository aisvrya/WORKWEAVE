using System.Text.Json;
using WorkWeave.API.Domain.Entities;
using WorkWeave.API.Domain.Enums;
using WorkWeave.API.Workflows.Engine;
using WorkWeave.API.Workflows.Notifications;

namespace WorkWeave.API.Workflows.Sla;

public class SlaMonitorService(
    IWorkflowExecutionStore store,
    ITransitionResolver transitionResolver,
    IWorkflowEngineService engineService,
    ILogger<SlaMonitorService> logger,
    IWorkflowNotificationService? notificationService = null) : ISlaMonitorService
{
    public async Task<int> ProcessOverdueTasksAsync(
        DateTimeOffset? asOfUtc = null,
        CancellationToken cancellationToken = default)
    {
        var now = asOfUtc ?? DateTimeOffset.UtcNow;
        if (notificationService is not null)
        {
            await notificationService.EnqueueUpcomingSlaWarningsAsync(now, cancellationToken);
        }

        var overdueTaskIds = await store.GetOverdueTaskIdsAsync(now, cancellationToken);
        var processedCount = 0;

        foreach (var taskId in overdueTaskIds)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            try
            {
                var processed = await ProcessSingleTaskAsync(taskId, now, cancellationToken);
                if (processed)
                {
                    processedCount++;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Error processing SLA breach for task {TaskId}.", taskId);
            }
        }

        return processedCount;
    }

    private async Task<bool> ProcessSingleTaskAsync(
        Guid taskId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var processed = false;
        Guid? processedInstanceId = null;
        var timedOut = false;

        try
        {
            await store.ExecuteInTransactionAsync(async ct =>
        {
            var task = await store.GetTrackedHumanTaskForActionAsync(taskId, ct);
            if (task is null)
            {
                return;
            }

            if ((task.Status != HumanTaskStatus.Pending && task.Status != HumanTaskStatus.Claimed)
                || task.StepExecution.IsSlaBreached
                || !task.DueAtUtc.HasValue
                || task.DueAtUtc.Value > now
                || task.WorkflowInstance.Status != WorkflowInstanceStatus.WaitingForApproval)
            {
                return;
            }

            var stepExecution = task.StepExecution;
            var step = stepExecution.WorkflowStep;
            var instance = task.WorkflowInstance;

            var timeoutTransition = transitionResolver.ResolveTriggeredTransition(
                step.OutgoingTransitions,
                TransitionTriggerType.OnTimeout,
                instance.InputPayloadJson,
                instance.ContextDataJson);

            stepExecution.IsSlaBreached = true;
            instance.LastUpdatedAtUtc = now;

            store.AddEventLog(new WorkflowEventLog
            {
                Id = Guid.NewGuid(),
                WorkflowInstanceId = instance.Id,
                WorkflowDefinitionId = instance.WorkflowDefinitionId,
                StepExecutionId = stepExecution.Id,
                HumanTaskId = task.Id,
                ActorUserId = null,
                EventType = WorkflowEventType.SlaBreached,
                StepKey = step.StepKey,
                Summary = timeoutTransition is not null
                    ? $"SLA breached for task '{task.Title}'; executing OnTimeout transition."
                    : $"SLA breached for task '{task.Title}'.",
                DetailsJson = JsonSerializer.Serialize(new
                {
                    dueAtUtc = task.DueAtUtc,
                    breachedAtUtc = now,
                    hasTimeoutTransition = timeoutTransition is not null
                }),
                OccurredAtUtc = now,
                RecordedAtUtc = DateTimeOffset.UtcNow
            });

            if (timeoutTransition is not null)
            {
                timedOut = true;
                task.Status = HumanTaskStatus.Expired;
                task.CompletedAtUtc = now;
                task.DecisionComment = "Task expired due to SLA timeout.";

                stepExecution.Status = StepExecutionStatus.TimedOut;
                stepExecution.CompletedAtUtc = now;
                stepExecution.DurationMs = Math.Max(0, (long)(now - stepExecution.StartedAtUtc).TotalMilliseconds);
                stepExecution.OutputDataJson = JsonSerializer.Serialize(new
                {
                    outcome = "TimedOut",
                    dueAtUtc = task.DueAtUtc,
                    expiredAtUtc = now
                });

                engineService.ResumeAfterHumanStep(
                    instance,
                    instance.WorkflowVersion,
                    step,
                    stepExecution,
                    TransitionTriggerType.OnTimeout,
                    actorUserId: null,
                    outcomeComment: "SLA timeout exceeded.");
            }

            await store.SaveChangesAsync(ct);
            processedInstanceId = instance.Id;
            processed = true;

                logger.LogWarning(
                    "SLA breached for task {TaskId} (instance {InstanceId}, step '{StepKey}'). OnTimeoutExecuted={HasTimeout}.",
                    task.Id, instance.Id, step.StepKey, timeoutTransition is not null);
            }, cancellationToken);
        }
        catch (Exception ex) when (ConcurrencyConflictClassifier.IsWorkflowConcurrencyConflict(ex))
        {
            logger.LogInformation(ex, "SLA processing skipped for task {TaskId} because it was updated concurrently.", taskId);
            return false;
        }

        if (processed && notificationService is not null)
        {
            await notificationService.TryEnqueueSlaBreachedAsync(taskId, timedOut, cancellationToken);
            if (timedOut && processedInstanceId.HasValue)
            {
                await notificationService.TryEnqueuePostExecutionNotificationsAsync(processedInstanceId.Value, cancellationToken);
            }
        }

        return processed;
    }
}
