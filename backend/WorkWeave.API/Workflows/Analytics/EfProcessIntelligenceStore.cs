using Microsoft.EntityFrameworkCore;
using WorkWeave.API.Data;
using WorkWeave.API.Domain.Constants;
using WorkWeave.API.Domain.Entities;
using WorkWeave.API.Domain.Enums;

namespace WorkWeave.API.Workflows.Analytics;

public class EfProcessIntelligenceStore(WorkWeaveDbContext dbContext) : IProcessIntelligenceStore
{
    public async Task<Guid?> GetUserRoleIdAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        return await dbContext.Users
            .AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => (Guid?)u.RoleId)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<WorkflowAccessInfo?> GetWorkflowAccessInfoAsync(
        Guid workflowDefinitionId,
        CancellationToken cancellationToken = default)
    {
        return await dbContext.WorkflowDefinitions
            .AsNoTracking()
            .Where(d => d.Id == workflowDefinitionId)
            .Select(d => new WorkflowAccessInfo(
                d.Id,
                d.Code,
                d.Name,
                d.IsActive,
                d.Versions.Any(v => v.Status == WorkflowVersionStatus.Published)))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<bool> HasAnyAccessibleInstancesForWorkflowAsync(
        Guid workflowDefinitionId,
        Guid actorUserId,
        string actorRole,
        Guid? actorRoleId,
        CancellationToken cancellationToken = default)
    {
        var filter = new AnalyticsFilterRequest(WorkflowDefinitionId: workflowDefinitionId);
        return await BuildScopedInstancesQuery(filter, actorUserId, actorRole, actorRoleId)
            .AnyAsync(cancellationToken);
    }

    public async Task<int> GetAccessibleWorkflowCountAsync(
        Guid actorUserId,
        string actorRole,
        Guid? actorRoleId,
        CancellationToken cancellationToken = default)
    {
        if (string.Equals(actorRole, SystemRoles.Admin, StringComparison.OrdinalIgnoreCase))
        {
            return await dbContext.WorkflowDefinitions.AsNoTracking().CountAsync(cancellationToken);
        }

        return await dbContext.WorkflowDefinitions
            .AsNoTracking()
            .CountAsync(d =>
                (d.IsActive && d.Versions.Any(v => v.Status == WorkflowVersionStatus.Published)) ||
                d.Instances.Any(i =>
                    i.StartedByUserId == actorUserId ||
                    (actorRole == SystemRoles.Approver && i.HumanTasks.Any(t =>
                        t.AssignedToUserId == actorUserId ||
                        t.CompletedByUserId == actorUserId ||
                        (t.AssignedToUserId == null && actorRoleId.HasValue && t.AssignedRoleId == actorRoleId.Value)))),
                cancellationToken);
    }

    public async Task<InstanceAggregateStats> GetInstanceAggregateStatsAsync(
        AnalyticsFilterRequest filter,
        Guid actorUserId,
        string actorRole,
        Guid? actorRoleId,
        CancellationToken cancellationToken = default)
    {
        var instances = BuildScopedInstancesQuery(filter, actorUserId, actorRole, actorRoleId);

        var stats = await instances
            .GroupBy(_ => 1)
            .Select(g => new InstanceAggregateStats(
                g.Count(),
                g.Count(i => i.Status == WorkflowInstanceStatus.Pending),
                g.Count(i => i.Status == WorkflowInstanceStatus.Running),
                g.Count(i => i.Status == WorkflowInstanceStatus.WaitingForApproval),
                g.Count(i => i.Status == WorkflowInstanceStatus.WaitingForRevision),
                g.Count(i => i.Status == WorkflowInstanceStatus.Completed),
                g.Count(i => i.Status == WorkflowInstanceStatus.Rejected),
                g.Count(i => i.Status == WorkflowInstanceStatus.Failed),
                g.Count(i => i.Status == WorkflowInstanceStatus.Cancelled),
                g.Where(i => i.Status == WorkflowInstanceStatus.Completed
                             && i.StartedAtUtc != null
                             && i.CompletedAtUtc != null)
                    .Average(i => (double?)EF.Functions.DateDiffMillisecond(
                        i.StartedAtUtc!.Value,
                        i.CompletedAtUtc!.Value)),
                g.Count(i => i.StepExecutions.Any(se => se.IsSlaBreached)),
                g.Count(i => i.StepExecutions.Any(se => se.AttemptNumber > 1))))
            .FirstOrDefaultAsync(cancellationToken);

        return stats ?? new InstanceAggregateStats(0, 0, 0, 0, 0, 0, 0, 0, 0, null, 0, 0);
    }

    public async Task<IReadOnlyList<WorkflowBreakdownDto>> GetWorkflowBreakdownsAsync(
        AnalyticsFilterRequest filter,
        Guid actorUserId,
        string actorRole,
        Guid? actorRoleId,
        CancellationToken cancellationToken = default)
    {
        var instances = BuildScopedInstancesQuery(filter, actorUserId, actorRole, actorRoleId);

        var grouped = await instances
            .GroupBy(i => new
            {
                i.WorkflowDefinitionId,
                i.WorkflowDefinition.Code,
                i.WorkflowDefinition.Name
            })
            .Select(g => new
            {
                g.Key.WorkflowDefinitionId,
                g.Key.Code,
                g.Key.Name,
                TotalInstances = g.Count(),
                CompletedCount = g.Count(i => i.Status == WorkflowInstanceStatus.Completed),
                SlaBreachCount = g.Sum(i => i.StepExecutions.Count(se => se.IsSlaBreached)),
                ReworkCount = g.Sum(i => i.StepExecutions.Count(se => se.AttemptNumber > 1))
            })
            .OrderByDescending(x => x.TotalInstances)
            .ThenBy(x => x.Name)
            .ToListAsync(cancellationToken);

        return grouped
            .Select(x => new WorkflowBreakdownDto(
                x.WorkflowDefinitionId,
                x.Code,
                x.Name,
                x.TotalInstances,
                x.CompletedCount,
                x.TotalInstances == 0 ? 0 : Math.Round((double)x.CompletedCount / x.TotalInstances * 100.0, 2),
                x.SlaBreachCount,
                x.ReworkCount))
            .ToList();
    }

    public async Task<IReadOnlyList<StepAggregateRow>> GetStepAggregatesAsync(
        AnalyticsFilterRequest filter,
        Guid actorUserId,
        string actorRole,
        Guid? actorRoleId,
        bool groupByWorkflow,
        CancellationToken cancellationToken = default)
    {
        var scopedInstances = BuildScopedInstancesQuery(filter, actorUserId, actorRole, actorRoleId);
        var scopedSteps = dbContext.StepExecutions
            .AsNoTracking()
            .Where(se => scopedInstances.Any(i => i.Id == se.WorkflowInstanceId));

        if (groupByWorkflow)
        {
            return await scopedSteps
                .GroupBy(se => new
                {
                    se.WorkflowInstance.WorkflowDefinitionId,
                    WorkflowCode = se.WorkflowInstance.WorkflowDefinition.Code,
                    se.WorkflowStep.StepKey,
                    StepName = se.WorkflowStep.Name,
                    se.WorkflowStep.StepType
                })
                .Select(g => new StepAggregateRow(
                    g.Key.WorkflowDefinitionId,
                    g.Key.WorkflowCode,
                    g.Key.StepKey,
                    g.Key.StepName,
                    g.Key.StepType,
                    g.Count(),
                    g.Count(se => se.DurationMs != null),
                    g.Where(se => se.DurationMs != null).Average(se => (double?)se.DurationMs),
                    g.Where(se => se.DurationMs != null).Min(se => se.DurationMs),
                    g.Where(se => se.DurationMs != null).Max(se => se.DurationMs),
                    g.Count(se => se.IsSlaBreached),
                    g.Count(se => se.AttemptNumber > 1),
                    g.Max(se => se.AttemptNumber)))
                .ToListAsync(cancellationToken);
        }

        return await scopedSteps
            .GroupBy(se => new
            {
                se.WorkflowStep.StepKey,
                StepName = se.WorkflowStep.Name,
                se.WorkflowStep.StepType
            })
            .Select(g => new StepAggregateRow(
                filter.WorkflowDefinitionId,
                null,
                g.Key.StepKey,
                g.Key.StepName,
                g.Key.StepType,
                g.Count(),
                g.Count(se => se.DurationMs != null),
                g.Where(se => se.DurationMs != null).Average(se => (double?)se.DurationMs),
                g.Where(se => se.DurationMs != null).Min(se => se.DurationMs),
                g.Where(se => se.DurationMs != null).Max(se => se.DurationMs),
                g.Count(se => se.IsSlaBreached),
                g.Count(se => se.AttemptNumber > 1),
                g.Max(se => se.AttemptNumber)))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<DfgEdgeAggregateRow>> GetDfgEdgesAsync(
        AnalyticsFilterRequest filter,
        Guid actorUserId,
        string actorRole,
        Guid? actorRoleId,
        CancellationToken cancellationToken = default)
    {
        var scopedInstances = BuildScopedInstancesQuery(filter, actorUserId, actorRole, actorRoleId);

        var eventLogEdges = await dbContext.WorkflowEventLogs
            .AsNoTracking()
            .Where(l =>
                l.EventType == WorkflowEventType.TransitionEvaluated &&
                l.FromStepKey != null &&
                l.ToStepKey != null &&
                l.WorkflowInstanceId != null &&
                scopedInstances.Any(i => i.Id == l.WorkflowInstanceId.Value))
            .GroupBy(l => new
            {
                FromStepKey = l.FromStepKey!,
                ToStepKey = l.ToStepKey!
            })
            .Select(g => new
            {
                g.Key.FromStepKey,
                g.Key.ToStepKey,
                Frequency = g.Count()
            })
            .ToListAsync(cancellationToken);

        var stepTransitionStats = await dbContext.StepExecutions
            .AsNoTracking()
            .Where(se =>
                se.TakenTransitionId != null &&
                scopedInstances.Any(i => i.Id == se.WorkflowInstanceId))
            .GroupBy(se => new
            {
                FromStepKey = se.WorkflowStep.StepKey,
                ToStepKey = se.TakenTransition!.ToStep.StepKey
            })
            .Select(g => new
            {
                g.Key.FromStepKey,
                g.Key.ToStepKey,
                Frequency = g.Count(),
                AvgDurationMs = g.Where(se => se.DurationMs != null).Average(se => (double?)se.DurationMs)
            })
            .ToListAsync(cancellationToken);

        var stepStatsByEdge = stepTransitionStats.ToDictionary(
            x => (x.FromStepKey, x.ToStepKey),
            x => x);

        if (eventLogEdges.Count > 0)
        {
            var merged = new List<DfgEdgeAggregateRow>(eventLogEdges.Count);
            var seen = new HashSet<(string, string)>();

            foreach (var edge in eventLogEdges)
            {
                var key = (edge.FromStepKey, edge.ToStepKey);
                seen.Add(key);
                stepStatsByEdge.TryGetValue(key, out var stepStat);
                merged.Add(new DfgEdgeAggregateRow(
                    edge.FromStepKey,
                    edge.ToStepKey,
                    edge.Frequency,
                    stepStat?.AvgDurationMs));
            }

            foreach (var extra in stepTransitionStats)
            {
                var key = (extra.FromStepKey, extra.ToStepKey);
                if (!seen.Contains(key))
                {
                    merged.Add(new DfgEdgeAggregateRow(
                        extra.FromStepKey,
                        extra.ToStepKey,
                        extra.Frequency,
                        extra.AvgDurationMs));
                }
            }

            return merged;
        }

        return stepTransitionStats
            .Select(x => new DfgEdgeAggregateRow(x.FromStepKey, x.ToStepKey, x.Frequency, x.AvgDurationMs))
            .ToList();
    }

    public async Task<IReadOnlyList<StepSequenceRow>> GetBoundedStepSequencesForPathsAsync(
        AnalyticsFilterRequest filter,
        Guid actorUserId,
        string actorRole,
        Guid? actorRoleId,
        int maxInstances,
        CancellationToken cancellationToken = default)
    {
        var boundedInstanceIds = BuildScopedInstancesQuery(filter, actorUserId, actorRole, actorRoleId)
            .OrderByDescending(i => i.StartedAtUtc ?? i.CreatedAtUtc)
            .Select(i => i.Id)
            .Take(maxInstances);

        return await dbContext.StepExecutions
            .AsNoTracking()
            .Where(se => boundedInstanceIds.Contains(se.WorkflowInstanceId))
            .OrderBy(se => se.WorkflowInstanceId)
            .ThenBy(se => se.StartedAtUtc)
            .ThenBy(se => se.AttemptNumber)
            .Select(se => new StepSequenceRow(
                se.WorkflowInstanceId,
                se.Id,
                se.WorkflowStep.StepKey,
                se.AttemptNumber,
                se.TakenTransitionId,
                se.WorkflowStepId,
                se.TakenTransition != null ? (Guid?)se.TakenTransition.ToStepId : null,
                se.StartedAtUtc))
            .ToListAsync(cancellationToken);
    }

    private IQueryable<WorkflowInstance> BuildScopedInstancesQuery(
        AnalyticsFilterRequest filter,
        Guid actorUserId,
        string actorRole,
        Guid? actorRoleId)
    {
        var query = dbContext.WorkflowInstances.AsNoTracking();

        if (string.Equals(actorRole, SystemRoles.Admin, StringComparison.OrdinalIgnoreCase))
        {
            // Admin can access analytics across all instances.
        }
        else if (string.Equals(actorRole, SystemRoles.Approver, StringComparison.OrdinalIgnoreCase))
        {
            query = query.Where(i =>
                i.StartedByUserId == actorUserId ||
                i.HumanTasks.Any(t =>
                    t.AssignedToUserId == actorUserId ||
                    t.CompletedByUserId == actorUserId ||
                    (t.AssignedToUserId == null && actorRoleId.HasValue && t.AssignedRoleId == actorRoleId.Value)));
        }
        else
        {
            query = query.Where(i => i.StartedByUserId == actorUserId);
        }

        if (filter.WorkflowDefinitionId.HasValue)
        {
            query = query.Where(i => i.WorkflowDefinitionId == filter.WorkflowDefinitionId.Value);
        }

        if (filter.FromUtc.HasValue)
        {
            query = query.Where(i => (i.StartedAtUtc ?? i.CreatedAtUtc) >= filter.FromUtc.Value);
        }

        if (filter.ToUtc.HasValue)
        {
            query = query.Where(i => (i.StartedAtUtc ?? i.CreatedAtUtc) <= filter.ToUtc.Value);
        }

        if (filter.Status.HasValue)
        {
            query = query.Where(i => i.Status == filter.Status.Value);
        }

        return query;
    }
}
