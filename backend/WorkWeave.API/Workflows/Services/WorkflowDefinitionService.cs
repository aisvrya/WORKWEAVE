using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using WorkWeave.API.Data;
using WorkWeave.API.Domain.Entities;
using WorkWeave.API.Domain.Enums;
using WorkWeave.API.Workflows.Models;
using WorkWeave.API.Workflows.Validation;

namespace WorkWeave.API.Workflows.Services;

public class WorkflowDefinitionService(
    WorkWeaveDbContext dbContext,
    IWorkflowGraphValidator graphValidator,
    ILogger<WorkflowDefinitionService> logger) : IWorkflowDefinitionService
{
    public async Task<IReadOnlyList<WorkflowDefinitionSummaryDto>> GetWorkflowsAsync(
        bool includeAllVersions,
        CancellationToken cancellationToken = default)
    {
        var query = dbContext.WorkflowDefinitions
            .AsNoTracking()
            .AsQueryable();

        if (!includeAllVersions)
        {
            query = query.Where(d =>
                d.IsActive &&
                d.Versions.Any(v => v.Status == WorkflowVersionStatus.Published));
        }

        return await query
            .OrderBy(d => d.Name)
            .Select(d => new WorkflowDefinitionSummaryDto(
                d.Id,
                d.Code,
                d.Name,
                d.Description,
                d.Category,
                d.IsActive,
                d.CreatedByUserId,
                d.CreatedAtUtc,
                d.UpdatedAtUtc,
                d.Versions
                    .Where(v => includeAllVersions || v.Status == WorkflowVersionStatus.Published)
                    .OrderByDescending(v => v.VersionNumber)
                    .Select(v => (int?)v.VersionNumber)
                    .FirstOrDefault(),
                d.Versions
                    .Where(v => v.Status == WorkflowVersionStatus.Published)
                    .OrderByDescending(v => v.VersionNumber)
                    .Select(v => (int?)v.VersionNumber)
                    .FirstOrDefault(),
                d.Versions
                    .Where(v => v.Status == WorkflowVersionStatus.Published)
                    .OrderByDescending(v => v.VersionNumber)
                    .Select(v => (Guid?)v.Id)
                    .FirstOrDefault(),
                d.Versions.Count(v => includeAllVersions || v.Status == WorkflowVersionStatus.Published)))
            .ToListAsync(cancellationToken);
    }

    public async Task<WorkflowDefinitionDetailDto?> GetWorkflowByIdAsync(
        Guid workflowId,
        bool includeAllVersions,
        CancellationToken cancellationToken = default)
    {
        var definition = await dbContext.WorkflowDefinitions
            .AsNoTracking()
            .AsSplitQuery()
            .Include(d => d.Versions)
                .ThenInclude(v => v.Steps)
                    .ThenInclude(s => s.AssignedRole)
            .Include(d => d.Versions)
                .ThenInclude(v => v.Transitions)
                    .ThenInclude(t => t.FromStep)
            .Include(d => d.Versions)
                .ThenInclude(v => v.Transitions)
                    .ThenInclude(t => t.ToStep)
            .FirstOrDefaultAsync(d => d.Id == workflowId, cancellationToken);

        if (definition is null)
        {
            return null;
        }

        if (!includeAllVersions && !definition.IsActive)
        {
            return null;
        }

        var visibleVersions = definition.Versions
            .Where(v => includeAllVersions || v.Status == WorkflowVersionStatus.Published)
            .OrderByDescending(v => v.VersionNumber)
            .Select(MapVersionToDto)
            .ToList();

        if (!includeAllVersions && visibleVersions.Count == 0)
        {
            return null;
        }

        return new WorkflowDefinitionDetailDto(
            definition.Id,
            definition.Code,
            definition.Name,
            definition.Description,
            definition.Category,
            definition.IsActive,
            definition.CreatedByUserId,
            definition.CreatedAtUtc,
            definition.UpdatedAtUtc,
            visibleVersions);
    }

    public async Task<WorkflowServiceResult<WorkflowDefinitionDetailDto>> CreateWorkflowAsync(
        CreateWorkflowRequest request,
        Guid actorUserId,
        CancellationToken cancellationToken = default)
    {
        var code = request.Code.Trim();
        var normalizedCode = code.ToLowerInvariant();

        var codeExists = await dbContext.WorkflowDefinitions
            .AsNoTracking()
            .AnyAsync(d => d.Code.ToLower() == normalizedCode, cancellationToken);

        if (codeExists)
        {
            return WorkflowServiceResult<WorkflowDefinitionDetailDto>.Fail(
                WorkflowFailureReason.Conflict,
                $"A workflow definition with code '{code}' already exists.");
        }

        if (request.InitialVersion is not null)
        {
            var validRoleIds = await GetValidRoleIdsAsync(cancellationToken);
            var validation = graphValidator.Validate(
                request.InitialVersion.Steps,
                request.InitialVersion.Transitions,
                validRoleIds);

            if (!validation.IsValid)
            {
                return WorkflowServiceResult<WorkflowDefinitionDetailDto>.Fail(
                    WorkflowFailureReason.ValidationError,
                    "Workflow graph validation failed.",
                    validation.Errors);
            }
        }

        var strategy = dbContext.Database.CreateExecutionStrategy();
        var createdDefinitionId = await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
            var now = DateTimeOffset.UtcNow;

            var definition = new WorkflowDefinition
            {
                Code = code,
                Name = request.Name.Trim(),
                Description = NormalizeOptional(request.Description),
                Category = NormalizeOptional(request.Category),
                IsActive = true,
                CreatedByUserId = actorUserId,
                CreatedAtUtc = now
            };

            dbContext.WorkflowDefinitions.Add(definition);

            WorkflowVersion? initialVersion = null;
            if (request.InitialVersion is not null)
            {
                initialVersion = BuildDraftVersionEntity(
                    definition.Id,
                    versionNumber: 1,
                    request.InitialVersion,
                    actorUserId,
                    now);
                dbContext.WorkflowVersions.Add(initialVersion);
            }

            dbContext.WorkflowEventLogs.Add(new WorkflowEventLog
            {
                WorkflowDefinitionId = definition.Id,
                ActorUserId = actorUserId,
                EventType = WorkflowEventType.DefinitionCreated,
                Summary = initialVersion is null
                    ? $"Workflow definition '{definition.Code}' created."
                    : $"Workflow definition '{definition.Code}' created with initial draft v1.",
                DetailsJson = JsonSerializer.Serialize(new
                {
                    code = definition.Code,
                    name = definition.Name,
                    initialVersionId = initialVersion?.Id,
                    initialVersionNumber = initialVersion?.VersionNumber
                }),
                OccurredAtUtc = now,
                RecordedAtUtc = now
            });

            await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return definition.Id;
        });

        logger.LogInformation("Created workflow definition {WorkflowId} ({Code}) by user {ActorUserId}.",
            createdDefinitionId, code, actorUserId);

        var detail = await GetWorkflowByIdAsync(createdDefinitionId, includeAllVersions: true, cancellationToken);
        return WorkflowServiceResult<WorkflowDefinitionDetailDto>.Success(detail!);
    }

    public async Task<WorkflowServiceResult<WorkflowVersionDetailDto>> CreateDraftVersionAsync(
        Guid workflowId,
        CreateWorkflowVersionRequest request,
        Guid actorUserId,
        CancellationToken cancellationToken = default)
    {
        var definition = await dbContext.WorkflowDefinitions
            .FirstOrDefaultAsync(d => d.Id == workflowId, cancellationToken);

        if (definition is null)
        {
            return WorkflowServiceResult<WorkflowVersionDetailDto>.Fail(
                WorkflowFailureReason.NotFound,
                "Workflow definition not found.");
        }

        var validRoleIds = await GetValidRoleIdsAsync(cancellationToken);
        var validation = graphValidator.Validate(request.Steps, request.Transitions, validRoleIds);
        if (!validation.IsValid)
        {
            return WorkflowServiceResult<WorkflowVersionDetailDto>.Fail(
                WorkflowFailureReason.ValidationError,
                "Workflow graph validation failed.",
                validation.Errors);
        }

        var strategy = dbContext.Database.CreateExecutionStrategy();
        var createdVersionId = await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
            var now = DateTimeOffset.UtcNow;

            var maxVersion = await dbContext.WorkflowVersions
                .Where(v => v.WorkflowDefinitionId == workflowId)
                .MaxAsync(v => (int?)v.VersionNumber, cancellationToken) ?? 0;

            var version = BuildDraftVersionEntity(
                workflowId,
                versionNumber: maxVersion + 1,
                request,
                actorUserId,
                now);

            dbContext.WorkflowVersions.Add(version);
            definition.UpdatedAtUtc = now;

            await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return version.Id;
        });

        logger.LogInformation("Created draft version {VersionId} for workflow {WorkflowId} by user {ActorUserId}.",
            createdVersionId, workflowId, actorUserId);

        var detail = await GetVersionDetailAsync(createdVersionId, cancellationToken);
        return WorkflowServiceResult<WorkflowVersionDetailDto>.Success(detail!);
    }

    public async Task<WorkflowServiceResult<WorkflowVersionDetailDto>> UpdateDraftVersionAsync(
        Guid workflowId,
        Guid versionId,
        CreateWorkflowVersionRequest request,
        Guid actorUserId,
        CancellationToken cancellationToken = default)
    {
        var version = await dbContext.WorkflowVersions
            .Include(v => v.WorkflowDefinition)
            .Include(v => v.Transitions)
            .Include(v => v.Steps)
            .FirstOrDefaultAsync(v => v.Id == versionId && v.WorkflowDefinitionId == workflowId, cancellationToken);

        if (version is null)
        {
            return WorkflowServiceResult<WorkflowVersionDetailDto>.Fail(
                WorkflowFailureReason.NotFound,
                "Workflow version not found.");
        }

        if (version.Status != WorkflowVersionStatus.Draft)
        {
            return WorkflowServiceResult<WorkflowVersionDetailDto>.Fail(
                WorkflowFailureReason.Conflict,
                $"Workflow version {version.VersionNumber} is '{version.Status}' and cannot be modified. Create a new draft version instead.");
        }

        var validRoleIds = await GetValidRoleIdsAsync(cancellationToken);
        var validation = graphValidator.Validate(request.Steps, request.Transitions, validRoleIds);
        if (!validation.IsValid)
        {
            return WorkflowServiceResult<WorkflowVersionDetailDto>.Fail(
                WorkflowFailureReason.ValidationError,
                "Workflow graph validation failed.",
                validation.Errors);
        }

        var strategy = dbContext.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
            var now = DateTimeOffset.UtcNow;

            if (version.Transitions.Count > 0)
            {
                dbContext.WorkflowTransitions.RemoveRange(version.Transitions);
                await dbContext.SaveChangesAsync(cancellationToken);
            }

            if (version.Steps.Count > 0)
            {
                dbContext.WorkflowSteps.RemoveRange(version.Steps);
                await dbContext.SaveChangesAsync(cancellationToken);
            }

            version.ChangeNotes = NormalizeOptional(request.ChangeNotes);
            version.DefaultSlaMinutes = request.DefaultSlaMinutes;
            version.WorkflowDefinition.UpdatedAtUtc = now;

            var (newSteps, newTransitions) = BuildStepsAndTransitions(version.Id, request, now);
            dbContext.WorkflowSteps.AddRange(newSteps);
            dbContext.WorkflowTransitions.AddRange(newTransitions);

            await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        });

        logger.LogInformation("Updated draft version {VersionId} for workflow {WorkflowId} by user {ActorUserId}.",
            versionId, workflowId, actorUserId);

        var detail = await GetVersionDetailAsync(versionId, cancellationToken);
        return WorkflowServiceResult<WorkflowVersionDetailDto>.Success(detail!);
    }

    public async Task<WorkflowServiceResult<WorkflowVersionDetailDto>> PublishVersionAsync(
        Guid workflowId,
        Guid versionId,
        Guid actorUserId,
        CancellationToken cancellationToken = default)
    {
        var version = await dbContext.WorkflowVersions
            .Include(v => v.WorkflowDefinition)
            .Include(v => v.Steps)
            .Include(v => v.Transitions)
                .ThenInclude(t => t.FromStep)
            .Include(v => v.Transitions)
                .ThenInclude(t => t.ToStep)
            .FirstOrDefaultAsync(v => v.Id == versionId && v.WorkflowDefinitionId == workflowId, cancellationToken);

        if (version is null)
        {
            return WorkflowServiceResult<WorkflowVersionDetailDto>.Fail(
                WorkflowFailureReason.NotFound,
                "Workflow version not found.");
        }

        if (version.Status != WorkflowVersionStatus.Draft)
        {
            return WorkflowServiceResult<WorkflowVersionDetailDto>.Fail(
                WorkflowFailureReason.Conflict,
                $"Workflow version {version.VersionNumber} is already '{version.Status}' and cannot be published.");
        }

        var stepRequests = version.Steps
            .Select(s => new CreateWorkflowStepRequest(
                s.StepKey,
                s.Name,
                s.Description,
                s.StepType,
                s.SequenceOrder,
                s.AssignedRoleId,
                s.SlaMinutes,
                s.RequiresApproval,
                s.AllowRejection,
                s.ConfigurationJson,
                s.PositionX,
                s.PositionY))
            .ToList();

        var transitionRequests = version.Transitions
            .Select(t => new CreateWorkflowTransitionRequest(
                t.FromStep.StepKey,
                t.ToStep.StepKey,
                t.Name,
                t.TriggerType,
                t.ConditionExpression,
                t.Priority,
                t.IsDefault))
            .ToList();

        var validRoleIds = await GetValidRoleIdsAsync(cancellationToken);
        var validation = graphValidator.Validate(stepRequests, transitionRequests, validRoleIds);
        if (!validation.IsValid)
        {
            return WorkflowServiceResult<WorkflowVersionDetailDto>.Fail(
                WorkflowFailureReason.ValidationError,
                "Cannot publish version because workflow graph validation failed.",
                validation.Errors);
        }

        var strategy = dbContext.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
            var now = DateTimeOffset.UtcNow;

            var currentlyPublished = await dbContext.WorkflowVersions
                .Where(v => v.WorkflowDefinitionId == workflowId
                            && v.Id != versionId
                            && v.Status == WorkflowVersionStatus.Published)
                .ToListAsync(cancellationToken);

            foreach (var oldPublished in currentlyPublished)
            {
                oldPublished.Status = WorkflowVersionStatus.Archived;
                oldPublished.ArchivedAtUtc = now;
            }

            version.Status = WorkflowVersionStatus.Published;
            version.PublishedAtUtc = now;
            version.WorkflowDefinition.UpdatedAtUtc = now;

            dbContext.WorkflowEventLogs.Add(new WorkflowEventLog
            {
                WorkflowDefinitionId = workflowId,
                ActorUserId = actorUserId,
                EventType = WorkflowEventType.VersionPublished,
                Summary = $"Published version {version.VersionNumber} of workflow '{version.WorkflowDefinition.Code}'.",
                DetailsJson = JsonSerializer.Serialize(new
                {
                    versionId = version.Id,
                    versionNumber = version.VersionNumber,
                    archivedVersionIds = currentlyPublished.Select(v => v.Id).ToArray()
                }),
                OccurredAtUtc = now,
                RecordedAtUtc = now
            });

            await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        });

        logger.LogInformation("Published workflow version {VersionId} (v{VersionNumber}) for workflow {WorkflowId} by user {ActorUserId}.",
            versionId, version.VersionNumber, workflowId, actorUserId);

        var detail = await GetVersionDetailAsync(versionId, cancellationToken);
        return WorkflowServiceResult<WorkflowVersionDetailDto>.Success(detail!);
    }

    private async Task<HashSet<Guid>> GetValidRoleIdsAsync(CancellationToken cancellationToken)
    {
        var roleIds = await dbContext.Roles
            .AsNoTracking()
            .Select(r => r.Id)
            .ToListAsync(cancellationToken);

        return roleIds.ToHashSet();
    }

    private async Task<WorkflowVersionDetailDto?> GetVersionDetailAsync(Guid versionId, CancellationToken cancellationToken)
    {
        var version = await dbContext.WorkflowVersions
            .AsNoTracking()
            .AsSplitQuery()
            .Include(v => v.Steps)
                .ThenInclude(s => s.AssignedRole)
            .Include(v => v.Transitions)
                .ThenInclude(t => t.FromStep)
            .Include(v => v.Transitions)
                .ThenInclude(t => t.ToStep)
            .FirstOrDefaultAsync(v => v.Id == versionId, cancellationToken);

        return version is null ? null : MapVersionToDto(version);
    }

    private static WorkflowVersion BuildDraftVersionEntity(
        Guid workflowDefinitionId,
        int versionNumber,
        CreateWorkflowVersionRequest request,
        Guid actorUserId,
        DateTimeOffset now)
    {
        var versionId = Guid.NewGuid();
        var (steps, transitions) = BuildStepsAndTransitions(versionId, request, now);

        return new WorkflowVersion
        {
            Id = versionId,
            WorkflowDefinitionId = workflowDefinitionId,
            VersionNumber = versionNumber,
            Status = WorkflowVersionStatus.Draft,
            ChangeNotes = NormalizeOptional(request.ChangeNotes),
            DefaultSlaMinutes = request.DefaultSlaMinutes,
            CreatedByUserId = actorUserId,
            CreatedAtUtc = now,
            Steps = steps,
            Transitions = transitions
        };
    }

    private static (List<WorkflowStep> Steps, List<WorkflowTransition> Transitions) BuildStepsAndTransitions(
        Guid workflowVersionId,
        CreateWorkflowVersionRequest request,
        DateTimeOffset now)
    {
        var stepsByKey = new Dictionary<string, WorkflowStep>(StringComparer.OrdinalIgnoreCase);
        var steps = new List<WorkflowStep>(request.Steps.Count);

        foreach (var stepReq in request.Steps)
        {
            var stepKey = stepReq.StepKey.Trim();
            var step = new WorkflowStep
            {
                Id = Guid.NewGuid(),
                WorkflowVersionId = workflowVersionId,
                StepKey = stepKey,
                Name = stepReq.Name.Trim(),
                Description = NormalizeOptional(stepReq.Description),
                StepType = stepReq.StepType,
                SequenceOrder = stepReq.SequenceOrder,
                AssignedRoleId = stepReq.AssignedRoleId,
                SlaMinutes = stepReq.SlaMinutes,
                RequiresApproval = stepReq.RequiresApproval || stepReq.StepType == WorkflowStepType.HumanApproval,
                AllowRejection = stepReq.AllowRejection,
                ConfigurationJson = string.IsNullOrWhiteSpace(stepReq.ConfigurationJson) ? null : stepReq.ConfigurationJson.Trim(),
                PositionX = stepReq.PositionX,
                PositionY = stepReq.PositionY,
                CreatedAtUtc = now
            };

            stepsByKey[stepKey] = step;
            steps.Add(step);
        }

        var transitions = new List<WorkflowTransition>();
        if (request.Transitions is not null)
        {
            foreach (var trReq in request.Transitions)
            {
                var fromStep = stepsByKey[trReq.FromStepKey.Trim()];
                var toStep = stepsByKey[trReq.ToStepKey.Trim()];

                transitions.Add(new WorkflowTransition
                {
                    Id = Guid.NewGuid(),
                    WorkflowVersionId = workflowVersionId,
                    FromStepId = fromStep.Id,
                    ToStepId = toStep.Id,
                    Name = NormalizeOptional(trReq.Name),
                    TriggerType = trReq.TriggerType,
                    ConditionExpression = NormalizeOptional(trReq.ConditionExpression),
                    Priority = trReq.Priority,
                    IsDefault = trReq.IsDefault,
                    CreatedAtUtc = now
                });
            }
        }

        return (steps, transitions);
    }

    private static WorkflowVersionDetailDto MapVersionToDto(WorkflowVersion version)
    {
        var stepDtos = version.Steps
            .OrderBy(s => s.SequenceOrder)
            .ThenBy(s => s.StepKey)
            .Select(s => new WorkflowStepDto(
                s.Id,
                s.StepKey,
                s.Name,
                s.Description,
                s.StepType,
                s.SequenceOrder,
                s.AssignedRoleId,
                s.AssignedRole?.Name,
                s.SlaMinutes,
                s.RequiresApproval,
                s.AllowRejection,
                s.ConfigurationJson,
                s.PositionX,
                s.PositionY,
                s.CreatedAtUtc))
            .ToList();

        var transitionDtos = version.Transitions
            .OrderBy(t => t.Priority)
            .ThenBy(t => t.CreatedAtUtc)
            .Select(t => new WorkflowTransitionDto(
                t.Id,
                t.FromStepId,
                t.FromStep.StepKey,
                t.ToStepId,
                t.ToStep.StepKey,
                t.Name,
                t.TriggerType,
                t.ConditionExpression,
                t.Priority,
                t.IsDefault,
                t.CreatedAtUtc))
            .ToList();

        return new WorkflowVersionDetailDto(
            version.Id,
            version.WorkflowDefinitionId,
            version.VersionNumber,
            version.Status,
            version.ChangeNotes,
            version.DefaultSlaMinutes,
            version.CreatedByUserId,
            version.CreatedAtUtc,
            version.PublishedAtUtc,
            version.ArchivedAtUtc,
            stepDtos,
            transitionDtos);
    }

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
