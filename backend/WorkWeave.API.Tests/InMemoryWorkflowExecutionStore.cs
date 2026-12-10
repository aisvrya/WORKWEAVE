using WorkWeave.API.Domain.Constants;
using WorkWeave.API.Domain.Entities;
using WorkWeave.API.Domain.Enums;
using WorkWeave.API.Workflows.Engine;
using WorkWeave.API.Workflows.Models;

namespace WorkWeave.API.Tests;

internal sealed class InMemoryWorkflowExecutionStore : IWorkflowExecutionStore
{
    public List<WorkflowDefinition> Workflows { get; } = [];
    public Dictionary<Guid, Guid> UserRoles { get; } = [];
    public Dictionary<Guid, string> RoleNames { get; } = [];
    public Dictionary<Guid, string> UserEmails { get; } = [];
    public List<WorkflowInstance> Instances { get; } = [];
    public List<StepExecution> StepExecutions { get; } = [];
    public List<HumanTask> HumanTasks { get; } = [];
    public List<WorkflowEventLog> EventLogs { get; } = [];

    public Task<WorkflowDefinition?> GetActiveWorkflowWithPublishedVersionAsync(
        Guid workflowDefinitionId,
        CancellationToken cancellationToken = default)
    {
        var wf = Workflows.FirstOrDefault(w => w.Id == workflowDefinitionId && w.IsActive);
        return Task.FromResult(wf);
    }

    public Task<Guid?> GetUserRoleIdAsync(Guid userId, CancellationToken cancellationToken = default) =>
        Task.FromResult(UserRoles.TryGetValue(userId, out var roleId) ? roleId : (Guid?)null);

    public async Task ExecuteInTransactionAsync(Func<CancellationToken, Task> action, CancellationToken cancellationToken = default) =>
        await action(cancellationToken);

    public void AddInstance(WorkflowInstance instance) => Instances.Add(instance);

    public void AddStepExecution(StepExecution stepExecution)
    {
        if (!StepExecutions.Contains(stepExecution))
        {
            StepExecutions.Add(stepExecution);
        }

        var instance = Instances.FirstOrDefault(i => i.Id == stepExecution.WorkflowInstanceId);
        if (instance is not null && !instance.StepExecutions.Contains(stepExecution))
        {
            instance.StepExecutions.Add(stepExecution);
        }
    }

    public void AddHumanTask(HumanTask humanTask) => HumanTasks.Add(humanTask);
    public void AddEventLog(WorkflowEventLog eventLog) => EventLogs.Add(eventLog);
    public Task SaveChangesAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task<IReadOnlyList<WorkflowInstanceSummaryDto>> GetAccessibleInstancesAsync(
        Guid actorUserId,
        string actorRole,
        Guid? actorRoleId,
        CancellationToken cancellationToken = default)
    {
        var filtered = Instances.Where(i =>
        {
            if (string.Equals(actorRole, SystemRoles.Admin, StringComparison.OrdinalIgnoreCase))
                return true;
            if (i.StartedByUserId == actorUserId)
                return true;
            if (!string.Equals(actorRole, SystemRoles.Approver, StringComparison.OrdinalIgnoreCase))
                return false;

            return HumanTasks.Where(t => t.WorkflowInstanceId == i.Id).Any(t =>
                t.AssignedToUserId == actorUserId ||
                t.CompletedByUserId == actorUserId ||
                (t.AssignedToUserId is null && actorRoleId.HasValue && t.AssignedRoleId == actorRoleId.Value));
        });

        var result = filtered
            .Select(i =>
            {
                var wf = Workflows.First(w => w.Id == i.WorkflowDefinitionId);
                var ver = wf.Versions.First(v => v.Id == i.WorkflowVersionId);
                var cur = ver.Steps.FirstOrDefault(s => s.Id == i.CurrentStepId);
                return new WorkflowInstanceSummaryDto(
                    i.Id, wf.Id, wf.Code, wf.Name, ver.Id, ver.VersionNumber,
                    i.CurrentStepId, cur?.StepKey, cur?.Name, i.CorrelationKey,
                    i.Status, i.Priority, i.StartedByUserId, i.OutcomeReason,
                    i.CreatedAtUtc, i.StartedAtUtc, i.DueAtUtc, i.CompletedAtUtc, i.LastUpdatedAtUtc);
            })
            .ToList();

        return Task.FromResult<IReadOnlyList<WorkflowInstanceSummaryDto>>(result);
    }

    public Task<InstanceAccessRecord?> GetInstanceWithDetailsAsync(Guid instanceId, CancellationToken cancellationToken = default)
    {
        var i = Instances.FirstOrDefault(x => x.Id == instanceId);
        if (i is null) return Task.FromResult<InstanceAccessRecord?>(null);

        var wf = Workflows.First(w => w.Id == i.WorkflowDefinitionId);
        var ver = wf.Versions.First(v => v.Id == i.WorkflowVersionId);
        var cur = ver.Steps.FirstOrDefault(s => s.Id == i.CurrentStepId);

        var steps = StepExecutions.Where(se => se.WorkflowInstanceId == i.Id)
            .Select(se =>
            {
                var s = ver.Steps.First(st => st.Id == se.WorkflowStepId);
                return new StepExecutionDto(
                    se.Id, se.WorkflowStepId, s.StepKey, s.Name, s.StepType, se.AttemptNumber,
                    se.Status, se.ExecutedByUserId, se.TakenTransitionId, se.InputDataJson,
                    se.OutputDataJson, se.ErrorMessage, se.DurationMs, se.IsSlaBreached,
                    se.StartedAtUtc, se.CompletedAtUtc);
            }).ToList();

        var logs = EventLogs.Where(e => e.WorkflowInstanceId == i.Id)
            .Select(e => new WorkflowEventLogDto(
                e.Id, e.EventType, e.ActorUserId, e.StepExecutionId, e.HumanTaskId,
                e.StepKey, e.FromStepKey, e.ToStepKey, e.Summary, e.DetailsJson,
                e.OccurredAtUtc, e.RecordedAtUtc)).ToList();

        var tasks = HumanTasks.Where(t => t.WorkflowInstanceId == i.Id)
            .Select(t => new TaskAssignmentInfo(t.AssignedRoleId, t.AssignedToUserId, t.CompletedByUserId))
            .ToList();

        var detail = new WorkflowInstanceDetailDto(
            i.Id, wf.Id, wf.Code, wf.Name, ver.Id, ver.VersionNumber,
            i.CurrentStepId, cur?.StepKey, cur?.Name, i.CorrelationKey,
            i.Status, i.Priority, i.StartedByUserId, i.InputPayloadJson, i.ContextDataJson,
            i.OutcomeReason, i.CreatedAtUtc, i.StartedAtUtc, i.DueAtUtc, i.CompletedAtUtc,
            i.LastUpdatedAtUtc, steps, logs);

        return Task.FromResult<InstanceAccessRecord?>(new InstanceAccessRecord(detail, tasks));
    }

    public Task<IReadOnlyList<HumanTaskDto>> GetAccessibleTasksAsync(
        Guid actorUserId,
        string actorRole,
        Guid? actorRoleId,
        CancellationToken cancellationToken = default)
    {
        var query = HumanTasks.Where(t => t.Status == HumanTaskStatus.Pending || t.Status == HumanTaskStatus.Claimed);

        if (!string.Equals(actorRole, SystemRoles.Admin, StringComparison.OrdinalIgnoreCase))
        {
            query = query.Where(t =>
                t.AssignedToUserId == actorUserId ||
                (t.Status == HumanTaskStatus.Pending &&
                 t.AssignedToUserId == null &&
                 actorRoleId.HasValue &&
                 t.AssignedRoleId == actorRoleId.Value));
        }

        var result = query.Select(t =>
        {
            var inst = Instances.First(i => i.Id == t.WorkflowInstanceId);
            var wf = Workflows.First(w => w.Id == inst.WorkflowDefinitionId);
            var ver = wf.Versions.First(v => v.Id == inst.WorkflowVersionId);
            var se = StepExecutions.First(s => s.Id == t.StepExecutionId);
            var step = ver.Steps.First(st => st.Id == se.WorkflowStepId);

            return new HumanTaskDto(
                t.Id, t.WorkflowInstanceId, wf.Code, wf.Name, t.StepExecutionId,
                step.StepKey, step.Name, t.Title, t.Instructions, t.Status,
                t.AssignedRoleId,
                t.AssignedRoleId.HasValue && RoleNames.TryGetValue(t.AssignedRoleId.Value, out var rn) ? rn : null,
                t.AssignedToUserId,
                t.AssignedToUserId.HasValue && UserEmails.TryGetValue(t.AssignedToUserId.Value, out var em) ? em : null,
                t.CompletedByUserId, t.DecisionComment, step.AllowRejection, se.IsSlaBreached,
                t.CreatedAtUtc, t.ClaimedAtUtc, t.DueAtUtc, t.CompletedAtUtc);
        }).ToList();

        return Task.FromResult<IReadOnlyList<HumanTaskDto>>(result);
    }

    public Task<HumanTask?> GetTrackedHumanTaskForActionAsync(Guid taskId, CancellationToken cancellationToken = default)
    {
        var task = HumanTasks.FirstOrDefault(t => t.Id == taskId);
        if (task is null) return Task.FromResult<HumanTask?>(null);

        var inst = Instances.First(i => i.Id == task.WorkflowInstanceId);
        var wf = Workflows.First(w => w.Id == inst.WorkflowDefinitionId);
        var ver = wf.Versions.First(v => v.Id == inst.WorkflowVersionId);
        var se = StepExecutions.First(s => s.Id == task.StepExecutionId);
        var step = ver.Steps.First(st => st.Id == se.WorkflowStepId);

        inst.WorkflowDefinition = wf;
        inst.WorkflowVersion = ver;
        inst.StepExecutions = StepExecutions.Where(x => x.WorkflowInstanceId == inst.Id).ToList();
        se.WorkflowStep = step;
        task.StepExecution = se;
        task.WorkflowInstance = inst;

        return Task.FromResult<HumanTask?>(task);
    }

    public Task<IReadOnlyList<Guid>> GetOverdueTaskIdsAsync(DateTimeOffset asOfUtc, CancellationToken cancellationToken = default)
    {
        var ids = HumanTasks
            .Where(t =>
            {
                if (t.Status != HumanTaskStatus.Pending && t.Status != HumanTaskStatus.Claimed)
                    return false;
                if (!t.DueAtUtc.HasValue || t.DueAtUtc.Value > asOfUtc)
                    return false;
                var se = StepExecutions.First(s => s.Id == t.StepExecutionId);
                var inst = Instances.First(i => i.Id == t.WorkflowInstanceId);
                return !se.IsSlaBreached && inst.Status == WorkflowInstanceStatus.WaitingForApproval;
            })
            .OrderBy(t => t.DueAtUtc)
            .Select(t => t.Id)
            .ToList();

        return Task.FromResult<IReadOnlyList<Guid>>(ids);
    }

    public Task<WorkflowInstance?> GetInstanceForRevisionReadAsync(
        Guid instanceId,
        CancellationToken cancellationToken = default)
    {
        var inst = Instances.FirstOrDefault(i => i.Id == instanceId);
        if (inst is null) return Task.FromResult<WorkflowInstance?>(null);

        var wf = Workflows.First(w => w.Id == inst.WorkflowDefinitionId);
        var ver = wf.Versions.First(v => v.Id == inst.WorkflowVersionId);
        var cur = ver.Steps.FirstOrDefault(s => s.Id == inst.CurrentStepId);

        inst.WorkflowDefinition = wf;
        inst.WorkflowVersion = ver;
        inst.CurrentStep = cur;
        return Task.FromResult<WorkflowInstance?>(inst);
    }

    public Task<WorkflowInstance?> GetTrackedInstanceForRevisionAsync(
        Guid instanceId,
        CancellationToken cancellationToken = default)
    {
        var inst = Instances.FirstOrDefault(i => i.Id == instanceId);
        if (inst is null) return Task.FromResult<WorkflowInstance?>(null);

        var wf = Workflows.First(w => w.Id == inst.WorkflowDefinitionId);
        var ver = wf.Versions.First(v => v.Id == inst.WorkflowVersionId);
        var cur = ver.Steps.FirstOrDefault(s => s.Id == inst.CurrentStepId);

        inst.WorkflowDefinition = wf;
        inst.WorkflowVersion = ver;
        inst.CurrentStep = cur;
        inst.StepExecutions = StepExecutions.Where(x => x.WorkflowInstanceId == inst.Id).ToList();
        foreach (var se in inst.StepExecutions)
        {
            se.WorkflowStep = ver.Steps.First(s => s.Id == se.WorkflowStepId);
        }

        return Task.FromResult<WorkflowInstance?>(inst);
    }
}
