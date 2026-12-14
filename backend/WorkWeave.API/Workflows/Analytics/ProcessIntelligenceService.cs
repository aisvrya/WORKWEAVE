using Microsoft.Extensions.Options;
using WorkWeave.API.Domain.Constants;
using WorkWeave.API.Workflows.Engine;

namespace WorkWeave.API.Workflows.Analytics;

public class ProcessIntelligenceService(
    IProcessIntelligenceStore store,
    IOptions<AnalyticsOptions> options) : IProcessIntelligenceService
{
    private readonly int _maxInstancesForPathAnalysis = options.Value.MaxInstancesForPathAnalysis > 0
        ? options.Value.MaxInstancesForPathAnalysis
        : 500;

    private readonly int _maxExecutionPathsReturned = options.Value.MaxExecutionPathsReturned > 0
        ? options.Value.MaxExecutionPathsReturned
        : 10;

    public async Task<EngineServiceResult<AnalyticsOverviewDto>> GetOverviewAsync(
        AnalyticsFilterRequest filter,
        Guid actorUserId,
        string actorRole,
        CancellationToken cancellationToken = default)
    {
        if (!TryValidateFilter(filter, out var error))
        {
            return EngineServiceResult<AnalyticsOverviewDto>.Fail(EngineFailureReason.ValidationError, error!);
        }

        var actorRoleId = await ResolveActorRoleIdIfNeededAsync(actorUserId, actorRole, cancellationToken);

        if (filter.WorkflowDefinitionId.HasValue)
        {
            var accessResult = await CheckWorkflowAccessAsync(
                filter.WorkflowDefinitionId.Value,
                actorUserId,
                actorRole,
                actorRoleId,
                cancellationToken);

            if (!accessResult.Succeeded)
            {
                return EngineServiceResult<AnalyticsOverviewDto>.Fail(
                    accessResult.FailureReason,
                    accessResult.ErrorMessage!);
            }
        }

        var accessibleWorkflowCount = await store.GetAccessibleWorkflowCountAsync(
            actorUserId, actorRole, actorRoleId, cancellationToken);

        var stats = await store.GetInstanceAggregateStatsAsync(
            filter, actorUserId, actorRole, actorRoleId, cancellationToken);

        var stepRows = await store.GetStepAggregatesAsync(
            filter, actorUserId, actorRole, actorRoleId, groupByWorkflow: true, cancellationToken);

        var breakdowns = await store.GetWorkflowBreakdownsAsync(
            filter, actorUserId, actorRole, actorRoleId, cancellationToken);

        var summary = BuildSummaryDto(stats, stepRows);
        var topBottlenecks = RankBottlenecks(stepRows).Take(5).ToList();

        return EngineServiceResult<AnalyticsOverviewDto>.Success(new AnalyticsOverviewDto(
            accessibleWorkflowCount,
            summary,
            topBottlenecks,
            breakdowns));
    }

    public async Task<EngineServiceResult<WorkflowDetailAnalyticsDto>> GetWorkflowAnalyticsAsync(
        Guid workflowId,
        AnalyticsFilterRequest filter,
        Guid actorUserId,
        string actorRole,
        CancellationToken cancellationToken = default)
    {
        if (!TryValidateFilter(filter, out var error))
        {
            return EngineServiceResult<WorkflowDetailAnalyticsDto>.Fail(EngineFailureReason.ValidationError, error!);
        }

        var actorRoleId = await ResolveActorRoleIdIfNeededAsync(actorUserId, actorRole, cancellationToken);
        var access = await CheckWorkflowAccessAsync(workflowId, actorUserId, actorRole, actorRoleId, cancellationToken);
        if (!access.Succeeded)
        {
            return EngineServiceResult<WorkflowDetailAnalyticsDto>.Fail(access.FailureReason, access.ErrorMessage!);
        }

        var scopedFilter = filter with { WorkflowDefinitionId = workflowId };

        var stats = await store.GetInstanceAggregateStatsAsync(
            scopedFilter, actorUserId, actorRole, actorRoleId, cancellationToken);

        var stepRows = await store.GetStepAggregatesAsync(
            scopedFilter, actorUserId, actorRole, actorRoleId, groupByWorkflow: false, cancellationToken);

        var sequenceRows = await store.GetBoundedStepSequencesForPathsAsync(
            scopedFilter, actorUserId, actorRole, actorRoleId, _maxInstancesForPathAnalysis, cancellationToken);

        var workflow = access.Data!;
        var summary = BuildSummaryDto(stats, stepRows);
        var rankedSteps = RankBottlenecks(stepRows, workflow.Code);
        var frequentPaths = BuildFrequentPaths(sequenceRows, _maxExecutionPathsReturned);

        return EngineServiceResult<WorkflowDetailAnalyticsDto>.Success(new WorkflowDetailAnalyticsDto(
            workflow.Id,
            workflow.Code,
            workflow.Name,
            summary,
            rankedSteps,
            frequentPaths));
    }

    public async Task<EngineServiceResult<WorkflowBottlenecksDto>> GetWorkflowBottlenecksAsync(
        Guid workflowId,
        AnalyticsFilterRequest filter,
        Guid actorUserId,
        string actorRole,
        CancellationToken cancellationToken = default)
    {
        if (!TryValidateFilter(filter, out var error))
        {
            return EngineServiceResult<WorkflowBottlenecksDto>.Fail(EngineFailureReason.ValidationError, error!);
        }

        var actorRoleId = await ResolveActorRoleIdIfNeededAsync(actorUserId, actorRole, cancellationToken);
        var access = await CheckWorkflowAccessAsync(workflowId, actorUserId, actorRole, actorRoleId, cancellationToken);
        if (!access.Succeeded)
        {
            return EngineServiceResult<WorkflowBottlenecksDto>.Fail(access.FailureReason, access.ErrorMessage!);
        }

        var scopedFilter = filter with { WorkflowDefinitionId = workflowId };
        var stepRows = await store.GetStepAggregatesAsync(
            scopedFilter, actorUserId, actorRole, actorRoleId, groupByWorkflow: false, cancellationToken);

        var workflow = access.Data!;
        return EngineServiceResult<WorkflowBottlenecksDto>.Success(new WorkflowBottlenecksDto(
            workflow.Id,
            workflow.Code,
            workflow.Name,
            RankBottlenecks(stepRows, workflow.Code)));
    }

    public async Task<EngineServiceResult<ProcessGraphDto>> GetWorkflowProcessGraphAsync(
        Guid workflowId,
        AnalyticsFilterRequest filter,
        Guid actorUserId,
        string actorRole,
        CancellationToken cancellationToken = default)
    {
        if (!TryValidateFilter(filter, out var error))
        {
            return EngineServiceResult<ProcessGraphDto>.Fail(EngineFailureReason.ValidationError, error!);
        }

        var actorRoleId = await ResolveActorRoleIdIfNeededAsync(actorUserId, actorRole, cancellationToken);
        var access = await CheckWorkflowAccessAsync(workflowId, actorUserId, actorRole, actorRoleId, cancellationToken);
        if (!access.Succeeded)
        {
            return EngineServiceResult<ProcessGraphDto>.Fail(access.FailureReason, access.ErrorMessage!);
        }

        var scopedFilter = filter with { WorkflowDefinitionId = workflowId };

        var stats = await store.GetInstanceAggregateStatsAsync(
            scopedFilter, actorUserId, actorRole, actorRoleId, cancellationToken);

        var stepRows = await store.GetStepAggregatesAsync(
            scopedFilter, actorUserId, actorRole, actorRoleId, groupByWorkflow: false, cancellationToken);

        var dfgEdges = await store.GetDfgEdgesAsync(
            scopedFilter, actorUserId, actorRole, actorRoleId, cancellationToken);

        var totalTransitions = dfgEdges.Sum(e => e.Frequency);

        var nodes = stepRows
            .OrderByDescending(s => s.ExecutionCount)
            .ThenBy(s => s.StepKey)
            .Select(s => new ProcessGraphNodeDto(
                s.StepKey,
                s.StepName,
                s.StepType,
                s.ExecutionCount,
                RoundNullable(s.AverageDurationMs),
                s.SlaBreachCount,
                s.ReworkCount))
            .ToList();

        var edges = dfgEdges
            .OrderByDescending(e => e.Frequency)
            .ThenBy(e => e.SourceStepKey)
            .ThenBy(e => e.TargetStepKey)
            .Select(e => new ProcessGraphEdgeDto(
                e.SourceStepKey,
                e.TargetStepKey,
                e.Frequency,
                totalTransitions == 0 ? 0 : Math.Round((double)e.Frequency / totalTransitions * 100.0, 2),
                RoundNullable(e.AverageSourceDurationMs)))
            .ToList();

        var workflow = access.Data!;
        return EngineServiceResult<ProcessGraphDto>.Success(new ProcessGraphDto(
            workflow.Id,
            workflow.Code,
            workflow.Name,
            stats.TotalInstances,
            nodes,
            edges));
    }

    public async Task<EngineServiceResult<WorkflowReworkReportDto>> GetWorkflowReworkAsync(
        Guid workflowId,
        AnalyticsFilterRequest filter,
        Guid actorUserId,
        string actorRole,
        CancellationToken cancellationToken = default)
    {
        if (!TryValidateFilter(filter, out var error))
        {
            return EngineServiceResult<WorkflowReworkReportDto>.Fail(EngineFailureReason.ValidationError, error!);
        }

        var actorRoleId = await ResolveActorRoleIdIfNeededAsync(actorUserId, actorRole, cancellationToken);
        var access = await CheckWorkflowAccessAsync(workflowId, actorUserId, actorRole, actorRoleId, cancellationToken);
        if (!access.Succeeded)
        {
            return EngineServiceResult<WorkflowReworkReportDto>.Fail(access.FailureReason, access.ErrorMessage!);
        }

        var scopedFilter = filter with { WorkflowDefinitionId = workflowId };

        var stats = await store.GetInstanceAggregateStatsAsync(
            scopedFilter, actorUserId, actorRole, actorRoleId, cancellationToken);

        var stepRows = await store.GetStepAggregatesAsync(
            scopedFilter, actorUserId, actorRole, actorRoleId, groupByWorkflow: false, cancellationToken);

        var totalReworkExecutions = stepRows.Sum(s => s.ReworkCount);
        var reworkRate = stats.TotalInstances == 0
            ? 0
            : Math.Round((double)stats.InstancesWithReworkCount / stats.TotalInstances * 100.0, 2);

        var steps = stepRows
            .Where(s => s.ReworkCount > 0 || s.ExecutionCount > 0)
            .OrderByDescending(s => s.ReworkCount)
            .ThenByDescending(s => s.MaxAttemptNumber)
            .ThenBy(s => s.StepKey)
            .Select(s => new StepReworkDto(
                s.StepKey,
                s.StepName,
                s.ExecutionCount,
                s.ReworkCount,
                s.MaxAttemptNumber,
                s.ExecutionCount == 0 ? 0 : Math.Round((double)s.ReworkCount / s.ExecutionCount * 100.0, 2)))
            .ToList();

        var workflow = access.Data!;
        return EngineServiceResult<WorkflowReworkReportDto>.Success(new WorkflowReworkReportDto(
            workflow.Id,
            workflow.Code,
            workflow.Name,
            stats.TotalInstances,
            stats.InstancesWithReworkCount,
            reworkRate,
            totalReworkExecutions,
            steps));
    }

    private async Task<Guid?> ResolveActorRoleIdIfNeededAsync(
        Guid actorUserId,
        string actorRole,
        CancellationToken cancellationToken)
    {
        if (string.Equals(actorRole, SystemRoles.Admin, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return await store.GetUserRoleIdAsync(actorUserId, cancellationToken);
    }

    private async Task<EngineServiceResult<WorkflowAccessInfo>> CheckWorkflowAccessAsync(
        Guid workflowId,
        Guid actorUserId,
        string actorRole,
        Guid? actorRoleId,
        CancellationToken cancellationToken)
    {
        var workflow = await store.GetWorkflowAccessInfoAsync(workflowId, cancellationToken);
        if (workflow is null)
        {
            return EngineServiceResult<WorkflowAccessInfo>.Fail(
                EngineFailureReason.NotFound,
                "Workflow definition not found.");
        }

        if (string.Equals(actorRole, SystemRoles.Admin, StringComparison.OrdinalIgnoreCase))
        {
            return EngineServiceResult<WorkflowAccessInfo>.Success(workflow);
        }

        if (workflow.IsActive && workflow.HasPublishedVersion)
        {
            return EngineServiceResult<WorkflowAccessInfo>.Success(workflow);
        }

        var hasAccessibleInstances = await store.HasAnyAccessibleInstancesForWorkflowAsync(
            workflowId, actorUserId, actorRole, actorRoleId, cancellationToken);

        return hasAccessibleInstances
            ? EngineServiceResult<WorkflowAccessInfo>.Success(workflow)
            : EngineServiceResult<WorkflowAccessInfo>.Fail(
                EngineFailureReason.Forbidden,
                "You do not have permission to view analytics for this workflow.");
    }

    private static bool TryValidateFilter(AnalyticsFilterRequest filter, out string? error)
    {
        if (filter.FromUtc.HasValue && filter.ToUtc.HasValue && filter.FromUtc.Value > filter.ToUtc.Value)
        {
            error = "FromUtc must be earlier than or equal to ToUtc.";
            return false;
        }

        error = null;
        return true;
    }

    private static WorkflowAnalyticsSummaryDto BuildSummaryDto(
        InstanceAggregateStats stats,
        IReadOnlyList<StepAggregateRow> stepRows)
    {
        var completionRate = stats.TotalInstances == 0
            ? 0
            : Math.Round((double)stats.CompletedCount / stats.TotalInstances * 100.0, 2);

        var slaBreachCount = stepRows.Sum(s => s.SlaBreachCount);
        var slaBreachPercentage = stats.TotalInstances == 0
            ? 0
            : Math.Round((double)stats.SlaBreachedInstanceCount / stats.TotalInstances * 100.0, 2);

        var reworkCount = stepRows.Sum(s => s.ReworkCount);

        return new WorkflowAnalyticsSummaryDto(
            stats.TotalInstances,
            stats.PendingCount,
            stats.RunningCount,
            stats.WaitingForApprovalCount,
            stats.WaitingForRevisionCount,
            stats.CompletedCount,
            stats.RejectedCount,
            stats.FailedCount,
            stats.CancelledCount,
            RoundNullable(stats.AverageCompletionTimeMs),
            completionRate,
            slaBreachCount,
            stats.SlaBreachedInstanceCount,
            slaBreachPercentage,
            reworkCount);
    }

    private static List<StepBottleneckDto> RankBottlenecks(
        IReadOnlyList<StepAggregateRow> stepRows,
        string? defaultWorkflowCode = null)
    {
        var ordered = stepRows
            .OrderByDescending(s => s.AverageDurationMs.HasValue)
            .ThenByDescending(s => s.AverageDurationMs ?? 0)
            .ThenByDescending(s => s.SlaBreachCount)
            .ThenByDescending(s => s.ExecutionCount)
            .ThenBy(s => s.StepKey)
            .ToList();

        var ranked = new List<StepBottleneckDto>(ordered.Count);
        for (var i = 0; i < ordered.Count; i++)
        {
            var row = ordered[i];
            ranked.Add(new StepBottleneckDto(
                Rank: i + 1,
                row.WorkflowDefinitionId,
                row.WorkflowCode ?? defaultWorkflowCode,
                row.StepKey,
                row.StepName,
                row.StepType,
                row.ExecutionCount,
                row.CompletedCount,
                RoundNullable(row.AverageDurationMs),
                row.MinDurationMs,
                row.MaxDurationMs,
                row.SlaBreachCount,
                row.ReworkCount));
        }

        return ranked;
    }

    private static List<ExecutionPathDto> BuildFrequentPaths(
        IReadOnlyList<StepSequenceRow> sequenceRows,
        int maxPaths)
    {
        if (sequenceRows.Count == 0)
        {
            return [];
        }

        var byInstance = sequenceRows.GroupBy(r => r.WorkflowInstanceId).ToList();
        var totalInstances = byInstance.Count;
        var pathCounts = new Dictionary<string, (List<string> Steps, int Count)>(StringComparer.Ordinal);

        foreach (var group in byInstance)
        {
            var orderedSteps = OrderInstanceSequence(group.ToList());
            var keys = orderedSteps.Select(s => s.StepKey).ToList();
            var pathKey = string.Join(" -> ", keys);

            if (pathCounts.TryGetValue(pathKey, out var existing))
            {
                pathCounts[pathKey] = (existing.Steps, existing.Count + 1);
            }
            else
            {
                pathCounts[pathKey] = (keys, 1);
            }
        }

        return pathCounts
            .OrderByDescending(kv => kv.Value.Count)
            .ThenBy(kv => kv.Key, StringComparer.Ordinal)
            .Take(maxPaths)
            .Select(kv => new ExecutionPathDto(
                kv.Key,
                kv.Value.Steps,
                kv.Value.Count,
                totalInstances == 0 ? 0 : Math.Round((double)kv.Value.Count / totalInstances * 100.0, 2)))
            .ToList();
    }

    private static List<StepSequenceRow> OrderInstanceSequence(List<StepSequenceRow> rows)
    {
        if (rows.Count <= 1)
        {
            return rows;
        }

        var remaining = rows
            .OrderBy(r => r.StartedAtUtc)
            .ThenBy(r => r.AttemptNumber)
            .ThenBy(r => r.TakenTransitionId.HasValue ? 0 : 1)
            .ToList();

        var ordered = new List<StepSequenceRow>(remaining.Count);
        var current = remaining[0];
        remaining.RemoveAt(0);
        ordered.Add(current);

        while (remaining.Count > 0)
        {
            StepSequenceRow? next = null;
            if (current.TargetStepId.HasValue)
            {
                next = remaining.FirstOrDefault(r => r.WorkflowStepId == current.TargetStepId.Value);
            }

            if (next is null)
            {
                next = remaining[0];
            }

            remaining.Remove(next);
            ordered.Add(next);
            current = next;
        }

        return ordered;
    }

    private static double? RoundNullable(double? value) =>
        value.HasValue ? Math.Round(value.Value, 2) : null;
}
