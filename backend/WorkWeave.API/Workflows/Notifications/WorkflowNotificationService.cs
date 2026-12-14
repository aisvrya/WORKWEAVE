using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using WorkWeave.API.Data;
using WorkWeave.API.Domain.Entities;
using WorkWeave.API.Domain.Enums;

namespace WorkWeave.API.Workflows.Notifications;

public sealed record NotificationOutboxDto(
    Guid Id,
    string EventKey,
    NotificationType NotificationType,
    Guid? WorkflowInstanceId,
    Guid? HumanTaskId,
    string RecipientEmail,
    string Subject,
    NotificationDeliveryStatus Status,
    int RetryCount,
    DateTimeOffset NextAttemptAtUtc,
    DateTimeOffset? SentAtUtc,
    string? LastError,
    DateTimeOffset CreatedAtUtc
);

public interface IWorkflowNotificationService
{
    Task TryEnqueueTaskAssignedAsync(Guid taskId, CancellationToken cancellationToken = default);
    Task TryEnqueueInstanceCompletedAsync(Guid instanceId, CancellationToken cancellationToken = default);
    Task TryEnqueueInstanceRejectedAsync(Guid instanceId, string? reason, CancellationToken cancellationToken = default);
    Task TryEnqueueRevisionRequestedAsync(Guid instanceId, Guid stepExecutionId, string? stepName, string? notes, CancellationToken cancellationToken = default);
    Task TryEnqueueWorkflowNotificationStepAsync(Guid instanceId, Guid stepExecutionId, string stepName, string? stepDescription, string? configurationJson, CancellationToken cancellationToken = default);
    Task TryEnqueueSlaBreachedAsync(Guid taskId, bool timedOut, CancellationToken cancellationToken = default);
    Task<int> EnqueueUpcomingSlaWarningsAsync(DateTimeOffset asOfUtc, CancellationToken cancellationToken = default);
    Task TryEnqueuePostExecutionNotificationsAsync(Guid instanceId, CancellationToken cancellationToken = default);
    Task<int> ReconcileRecentMissedNotificationsAsync(TimeSpan lookback, DateTimeOffset? asOfUtc = null, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<NotificationOutboxDto>> GetOutboxAsync(int limit = 100, CancellationToken cancellationToken = default);
}

public sealed class WorkflowNotificationService(
    WorkWeaveDbContext dbContext,
    IEmailTemplateRenderer renderer,
    IOptions<NotificationOptions> options,
    ILogger<WorkflowNotificationService> logger) : IWorkflowNotificationService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    public async Task TryEnqueueTaskAssignedAsync(Guid taskId, CancellationToken cancellationToken = default)
    {
        await SafeRunAsync(async ct =>
        {
            var taskInfo = await dbContext.HumanTasks
                .AsNoTracking()
                .Where(t => t.Id == taskId)
                .Select(t => new
                {
                    t.Id,
                    t.Title,
                    t.DueAtUtc,
                    t.AssignedToUserId,
                    t.AssignedRoleId,
                    InstanceId = t.WorkflowInstance.Id,
                    t.WorkflowInstance.CorrelationKey,
                    WorkflowName = t.WorkflowInstance.WorkflowDefinition.Name,
                    WorkflowCode = t.WorkflowInstance.WorkflowDefinition.Code
                })
                .FirstOrDefaultAsync(ct);

            if (taskInfo is null) return;

            var recipients = await ResolveTaskRecipientsAsync(taskInfo.AssignedToUserId, taskInfo.AssignedRoleId, ct);
            foreach (var recipient in recipients)
            {
                var eventKey = $"task-assigned:{taskInfo.Id}:{recipient.Id}";
                var (subject, html, text) = renderer.Render(
                    $"Approval Required: {taskInfo.WorkflowName} ({taskInfo.Title})",
                    new EmailTemplateContext(
                        "Approval Task Assigned",
                        $"Action Needed: {taskInfo.Title}",
                        "A workflow step requires your review and decision in WORKWEAVE.",
                        taskInfo.WorkflowName,
                        taskInfo.WorkflowCode,
                        taskInfo.CorrelationKey,
                        taskInfo.Title,
                        "Pending Approval",
                        taskInfo.DueAtUtc,
                        null));

                await EnqueueUniqueAsync(
                    eventKey, NotificationType.HumanTaskAssigned, taskInfo.InstanceId, taskInfo.Id,
                    recipient.Id, recipient.Email, subject, html, text, ct);
            }
        }, "task assigned", taskId, cancellationToken);
    }

    public async Task TryEnqueueInstanceCompletedAsync(Guid instanceId, CancellationToken cancellationToken = default)
    {
        await SafeRunAsync(async ct =>
        {
            var info = await LoadInstanceRecipientAsync(instanceId, ct);
            if (info is null) return;

            var (subject, html, text) = renderer.Render(
                $"Request Completed: {info.WorkflowName}",
                new EmailTemplateContext(
                    "Workflow Completed",
                    "Your workflow request has been completed",
                    "Your submitted workflow request completed all required steps.",
                    info.WorkflowName,
                    info.WorkflowCode,
                    info.CorrelationKey,
                    info.CurrentStepName,
                    "Completed",
                    info.DueAtUtc,
                    info.OutcomeReason));

            await EnqueueUniqueAsync(
                $"instance-completed:{info.InstanceId}",
                NotificationType.WorkflowCompleted,
                info.InstanceId, null,
                info.StartedByUserId, info.StarterEmail, subject, html, text, ct);
        }, "instance completed", instanceId, cancellationToken);
    }

    public async Task TryEnqueueInstanceRejectedAsync(Guid instanceId, string? reason, CancellationToken cancellationToken = default)
    {
        await SafeRunAsync(async ct =>
        {
            var info = await LoadInstanceRecipientAsync(instanceId, ct);
            if (info is null) return;

            var summary = string.IsNullOrWhiteSpace(reason) ? info.OutcomeReason : reason.Trim();
            var (subject, html, text) = renderer.Render(
                $"Request Rejected: {info.WorkflowName}",
                new EmailTemplateContext(
                    "Workflow Rejected",
                    "Your workflow request was rejected",
                    "An approver rejected your submitted workflow request.",
                    info.WorkflowName,
                    info.WorkflowCode,
                    info.CorrelationKey,
                    info.CurrentStepName,
                    "Rejected",
                    info.DueAtUtc,
                    summary));

            await EnqueueUniqueAsync(
                $"instance-rejected:{info.InstanceId}",
                NotificationType.WorkflowRejected,
                info.InstanceId, null,
                info.StartedByUserId, info.StarterEmail, subject, html, text, ct);
        }, "instance rejected", instanceId, cancellationToken);
    }

    public async Task TryEnqueueRevisionRequestedAsync(
        Guid instanceId,
        Guid stepExecutionId,
        string? stepName,
        string? notes,
        CancellationToken cancellationToken = default)
    {
        await SafeRunAsync(async ct =>
        {
            var info = await LoadInstanceRecipientAsync(instanceId, ct);
            if (info is null) return;

            var summary = string.IsNullOrWhiteSpace(notes) ? info.OutcomeReason : notes.Trim();
            var (subject, html, text) = renderer.Render(
                $"Revision Requested: {info.WorkflowName}",
                new EmailTemplateContext(
                    "Employee Revision Needed",
                    "Please revise and resubmit your request",
                    "Your request was returned for updates. Review the comments, update your fields or attachments, and resubmit.",
                    info.WorkflowName,
                    info.WorkflowCode,
                    info.CorrelationKey,
                    stepName ?? info.CurrentStepName,
                    "Waiting For Revision",
                    info.DueAtUtc,
                    summary));

            await EnqueueUniqueAsync(
                $"revision-requested:{info.InstanceId}:{stepExecutionId}",
                NotificationType.RevisionRequested,
                info.InstanceId, null,
                info.StartedByUserId, info.StarterEmail, subject, html, text, ct);
        }, "revision requested", instanceId, cancellationToken);
    }

    public async Task TryEnqueueWorkflowNotificationStepAsync(
        Guid instanceId,
        Guid stepExecutionId,
        string stepName,
        string? stepDescription,
        string? configurationJson,
        CancellationToken cancellationToken = default)
    {
        await SafeRunAsync(async ct =>
        {
            var info = await LoadInstanceRecipientAsync(instanceId, ct);
            if (info is null) return;

            var recipients = await ResolveNotificationStepRecipientsAsync(
                info.StartedByUserId, info.StarterEmail, configurationJson, ct);

            var customMessage = ExtractStepMessage(configurationJson) ?? stepDescription ?? "A workflow notification step was executed.";
            foreach (var (userId, email) in recipients)
            {
                var (subject, html, text) = renderer.Render(
                    $"Workflow Notice: {info.WorkflowName} ({stepName})",
                    new EmailTemplateContext(
                        "Workflow Notification Step",
                        stepName,
                        customMessage,
                        info.WorkflowName,
                        info.WorkflowCode,
                        info.CorrelationKey,
                        stepName,
                        info.Status.ToString(),
                        info.DueAtUtc,
                        null));

                await EnqueueUniqueAsync(
                    $"wf-notify-step:{info.InstanceId}:{stepExecutionId}:{email.ToLowerInvariant()}",
                    NotificationType.WorkflowNotificationStep,
                    info.InstanceId, null,
                    userId, email, subject, html, text, ct);
            }
        }, "workflow notification step", instanceId, cancellationToken);
    }

    public async Task TryEnqueueSlaBreachedAsync(Guid taskId, bool timedOut, CancellationToken cancellationToken = default)
    {
        await SafeRunAsync(async ct =>
        {
            var taskInfo = await dbContext.HumanTasks
                .AsNoTracking()
                .Where(t => t.Id == taskId)
                .Select(t => new
                {
                    t.Id,
                    t.Title,
                    t.DueAtUtc,
                    t.AssignedToUserId,
                    t.AssignedRoleId,
                    InstanceId = t.WorkflowInstance.Id,
                    t.WorkflowInstance.CorrelationKey,
                    t.WorkflowInstance.StartedByUserId,
                    StarterEmail = t.WorkflowInstance.StartedByUser.Email,
                    StarterActive = t.WorkflowInstance.StartedByUser.IsActive,
                    WorkflowName = t.WorkflowInstance.WorkflowDefinition.Name,
                    WorkflowCode = t.WorkflowInstance.WorkflowDefinition.Code
                })
                .FirstOrDefaultAsync(ct);

            if (taskInfo is null) return;

            var recipients = (await ResolveTaskRecipientsAsync(taskInfo.AssignedToUserId, taskInfo.AssignedRoleId, ct))
                .Select(u => (Id: (Guid?)u.Id, u.Email))
                .ToList();

            if (taskInfo.StarterActive && !string.IsNullOrWhiteSpace(taskInfo.StarterEmail) &&
                recipients.All(r => !string.Equals(r.Email, taskInfo.StarterEmail, StringComparison.OrdinalIgnoreCase)))
            {
                recipients.Add((taskInfo.StartedByUserId, taskInfo.StarterEmail));
            }

            var statusText = timedOut ? "SLA Timed Out" : "SLA Breached";
            var lead = timedOut
                ? "A human approval task exceeded its SLA deadline and triggered the workflow timeout path."
                : "A human approval task has exceeded its configured SLA deadline.";

            foreach (var (uid, email) in recipients)
            {
                var (subject, html, text) = renderer.Render(
                    $"SLA Alert ({statusText}): {taskInfo.WorkflowName}",
                    new EmailTemplateContext(
                        statusText,
                        $"{statusText}: {taskInfo.Title}",
                        lead,
                        taskInfo.WorkflowName,
                        taskInfo.WorkflowCode,
                        taskInfo.CorrelationKey,
                        taskInfo.Title,
                        statusText,
                        taskInfo.DueAtUtc,
                        null));

                await EnqueueUniqueAsync(
                    $"sla-breached:{taskInfo.Id}:{email.ToLowerInvariant()}",
                    NotificationType.SlaBreachedTimeout,
                    taskInfo.InstanceId, taskInfo.Id,
                    uid, email, subject, html, text, ct);
            }
        }, "sla breached", taskId, cancellationToken);
    }

    public async Task<int> EnqueueUpcomingSlaWarningsAsync(DateTimeOffset asOfUtc, CancellationToken cancellationToken = default)
    {
        var warningMinutes = options.Value.UpcomingSlaWarningMinutes > 0
            ? options.Value.UpcomingSlaWarningMinutes
            : 60;
        var horizonUtc = asOfUtc.AddMinutes(warningMinutes);
        var count = 0;

        try
        {
            var dueSoonTasks = await dbContext.HumanTasks
                .AsNoTracking()
                .Where(t =>
                    (t.Status == HumanTaskStatus.Pending || t.Status == HumanTaskStatus.Claimed)
                    && t.DueAtUtc != null
                    && t.DueAtUtc > asOfUtc
                    && t.DueAtUtc <= horizonUtc
                    && t.WorkflowInstance.Status == WorkflowInstanceStatus.WaitingForApproval)
                .Select(t => new
                {
                    t.Id,
                    t.Title,
                    t.DueAtUtc,
                    t.AssignedToUserId,
                    t.AssignedRoleId,
                    InstanceId = t.WorkflowInstanceId,
                    t.WorkflowInstance.CorrelationKey,
                    WorkflowName = t.WorkflowInstance.WorkflowDefinition.Name,
                    WorkflowCode = t.WorkflowInstance.WorkflowDefinition.Code
                })
                .ToListAsync(cancellationToken);

            foreach (var task in dueSoonTasks)
            {
                var recipients = await ResolveTaskRecipientsAsync(task.AssignedToUserId, task.AssignedRoleId, cancellationToken);
                foreach (var recipient in recipients)
                {
                    var inserted = await EnqueueUniqueAsync(
                        $"sla-upcoming:{task.Id}:{recipient.Id}",
                        NotificationType.SlaUpcomingWarning,
                        task.InstanceId, task.Id,
                        recipient.Id,
                        recipient.Email,
                        RenderUpcoming(task.WorkflowName, task.WorkflowCode, task.CorrelationKey, task.Title, task.DueAtUtc, warningMinutes),
                        cancellationToken);

                    if (inserted) count++;
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Failed checking upcoming SLA warning notifications.");
        }

        return count;
    }

    public async Task TryEnqueuePostExecutionNotificationsAsync(
        Guid instanceId,
        CancellationToken cancellationToken = default)
    {
        await SafeRunAsync(async ct =>
        {
            var state = await dbContext.WorkflowInstances
                .AsNoTracking()
                .Where(i => i.Id == instanceId)
                .Select(i => new
                {
                    i.Id,
                    i.Status,
                    i.OutcomeReason
                })
                .FirstOrDefaultAsync(ct);

            if (state is null) return;

            var notificationSteps = await dbContext.StepExecutions
                .AsNoTracking()
                .Where(se => se.WorkflowInstanceId == instanceId
                             && se.Status == StepExecutionStatus.Completed
                             && se.WorkflowStep.StepType == WorkflowStepType.Notification)
                .Select(se => new
                {
                    se.Id,
                    se.WorkflowStep.Name,
                    se.WorkflowStep.Description,
                    se.WorkflowStep.ConfigurationJson
                })
                .ToListAsync(ct);

            foreach (var ns in notificationSteps)
            {
                await TryEnqueueWorkflowNotificationStepAsync(
                    instanceId, ns.Id, ns.Name, ns.Description, ns.ConfigurationJson, ct);
            }

            switch (state.Status)
            {
                case WorkflowInstanceStatus.Completed:
                    await TryEnqueueInstanceCompletedAsync(instanceId, ct);
                    break;
                case WorkflowInstanceStatus.Rejected:
                    await TryEnqueueInstanceRejectedAsync(instanceId, state.OutcomeReason, ct);
                    break;
                case WorkflowInstanceStatus.WaitingForRevision:
                    var revStep = await dbContext.StepExecutions
                        .AsNoTracking()
                        .Where(se => se.WorkflowInstanceId == instanceId && se.Status == StepExecutionStatus.WaitingForRevision)
                        .OrderByDescending(se => se.AttemptNumber)
                        .Select(se => new { se.Id, se.WorkflowStep.Name })
                        .FirstOrDefaultAsync(ct);
                    if (revStep is not null)
                    {
                        await TryEnqueueRevisionRequestedAsync(instanceId, revStep.Id, revStep.Name, state.OutcomeReason, ct);
                    }
                    break;
                case WorkflowInstanceStatus.WaitingForApproval:
                    var pendingTaskIds = await dbContext.HumanTasks
                        .AsNoTracking()
                        .Where(t => t.WorkflowInstanceId == instanceId && t.Status == HumanTaskStatus.Pending)
                        .Select(t => t.Id)
                        .ToListAsync(ct);
                    foreach (var taskId in pendingTaskIds)
                    {
                        await TryEnqueueTaskAssignedAsync(taskId, ct);
                    }
                    break;
            }
        }, "post-execution", instanceId, cancellationToken);
    }

    public async Task<int> ReconcileRecentMissedNotificationsAsync(
        TimeSpan lookback,
        DateTimeOffset? asOfUtc = null,
        CancellationToken cancellationToken = default)
    {
        if (!options.Value.Enabled)
        {
            return 0;
        }

        var now = asOfUtc ?? DateTimeOffset.UtcNow;
        var cutoff = now - (lookback > TimeSpan.Zero ? lookback : TimeSpan.FromMinutes(15));
        var beforeCount = await dbContext.NotificationOutboxMessages.CountAsync(cancellationToken);

        try
        {
            var candidateInstanceIds = await dbContext.WorkflowInstances
                .AsNoTracking()
                .Where(i => i.LastUpdatedAtUtc >= cutoff
                            && ((i.Status == WorkflowInstanceStatus.Completed
                                 && !dbContext.NotificationOutboxMessages.Any(m =>
                                     m.WorkflowInstanceId == i.Id && m.NotificationType == NotificationType.WorkflowCompleted))
                                || (i.Status == WorkflowInstanceStatus.Rejected
                                    && !dbContext.NotificationOutboxMessages.Any(m =>
                                        m.WorkflowInstanceId == i.Id && m.NotificationType == NotificationType.WorkflowRejected))
                                || (i.Status == WorkflowInstanceStatus.WaitingForApproval
                                    && i.HumanTasks.Any(t =>
                                        t.Status == HumanTaskStatus.Pending
                                        && !dbContext.NotificationOutboxMessages.Any(m =>
                                            m.HumanTaskId == t.Id && m.NotificationType == NotificationType.HumanTaskAssigned)))
                                || (i.Status == WorkflowInstanceStatus.WaitingForRevision
                                    && !dbContext.NotificationOutboxMessages.Any(m =>
                                        m.WorkflowInstanceId == i.Id && m.NotificationType == NotificationType.RevisionRequested))))
                .OrderByDescending(i => i.LastUpdatedAtUtc)
                .Take(25)
                .Select(i => i.Id)
                .ToListAsync(cancellationToken);

            foreach (var instanceId in candidateInstanceIds)
            {
                await TryEnqueuePostExecutionNotificationsAsync(instanceId, cancellationToken);
            }

            var missedBreachedTasks = await dbContext.HumanTasks
                .AsNoTracking()
                .Where(t => (t.StepExecution.IsSlaBreached || t.Status == HumanTaskStatus.Expired)
                            && t.WorkflowInstance.LastUpdatedAtUtc >= cutoff
                            && !dbContext.NotificationOutboxMessages.Any(m =>
                                m.HumanTaskId == t.Id && m.NotificationType == NotificationType.SlaBreachedTimeout))
                .OrderByDescending(t => t.DueAtUtc)
                .Take(25)
                .Select(t => new { t.Id, TimedOut = t.Status == HumanTaskStatus.Expired })
                .ToListAsync(cancellationToken);

            foreach (var breached in missedBreachedTasks)
            {
                await TryEnqueueSlaBreachedAsync(breached.Id, breached.TimedOut, cancellationToken);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Failed during notification outbox reconciliation sweep.");
        }

        var afterCount = await dbContext.NotificationOutboxMessages.CountAsync(cancellationToken);
        return Math.Max(0, afterCount - beforeCount);
    }

    public async Task<IReadOnlyList<NotificationOutboxDto>> GetOutboxAsync(
        int limit = 100,
        CancellationToken cancellationToken = default)
    {
        var bounded = Math.Clamp(limit, 1, 250);
        return await dbContext.NotificationOutboxMessages
            .AsNoTracking()
            .OrderByDescending(m => m.CreatedAtUtc)
            .Take(bounded)
            .Select(m => new NotificationOutboxDto(
                m.Id,
                m.EventKey,
                m.NotificationType,
                m.WorkflowInstanceId,
                m.HumanTaskId,
                m.RecipientEmail,
                m.Subject,
                m.Status,
                m.RetryCount,
                m.NextAttemptAtUtc,
                m.SentAtUtc,
                m.LastError,
                m.CreatedAtUtc))
            .ToListAsync(cancellationToken);
    }

    private (string Subject, string HtmlBody, string TextBody) RenderUpcoming(
        string wfName, string wfCode, string? corrKey, string title, DateTimeOffset? dueAtUtc, int warnMinutes) =>
        renderer.Render(
            $"Upcoming SLA Deadline ({warnMinutes}m window): {wfName}",
            new EmailTemplateContext(
                "Upcoming SLA Deadline",
                $"Task Due Soon: {title}",
                $"This approval task is approaching its SLA deadline within the next {warnMinutes} minutes.",
                wfName,
                wfCode,
                corrKey,
                title,
                "At Risk",
                dueAtUtc,
                null));

    private async Task<bool> EnqueueUniqueAsync(
        string eventKey,
        NotificationType type,
        Guid? instanceId,
        Guid? taskId,
        Guid? recipientUserId,
        string recipientEmail,
        (string Subject, string HtmlBody, string TextBody) rendered,
        CancellationToken cancellationToken) =>
        await EnqueueUniqueAsync(eventKey, type, instanceId, taskId, recipientUserId, recipientEmail,
            rendered.Subject, rendered.HtmlBody, rendered.TextBody, cancellationToken);

    private async Task<bool> EnqueueUniqueAsync(
        string eventKey,
        NotificationType type,
        Guid? instanceId,
        Guid? taskId,
        Guid? recipientUserId,
        string recipientEmail,
        string subject,
        string htmlBody,
        string textBody,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(recipientEmail))
        {
            return false;
        }

        var normalizedKey = eventKey.Length > 200 ? eventKey[..200] : eventKey;
        var alreadyQueued = await dbContext.NotificationOutboxMessages
            .AsNoTracking()
            .AnyAsync(m => m.EventKey == normalizedKey, cancellationToken);
        if (alreadyQueued)
        {
            return false;
        }

        var now = DateTimeOffset.UtcNow;
        var entity = new NotificationOutboxMessage
        {
            Id = Guid.NewGuid(),
            EventKey = normalizedKey,
            NotificationType = type,
            WorkflowInstanceId = instanceId,
            HumanTaskId = taskId,
            RecipientUserId = recipientUserId,
            RecipientEmail = recipientEmail.Trim(),
            Subject = subject.Length > 300 ? subject[..300] : subject,
            HtmlBody = htmlBody,
            TextBody = textBody,
            Status = NotificationDeliveryStatus.Pending,
            RetryCount = 0,
            NextAttemptAtUtc = now,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        dbContext.NotificationOutboxMessages.Add(entity);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException)
        {
            // Unique EventKey collision from concurrent worker/request is safely ignored to guarantee idempotency.
            dbContext.Entry(entity).State = EntityState.Detached;
            return false;
        }
    }

    private async Task SafeRunAsync(Func<CancellationToken, Task> action, string operation, Guid targetId, CancellationToken ct)
    {
        try
        {
            await action(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Failed queueing notification for {Operation} ({TargetId}).", operation, targetId);
        }
    }

    private async Task<InstanceRecipientInfo?> LoadInstanceRecipientAsync(Guid instanceId, CancellationToken ct) =>
        await dbContext.WorkflowInstances
            .AsNoTracking()
            .Where(i => i.Id == instanceId)
            .Select(i => new InstanceRecipientInfo(
                i.Id,
                i.CorrelationKey,
                i.Status,
                i.DueAtUtc,
                i.OutcomeReason,
                i.StartedByUserId,
                i.StartedByUser.IsActive ? i.StartedByUser.Email : string.Empty,
                i.WorkflowDefinition.Name,
                i.WorkflowDefinition.Code,
                i.CurrentStep != null ? i.CurrentStep.Name : null))
            .FirstOrDefaultAsync(ct);

    private async Task<List<RecipientUser>> ResolveTaskRecipientsAsync(Guid? assignedUserId, Guid? assignedRoleId, CancellationToken ct)
    {
        if (assignedUserId.HasValue)
        {
            return await dbContext.Users
                .AsNoTracking()
                .Where(u => u.Id == assignedUserId.Value && u.IsActive && u.Email != "")
                .Select(u => new RecipientUser(u.Id, u.Email))
                .ToListAsync(ct);
        }

        if (assignedRoleId.HasValue)
        {
            return await dbContext.Users
                .AsNoTracking()
                .Where(u => u.RoleId == assignedRoleId.Value && u.IsActive && u.Email != "")
                .OrderBy(u => u.Email)
                .Select(u => new RecipientUser(u.Id, u.Email))
                .ToListAsync(ct);
        }

        return [];
    }

    private async Task<List<(Guid? UserId, string Email)>> ResolveNotificationStepRecipientsAsync(
        Guid starterUserId,
        string starterEmail,
        string? configurationJson,
        CancellationToken ct)
    {
        var results = new List<(Guid? UserId, string Email)>();
        var configured = ParseStepConfig(configurationJson);

        if (configured?.RecipientEmails is { Count: > 0 })
        {
            foreach (var addr in configured.RecipientEmails.Where(e => !string.IsNullOrWhiteSpace(e)))
            {
                var trimmed = addr.Trim();
                if (!results.Any(r => string.Equals(r.Email, trimmed, StringComparison.OrdinalIgnoreCase)))
                {
                    results.Add((null, trimmed));
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(configured?.RecipientRole))
        {
            var roleUsers = await dbContext.Users
                .AsNoTracking()
                .Where(u => u.IsActive && u.Role.Name == configured.RecipientRole.Trim() && u.Email != "")
                .Select(u => new { u.Id, u.Email })
                .ToListAsync(ct);
            foreach (var u in roleUsers)
            {
                if (!results.Any(r => string.Equals(r.Email, u.Email, StringComparison.OrdinalIgnoreCase)))
                {
                    results.Add((u.Id, u.Email));
                }
            }
        }

        if (results.Count == 0 && !string.IsNullOrWhiteSpace(starterEmail))
        {
            results.Add((starterUserId, starterEmail));
        }

        return results;
    }

    private static string? ExtractStepMessage(string? configurationJson) => ParseStepConfig(configurationJson)?.Message;

    private static NotificationStepConfig? ParseStepConfig(string? configurationJson)
    {
        if (string.IsNullOrWhiteSpace(configurationJson)) return null;
        try
        {
            return JsonSerializer.Deserialize<NotificationStepConfig>(configurationJson, JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private sealed record RecipientUser(Guid Id, string Email);

    private sealed record InstanceRecipientInfo(
        Guid InstanceId,
        string? CorrelationKey,
        WorkflowInstanceStatus Status,
        DateTimeOffset? DueAtUtc,
        string? OutcomeReason,
        Guid StartedByUserId,
        string StarterEmail,
        string WorkflowName,
        string WorkflowCode,
        string? CurrentStepName
    );

    private sealed class NotificationStepConfig
    {
        public List<string>? RecipientEmails { get; set; }
        public string? RecipientRole { get; set; }
        public string? Message { get; set; }
    }
}
