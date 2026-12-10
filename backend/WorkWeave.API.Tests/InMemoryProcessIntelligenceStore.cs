using WorkWeave.API.Domain.Constants;
using WorkWeave.API.Domain.Entities;
using WorkWeave.API.Domain.Enums;
using WorkWeave.API.Workflows.Analytics;

namespace WorkWeave.API.Tests;

internal sealed class InMemoryProcessIntelligenceStore(InMemoryWorkflowExecutionStore backingStore)
    : IProcessIntelligenceStore
{
    public Task<Guid?> GetUserRoleIdAsync(Guid userId, CancellationToken cancellationToken = default) =>
        backingStore.GetUserRoleIdAsync(userId, cancellationToken);

    public Task<WorkflowAccessInfo?> GetWorkflowAccessInfoAsync(
        Guid workflowDefinitionId,
        CancellationToken cancellationToken = default)
    {
        var wf = backingStore.Workflows.FirstOrDefault(w => w.Id == workflowDefinitionId);
        if (wf is null)
        {
            return Task.FromResult<WorkflowAccessInfo?>(null);
        }

        var hasPublished = wf.Versions.Any(v => v.Status == WorkflowVersionStatus.Published);
        return Task.FromResult<WorkflowAccessInfo?>(new WorkflowAccessInfo(
            wf.Id, wf.Code, wf.Name, wf.IsActive, hasPublished));
    }

    public Task<bool> HasAnyAccessibleInstancesForWorkflowAsync(
        Guid workflowDefinitionId,
        Guid actorUserId,
        string actorRole,
        Guid? actorRoleId,
        CancellationToken cancellationToken = default)
    {
        var any = GetScopedInstances(
                new AnalyticsFilterRequest(WorkflowDefinitionId: workflowDefinitionId),
                actorUserId, actorRole, actorRoleId)
            .Any();
        return Task.FromResult(any);
    }

    public Task<int> GetAccessibleWorkflowCountAsync(
        Guid actorUserId,
        string actorRole,
        Guid? actorRoleId,
        CancellationToken cancellationToken = default)
    {
        if (string.Equals(actorRole, SystemRoles.Admin, StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(backingStore.Workflows.Count);
        }

        var count = backingStore.Workflows.Count(w =>
            (w.IsActive && w.Versions.Any(v => v.Status == WorkflowVersionStatus.Published)) ||
            GetScopedInstances(new AnalyticsFilterRequest(WorkflowDefinitionId: w.Id), actorUserId, actorRole, actorRoleId).Any());

        return Task.FromResult(count);
    }

    public Task<InstanceAggregateStats> GetInstanceAggregateStatsAsync(
        AnalyticsFilterRequest filter,
        Guid actorUserId,
        string actorRole,
        Guid? actorRoleId,
        CancellationToken cancellationToken = default)
    {
        var instances = GetScopedInstances(filter, actorUserId, actorRole, actorRoleId).ToList();
        if (instances.Count == 0)
        {
            return Task.FromResult(new InstanceAggregateStats(0, 0, 0, 0, 0, 0, 0, 0, 0, null, 0, 0));
        }

        var completionDurations = instances
            .Where(i => i.Status == WorkflowInstanceStatus.Completed && i.StartedAtUtc.HasValue && i.CompletedAtUtc.HasValue)
            .Select(i => (i.CompletedAtUtc!.Value - i.StartedAtUtc!.Value).TotalMilliseconds)
            .ToList();

        double? avgCompletionMs = completionDurations.Count > 0 ? completionDurations.Average() : null;

        var breachedInstances = instances.Count(i =>
            backingStore.StepExecutions.Any(se => se.WorkflowInstanceId == i.Id && se.IsSlaBreached));

        var reworkInstances = instances.Count(i =>
            backingStore.StepExecutions.Any(se => se.WorkflowInstanceId == i.Id && se.AttemptNumber > 1));

        return Task.FromResult(new InstanceAggregateStats(
            TotalInstances: instances.Count,
            PendingCount: instances.Count(i => i.Status == WorkflowInstanceStatus.Pending),
            RunningCount: instances.Count(i => i.Status == WorkflowInstanceStatus.Running),
            WaitingForApprovalCount: instances.Count(i => i.Status == WorkflowInstanceStatus.WaitingForApproval),
            WaitingForRevisionCount: instances.Count(i => i.Status == WorkflowInstanceStatus.WaitingForRevision),
            CompletedCount: instances.Count(i => i.Status == WorkflowInstanceStatus.Completed),
            RejectedCount: instances.Count(i => i.Status == WorkflowInstanceStatus.Rejected),
            FailedCount: instances.Count(i => i.Status == WorkflowInstanceStatus.Failed),
            CancelledCount: instances.Count(i => i.Status == WorkflowInstanceStatus.Cancelled),
            AverageCompletionTimeMs: avgCompletionMs,
            SlaBreachedInstanceCount: breachedInstances,
            InstancesWithReworkCount: reworkInstances));
    }

    public Task<IReadOnlyList<WorkflowBreakdownDto>> GetWorkflowBreakdownsAsync(
        AnalyticsFilterRequest filter,
        Guid actorUserId,
        string actorRole,
        Guid? actorRoleId,
        CancellationToken cancellationToken = default)
    {
        var instances = GetScopedInstances(filter, actorUserId, actorRole, actorRoleId).ToList();

        var breakdowns = instances
            .GroupBy(i => i.WorkflowDefinitionId)
            .Select(g =>
            {
                var wf = backingStore.Workflows.First(w => w.Id == g.Key);
                var instanceIds = g.Select(x => x.Id).ToHashSet();
                var total = g.Count();
                var completed = g.Count(x => x.Status == WorkflowInstanceStatus.Completed);
                var slaBreaches = backingStore.StepExecutions.Count(se => instanceIds.Contains(se.WorkflowInstanceId) && se.IsSlaBreached);
                var reworks = backingStore.StepExecutions.Count(se => instanceIds.Contains(se.WorkflowInstanceId) && se.AttemptNumber > 1);

                return new WorkflowBreakdownDto(
                    wf.Id,
                    wf.Code,
                    wf.Name,
                    total,
                    completed,
                    total == 0 ? 0 : Math.Round((double)completed / total * 100.0, 2),
                    slaBreaches,
                    reworks);
            })
            .OrderByDescending(b => b.TotalInstances)
            .ThenBy(b => b.WorkflowName)
            .ToList();

        return Task.FromResult<IReadOnlyList<WorkflowBreakdownDto>>(breakdowns);
    }

    public Task<IReadOnlyList<StepAggregateRow>> GetStepAggregatesAsync(
        AnalyticsFilterRequest filter,
        Guid actorUserId,
        string actorRole,
        Guid? actorRoleId,
        bool groupByWorkflow,
        CancellationToken cancellationToken = default)
    {
        var instances = GetScopedInstances(filter, actorUserId, actorRole, actorRoleId).ToList();
        var instanceMap = instances.ToDictionary(i => i.Id);
        var stepMap = backingStore.Workflows
            .SelectMany(w => w.Versions)
            .SelectMany(v => v.Steps)
            .ToDictionary(s => s.Id);

        var scopedSteps = backingStore.StepExecutions
            .Where(se => instanceMap.ContainsKey(se.WorkflowInstanceId))
            .Select(se =>
            {
                var inst = instanceMap[se.WorkflowInstanceId];
                var wf = backingStore.Workflows.First(w => w.Id == inst.WorkflowDefinitionId);
                var step = stepMap[se.WorkflowStepId];
                return new { se, inst, wf, step };
            });

        if (groupByWorkflow)
        {
            var rows = scopedSteps
                .GroupBy(x => new { x.wf.Id, x.wf.Code, x.step.StepKey, x.step.Name, x.step.StepType })
                .Select(g =>
                {
                    var durations = g.Where(x => x.se.DurationMs.HasValue).Select(x => x.se.DurationMs!.Value).ToList();
                    return new StepAggregateRow(
                        g.Key.Id,
                        g.Key.Code,
                        g.Key.StepKey,
                        g.Key.Name,
                        g.Key.StepType,
                        g.Count(),
                        durations.Count,
                        durations.Count > 0 ? durations.Average() : null,
                        durations.Count > 0 ? durations.Min() : null,
                        durations.Count > 0 ? durations.Max() : null,
                        g.Count(x => x.se.IsSlaBreached),
                        g.Count(x => x.se.AttemptNumber > 1),
                        g.Max(x => x.se.AttemptNumber));
                })
                .ToList();

            return Task.FromResult<IReadOnlyList<StepAggregateRow>>(rows);
        }

        var singleWorkflowRows = scopedSteps
            .GroupBy(x => new { x.step.StepKey, x.step.Name, x.step.StepType })
            .Select(g =>
            {
                var durations = g.Where(x => x.se.DurationMs.HasValue).Select(x => x.se.DurationMs!.Value).ToList();
                return new StepAggregateRow(
                    filter.WorkflowDefinitionId,
                    null,
                    g.Key.StepKey,
                    g.Key.Name,
                    g.Key.StepType,
                    g.Count(),
                    durations.Count,
                    durations.Count > 0 ? durations.Average() : null,
                    durations.Count > 0 ? durations.Min() : null,
                    durations.Count > 0 ? durations.Max() : null,
                    g.Count(x => x.se.IsSlaBreached),
                    g.Count(x => x.se.AttemptNumber > 1),
                    g.Max(x => x.se.AttemptNumber));
            })
            .ToList();

        return Task.FromResult<IReadOnlyList<StepAggregateRow>>(singleWorkflowRows);
    }

    public Task<IReadOnlyList<DfgEdgeAggregateRow>> GetDfgEdgesAsync(
        AnalyticsFilterRequest filter,
        Guid actorUserId,
        string actorRole,
        Guid? actorRoleId,
        CancellationToken cancellationToken = default)
    {
        var instanceIds = GetScopedInstances(filter, actorUserId, actorRole, actorRoleId)
            .Select(i => i.Id)
            .ToHashSet();

        var stepMap = backingStore.Workflows
            .SelectMany(w => w.Versions)
            .SelectMany(v => v.Steps)
            .ToDictionary(s => s.Id);

        var transitionMap = backingStore.Workflows
            .SelectMany(w => w.Versions)
            .SelectMany(v => v.Transitions)
            .ToDictionary(t => t.Id);

        var eventEdges = backingStore.EventLogs
            .Where(l =>
                l.EventType == WorkflowEventType.TransitionEvaluated &&
                l.FromStepKey != null &&
                l.ToStepKey != null &&
                l.WorkflowInstanceId.HasValue &&
                instanceIds.Contains(l.WorkflowInstanceId.Value))
            .GroupBy(l => (l.FromStepKey!, l.ToStepKey!))
            .ToDictionary(g => g.Key, g => g.Count());

        var stepEdges = backingStore.StepExecutions
            .Where(se => se.TakenTransitionId.HasValue && instanceIds.Contains(se.WorkflowInstanceId))
            .GroupBy(se =>
            {
                var fromStep = stepMap[se.WorkflowStepId];
                var tr = transitionMap[se.TakenTransitionId!.Value];
                var toStep = stepMap[tr.ToStepId];
                return (fromStep.StepKey, toStep.StepKey);
            })
            .ToDictionary(
                g => g.Key,
                g => new
                {
                    Count = g.Count(),
                    AvgDuration = g.Where(x => x.DurationMs.HasValue).Select(x => (double?)x.DurationMs!.Value).Average()
                });

        var keys = eventEdges.Keys.Union(stepEdges.Keys).ToList();
        var result = keys.Select(k =>
        {
            var freq = eventEdges.TryGetValue(k, out var ec) ? ec : stepEdges[k].Count;
            var avg = stepEdges.TryGetValue(k, out var sc) ? sc.AvgDuration : null;
            return new DfgEdgeAggregateRow(k.Item1, k.Item2, freq, avg);
        }).ToList();

        return Task.FromResult<IReadOnlyList<DfgEdgeAggregateRow>>(result);
    }

    public Task<IReadOnlyList<StepSequenceRow>> GetBoundedStepSequencesForPathsAsync(
        AnalyticsFilterRequest filter,
        Guid actorUserId,
        string actorRole,
        Guid? actorRoleId,
        int maxInstances,
        CancellationToken cancellationToken = default)
    {
        var boundedIds = GetScopedInstances(filter, actorUserId, actorRole, actorRoleId)
            .OrderByDescending(i => i.StartedAtUtc ?? i.CreatedAtUtc)
            .Take(maxInstances)
            .Select(i => i.Id)
            .ToHashSet();

        var stepMap = backingStore.Workflows
            .SelectMany(w => w.Versions)
            .SelectMany(v => v.Steps)
            .ToDictionary(s => s.Id);

        var transitionMap = backingStore.Workflows
            .SelectMany(w => w.Versions)
            .SelectMany(v => v.Transitions)
            .ToDictionary(t => t.Id);

        var rows = backingStore.StepExecutions
            .Where(se => boundedIds.Contains(se.WorkflowInstanceId))
            .OrderBy(se => se.WorkflowInstanceId)
            .ThenBy(se => se.StartedAtUtc)
            .ThenBy(se => se.AttemptNumber)
            .Select(se => new StepSequenceRow(
                se.WorkflowInstanceId,
                se.Id,
                stepMap[se.WorkflowStepId].StepKey,
                se.AttemptNumber,
                se.TakenTransitionId,
                se.WorkflowStepId,
                se.TakenTransitionId.HasValue ? transitionMap[se.TakenTransitionId.Value].ToStepId : null,
                se.StartedAtUtc))
            .ToList();

        return Task.FromResult<IReadOnlyList<StepSequenceRow>>(rows);
    }

    private IEnumerable<WorkflowInstance> GetScopedInstances(
        AnalyticsFilterRequest filter,
        Guid actorUserId,
        string actorRole,
        Guid? actorRoleId)
    {
        return backingStore.Instances.Where(i =>
        {
            if (string.Equals(actorRole, SystemRoles.Admin, StringComparison.OrdinalIgnoreCase))
            {
                // All instances
            }
            else if (string.Equals(actorRole, SystemRoles.Approver, StringComparison.OrdinalIgnoreCase))
            {
                var allowed = i.StartedByUserId == actorUserId ||
                    backingStore.HumanTasks.Where(t => t.WorkflowInstanceId == i.Id).Any(t =>
                        t.AssignedToUserId == actorUserId ||
                        t.CompletedByUserId == actorUserId ||
                        (t.AssignedToUserId is null && actorRoleId.HasValue && t.AssignedRoleId == actorRoleId.Value));

                if (!allowed) return false;
            }
            else if (i.StartedByUserId != actorUserId)
            {
                return false;
            }

            if (filter.WorkflowDefinitionId.HasValue && i.WorkflowDefinitionId != filter.WorkflowDefinitionId.Value)
                return false;

            var effectiveStart = i.StartedAtUtc ?? i.CreatedAtUtc;
            if (filter.FromUtc.HasValue && effectiveStart < filter.FromUtc.Value)
                return false;

            if (filter.ToUtc.HasValue && effectiveStart > filter.ToUtc.Value)
                return false;

            if (filter.Status.HasValue && i.Status != filter.Status.Value)
                return false;

            return true;
        });
    }
}
