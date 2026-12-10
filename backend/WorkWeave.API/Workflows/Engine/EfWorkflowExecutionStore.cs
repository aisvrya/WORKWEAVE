using Microsoft.EntityFrameworkCore;
using WorkWeave.API.Data;
using WorkWeave.API.Domain.Constants;
using WorkWeave.API.Domain.Entities;
using WorkWeave.API.Domain.Enums;
using WorkWeave.API.Workflows.Models;

namespace WorkWeave.API.Workflows.Engine;

public class EfWorkflowExecutionStore(WorkWeaveDbContext dbContext) : IWorkflowExecutionStore
{
    public async Task<WorkflowDefinition?> GetActiveWorkflowWithPublishedVersionAsync(
        Guid workflowDefinitionId,
        CancellationToken cancellationToken = default)
    {
        return await dbContext.WorkflowDefinitions
            .AsNoTracking()
            .AsSplitQuery()
            .Include(d => d.Versions.Where(v => v.Status == WorkflowVersionStatus.Published))
                .ThenInclude(v => v.Steps)
            .Include(d => d.Versions.Where(v => v.Status == WorkflowVersionStatus.Published))
                .ThenInclude(v => v.Transitions)
            .FirstOrDefaultAsync(d => d.Id == workflowDefinitionId && d.IsActive, cancellationToken);
    }

    public async Task<Guid?> GetUserRoleIdAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        return await dbContext.Users
            .AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => (Guid?)u.RoleId)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task ExecuteInTransactionAsync(
        Func<CancellationToken, Task> action,
        CancellationToken cancellationToken = default)
    {
        var strategy = dbContext.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
            await action(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        });
    }

    public void AddInstance(WorkflowInstance instance) => dbContext.WorkflowInstances.Add(instance);
    public void AddStepExecution(StepExecution stepExecution) => dbContext.StepExecutions.Add(stepExecution);
    public void AddHumanTask(HumanTask humanTask) => dbContext.HumanTasks.Add(humanTask);
    public void AddEventLog(WorkflowEventLog eventLog) => dbContext.WorkflowEventLogs.Add(eventLog);

    public Task SaveChangesAsync(CancellationToken cancellationToken = default) =>
        dbContext.SaveChangesAsync(cancellationToken);

    public async Task<IReadOnlyList<WorkflowInstanceSummaryDto>> GetAccessibleInstancesAsync(
        Guid actorUserId,
        string actorRole,
        Guid? actorRoleId,
        CancellationToken cancellationToken = default)
    {
        var query = dbContext.WorkflowInstances
            .AsNoTracking()
            .AsQueryable();

        if (string.Equals(actorRole, SystemRoles.Admin, StringComparison.OrdinalIgnoreCase))
        {
            // Admin sees all instances.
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

        return await query
            .OrderByDescending(i => i.CreatedAtUtc)
            .Select(i => new WorkflowInstanceSummaryDto(
                i.Id,
                i.WorkflowDefinitionId,
                i.WorkflowDefinition.Code,
                i.WorkflowDefinition.Name,
                i.WorkflowVersionId,
                i.WorkflowVersion.VersionNumber,
                i.CurrentStepId,
                i.CurrentStep != null ? i.CurrentStep.StepKey : null,
                i.CurrentStep != null ? i.CurrentStep.Name : null,
                i.CorrelationKey,
                i.Status,
                i.Priority,
                i.StartedByUserId,
                i.OutcomeReason,
                i.CreatedAtUtc,
                i.StartedAtUtc,
                i.DueAtUtc,
                i.CompletedAtUtc,
                i.LastUpdatedAtUtc))
            .ToListAsync(cancellationToken);
    }

    public async Task<InstanceAccessRecord?> GetInstanceWithDetailsAsync(
        Guid instanceId,
        CancellationToken cancellationToken = default)
    {
        var instance = await dbContext.WorkflowInstances
            .AsNoTracking()
            .AsSplitQuery()
            .Include(i => i.WorkflowDefinition)
            .Include(i => i.WorkflowVersion)
            .Include(i => i.CurrentStep)
            .Include(i => i.StepExecutions)
                .ThenInclude(se => se.WorkflowStep)
            .Include(i => i.EventLogs)
            .Include(i => i.HumanTasks)
            .FirstOrDefaultAsync(i => i.Id == instanceId, cancellationToken);

        if (instance is null)
        {
            return null;
        }

        var stepExecDtos = instance.StepExecutions
            .OrderBy(se => se.StartedAtUtc)
            .ThenBy(se => se.AttemptNumber)
            .Select(se => new StepExecutionDto(
                se.Id,
                se.WorkflowStepId,
                se.WorkflowStep.StepKey,
                se.WorkflowStep.Name,
                se.WorkflowStep.StepType,
                se.AttemptNumber,
                se.Status,
                se.ExecutedByUserId,
                se.TakenTransitionId,
                se.InputDataJson,
                se.OutputDataJson,
                se.ErrorMessage,
                se.DurationMs,
                se.IsSlaBreached,
                se.StartedAtUtc,
                se.CompletedAtUtc))
            .ToList();

        var eventLogDtos = instance.EventLogs
            .OrderBy(e => e.OccurredAtUtc)
            .ThenBy(e => e.RecordedAtUtc)
            .Select(e => new WorkflowEventLogDto(
                e.Id,
                e.EventType,
                e.ActorUserId,
                e.StepExecutionId,
                e.HumanTaskId,
                e.StepKey,
                e.FromStepKey,
                e.ToStepKey,
                e.Summary,
                e.DetailsJson,
                e.OccurredAtUtc,
                e.RecordedAtUtc))
            .ToList();

        var detail = new WorkflowInstanceDetailDto(
            instance.Id,
            instance.WorkflowDefinitionId,
            instance.WorkflowDefinition.Code,
            instance.WorkflowDefinition.Name,
            instance.WorkflowVersionId,
            instance.WorkflowVersion.VersionNumber,
            instance.CurrentStepId,
            instance.CurrentStep?.StepKey,
            instance.CurrentStep?.Name,
            instance.CorrelationKey,
            instance.Status,
            instance.Priority,
            instance.StartedByUserId,
            instance.InputPayloadJson,
            instance.ContextDataJson,
            instance.OutcomeReason,
            instance.CreatedAtUtc,
            instance.StartedAtUtc,
            instance.DueAtUtc,
            instance.CompletedAtUtc,
            instance.LastUpdatedAtUtc,
            stepExecDtos,
            eventLogDtos);

        var taskAssignments = instance.HumanTasks
            .Select(t => new TaskAssignmentInfo(t.AssignedRoleId, t.AssignedToUserId, t.CompletedByUserId))
            .ToList();

        return new InstanceAccessRecord(detail, taskAssignments);
    }

    public async Task<IReadOnlyList<HumanTaskDto>> GetAccessibleTasksAsync(
        Guid actorUserId,
        string actorRole,
        Guid? actorRoleId,
        CancellationToken cancellationToken = default)
    {
        var query = dbContext.HumanTasks
            .AsNoTracking()
            .Where(t => t.Status == HumanTaskStatus.Pending || t.Status == HumanTaskStatus.Claimed);

        if (!string.Equals(actorRole, SystemRoles.Admin, StringComparison.OrdinalIgnoreCase))
        {
            query = query.Where(t =>
                t.AssignedToUserId == actorUserId ||
                (t.Status == HumanTaskStatus.Pending &&
                 t.AssignedToUserId == null &&
                 actorRoleId.HasValue &&
                 t.AssignedRoleId == actorRoleId.Value));
        }

        return await query
            .OrderBy(t => t.DueAtUtc == null)
            .ThenBy(t => t.DueAtUtc)
            .ThenBy(t => t.CreatedAtUtc)
            .Select(t => new HumanTaskDto(
                t.Id,
                t.WorkflowInstanceId,
                t.WorkflowInstance.WorkflowDefinition.Code,
                t.WorkflowInstance.WorkflowDefinition.Name,
                t.StepExecutionId,
                t.StepExecution.WorkflowStep.StepKey,
                t.StepExecution.WorkflowStep.Name,
                t.Title,
                t.Instructions,
                t.Status,
                t.AssignedRoleId,
                t.AssignedRole != null ? t.AssignedRole.Name : null,
                t.AssignedToUserId,
                t.AssignedToUser != null ? t.AssignedToUser.Email : null,
                t.CompletedByUserId,
                t.DecisionComment,
                t.StepExecution.WorkflowStep.AllowRejection,
                t.StepExecution.IsSlaBreached,
                t.CreatedAtUtc,
                t.ClaimedAtUtc,
                t.DueAtUtc,
                t.CompletedAtUtc))
            .ToListAsync(cancellationToken);
    }

    public async Task<HumanTask?> GetTrackedHumanTaskForActionAsync(
        Guid taskId,
        CancellationToken cancellationToken = default)
    {
        return await dbContext.HumanTasks
            .AsSplitQuery()
            .Include(t => t.AssignedRole)
            .Include(t => t.AssignedToUser)
            .Include(t => t.StepExecution)
                .ThenInclude(se => se.WorkflowStep)
            .Include(t => t.WorkflowInstance)
                .ThenInclude(i => i.WorkflowDefinition)
            .Include(t => t.WorkflowInstance)
                .ThenInclude(i => i.StepExecutions)
            .Include(t => t.WorkflowInstance)
                .ThenInclude(i => i.WorkflowVersion)
                    .ThenInclude(v => v.Steps)
            .Include(t => t.WorkflowInstance)
                .ThenInclude(i => i.WorkflowVersion)
                    .ThenInclude(v => v.Transitions)
            .FirstOrDefaultAsync(t => t.Id == taskId, cancellationToken);
    }

    public async Task<IReadOnlyList<Guid>> GetOverdueTaskIdsAsync(
        DateTimeOffset asOfUtc,
        CancellationToken cancellationToken = default)
    {
        return await dbContext.HumanTasks
            .AsNoTracking()
            .Where(t =>
                (t.Status == HumanTaskStatus.Pending || t.Status == HumanTaskStatus.Claimed) &&
                t.DueAtUtc != null &&
                t.DueAtUtc <= asOfUtc &&
                !t.StepExecution.IsSlaBreached &&
                t.WorkflowInstance.Status == WorkflowInstanceStatus.WaitingForApproval)
            .OrderBy(t => t.DueAtUtc)
            .Select(t => t.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task<WorkflowInstance?> GetInstanceForRevisionReadAsync(
        Guid instanceId,
        CancellationToken cancellationToken = default)
    {
        return await dbContext.WorkflowInstances
            .AsNoTracking()
            .AsSplitQuery()
            .Include(i => i.WorkflowDefinition)
            .Include(i => i.CurrentStep)
            .Include(i => i.WorkflowVersion)
                .ThenInclude(v => v.Steps)
            .FirstOrDefaultAsync(i => i.Id == instanceId, cancellationToken);
    }

    public async Task<WorkflowInstance?> GetTrackedInstanceForRevisionAsync(
        Guid instanceId,
        CancellationToken cancellationToken = default)
    {
        return await dbContext.WorkflowInstances
            .AsSplitQuery()
            .Include(i => i.WorkflowDefinition)
            .Include(i => i.CurrentStep)
            .Include(i => i.StepExecutions)
                .ThenInclude(se => se.WorkflowStep)
            .Include(i => i.WorkflowVersion)
                .ThenInclude(v => v.Steps)
            .Include(i => i.WorkflowVersion)
                .ThenInclude(v => v.Transitions)
            .FirstOrDefaultAsync(i => i.Id == instanceId, cancellationToken);
    }
}
