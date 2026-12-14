using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.Options;
using WorkWeave.API.Domain.Constants;
using WorkWeave.API.Domain.Entities;
using WorkWeave.API.Domain.Enums;
using WorkWeave.API.Workflows.Attachments;
using WorkWeave.API.Workflows.Extensions;
using WorkWeave.API.Workflows.Models;
using WorkWeave.API.Workflows.Notifications;
using WorkWeave.API.Workflows.Validation;

namespace WorkWeave.API.Workflows.Engine;

public class WorkflowEngineService(
    IWorkflowExecutionStore store,
    ITransitionResolver transitionResolver,
    IOptions<WorkflowEngineOptions> engineOptions,
    ILogger<WorkflowEngineService> logger,
    IWorkflowNotificationService? notificationService = null,
    IAttachmentService? attachmentService = null) : IWorkflowEngineService
{
    private readonly int _maxStepsPerExecution = engineOptions.Value.MaxStepsPerExecution > 0
        ? engineOptions.Value.MaxStepsPerExecution
        : 50;

    public async Task<EngineServiceResult<WorkflowInstanceDetailDto>> StartWorkflowAsync(
        StartWorkflowInstanceRequest request,
        Guid actorUserId,
        CancellationToken cancellationToken = default)
    {
        if (!TryNormalizeInputJson(request, out var inputJson, out var jsonError))
        {
            return EngineServiceResult<WorkflowInstanceDetailDto>.Fail(
                EngineFailureReason.ValidationError,
                jsonError!);
        }

        var definition = await store.GetActiveWorkflowWithPublishedVersionAsync(
            request.WorkflowDefinitionId,
            cancellationToken);

        if (definition is null)
        {
            return EngineServiceResult<WorkflowInstanceDetailDto>.Fail(
                EngineFailureReason.NotFound,
                "Active workflow definition not found.");
        }

        var publishedVersion = definition.Versions.LatestPublished();

        if (publishedVersion is null)
        {
            return EngineServiceResult<WorkflowInstanceDetailDto>.Fail(
                EngineFailureReason.Conflict,
                $"Workflow '{definition.Code}' does not have a published version.");
        }

        var startStep = publishedVersion.Steps
            .OfStepType(WorkflowStepType.Start)
            .FirstOrDefault();
        if (startStep is null)
        {
            return EngineServiceResult<WorkflowInstanceDetailDto>.Fail(
                EngineFailureReason.ValidationError,
                $"Published version {publishedVersion.VersionNumber} does not define a Start step.");
        }

        var startFormFields = FormPayloadValidator.ExtractStartFormFields(publishedVersion);
        var startValidationErrors = FormPayloadValidator.ValidatePayloadAgainstFormFields(inputJson, startFormFields);
        if (startValidationErrors.Count > 0)
        {
            return EngineServiceResult<WorkflowInstanceDetailDto>.Fail(
                EngineFailureReason.ValidationError,
                string.Join(" ", startValidationErrors));
        }

        var stepsById = publishedVersion.Steps.ToDictionary(s => s.Id);
        var outgoingByStepId = publishedVersion.Transitions
            .GroupBy(t => t.FromStepId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<WorkflowTransition>)g.ToList());

        var executedSteps = new List<StepExecution>();
        var auditEvents = new List<WorkflowEventLog>();
        WorkflowInstance instance = null!;
        var combinedAttachmentIds = CombineAttachmentIds(request.AttachmentIds, inputJson, startFormFields);
        EngineServiceResult<WorkflowInstanceDetailDto>? attachmentFailure = null;

        try
        {
            await store.ExecuteInTransactionAsync(async ct =>
            {
                var now = DateTimeOffset.UtcNow;

            instance = new WorkflowInstance
            {
                Id = Guid.NewGuid(),
                WorkflowDefinitionId = definition.Id,
                WorkflowVersionId = publishedVersion.Id,
                CurrentStepId = startStep.Id,
                CorrelationKey = string.IsNullOrWhiteSpace(request.CorrelationKey) ? null : request.CorrelationKey.Trim(),
                Status = WorkflowInstanceStatus.Pending,
                Priority = request.Priority,
                StartedByUserId = actorUserId,
                InputPayloadJson = inputJson,
                ContextDataJson = inputJson,
                CreatedAtUtc = now,
                LastUpdatedAtUtc = now,
                DueAtUtc = publishedVersion.DefaultSlaMinutes.HasValue
                    ? now.AddMinutes(publishedVersion.DefaultSlaMinutes.Value)
                    : null
            };
            store.AddInstance(instance);

            AddAuditLog(auditEvents, instance, definition.Id, actorUserId, WorkflowEventType.InstanceCreated,
                stepKey: startStep.StepKey,
                summary: $"Workflow instance created for '{definition.Code}' v{publishedVersion.VersionNumber}.",
                details: new { correlationKey = instance.CorrelationKey, priority = instance.Priority.ToString() },
                occurredAt: now);

            instance.Status = WorkflowInstanceStatus.Running;
            instance.StartedAtUtc = now;
            instance.LastUpdatedAtUtc = now;

            AddAuditLog(auditEvents, instance, definition.Id, actorUserId, WorkflowEventType.InstanceStarted,
                stepKey: startStep.StepKey,
                summary: $"Workflow execution started at step '{startStep.StepKey}'.",
                occurredAt: now);

            ExecuteLoop(
                instance,
                definition.Id,
                startStep,
                actorUserId,
                stepsById,
                outgoingByStepId,
                new Dictionary<Guid, int>(),
                executedSteps,
                auditEvents,
                directRejectionOutcome: false);

            await store.SaveChangesAsync(ct);

                if (attachmentService is not null && combinedAttachmentIds.Count > 0)
                {
                    var attachResult = await attachmentService.AttachTemporaryFilesAsync(
                        instance.Id, combinedAttachmentIds, 1, actorUserId, ct);
                    if (!attachResult.Succeeded)
                    {
                        attachmentFailure = EngineServiceResult<WorkflowInstanceDetailDto>.Fail(
                            attachResult.FailureReason,
                            attachResult.ErrorMessage!);
                        throw new AttachmentBindingAbortException();
                    }
                }
            }, cancellationToken);
        }
        catch (AttachmentBindingAbortException) when (attachmentFailure is not null)
        {
            return attachmentFailure;
        }

        if (notificationService is not null)
        {
            await notificationService.TryEnqueuePostExecutionNotificationsAsync(instance.Id, cancellationToken);
        }

        logger.LogInformation(
            "Workflow instance {InstanceId} for '{Code}' v{Version} reached status {Status}.",
            instance.Id, definition.Code, publishedVersion.VersionNumber, instance.Status);

        var detail = BuildDetailDto(instance, definition, publishedVersion, stepsById, executedSteps, auditEvents);
        return EngineServiceResult<WorkflowInstanceDetailDto>.Success(detail);
    }

    public void ResumeAfterHumanStep(
        WorkflowInstance instance,
        WorkflowVersion version,
        WorkflowStep completedHumanStep,
        StepExecution completedStepExecution,
        TransitionTriggerType triggerType,
        Guid? actorUserId,
        string? outcomeComment = null)
    {
        var stepsById = version.Steps.ToDictionary(s => s.Id);
        var outgoingByStepId = version.Transitions
            .GroupBy(t => t.FromStepId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<WorkflowTransition>)g.ToList());

        var attemptCounts = instance.StepExecutions
            .GroupBy(se => se.WorkflowStepId)
            .ToDictionary(g => g.Key, g => g.Max(se => se.AttemptNumber));

        var auditEvents = new List<WorkflowEventLog>();
        var executedSteps = new List<StepExecution>();
        var outgoing = outgoingByStepId.GetValueOrDefault(completedHumanStep.Id) ?? Array.Empty<WorkflowTransition>();

        WorkflowTransition? nextTransition;
        try
        {
            nextTransition = transitionResolver.ResolveTriggeredTransition(
                outgoing,
                triggerType,
                instance.InputPayloadJson,
                instance.ContextDataJson);
        }
        catch (ConditionEvaluationException ex)
        {
            MarkStepAndInstanceFailed(
                instance,
                instance.WorkflowDefinitionId,
                completedStepExecution,
                completedHumanStep,
                actorUserId,
                auditEvents,
                $"Condition evaluation failed on {triggerType} transition from '{completedHumanStep.StepKey}': {ex.Message}");
            return;
        }

        var now = DateTimeOffset.UtcNow;

        if (nextTransition is null)
        {
            if (triggerType == TransitionTriggerType.OnRejected)
            {
                instance.Status = WorkflowInstanceStatus.Rejected;
                instance.CurrentStepId = completedHumanStep.Id;
                instance.CompletedAtUtc = now;
                instance.LastUpdatedAtUtc = now;
                instance.OutcomeReason = string.IsNullOrWhiteSpace(outcomeComment)
                    ? $"Rejected at step '{completedHumanStep.StepKey}'."
                    : outcomeComment.Trim();

                AddAuditLog(auditEvents, instance, instance.WorkflowDefinitionId, actorUserId,
                    WorkflowEventType.InstanceRejected,
                    stepKey: completedHumanStep.StepKey,
                    summary: instance.OutcomeReason,
                    occurredAt: now);
                return;
            }

            instance.Status = WorkflowInstanceStatus.Failed;
            instance.CurrentStepId = completedHumanStep.Id;
            instance.CompletedAtUtc = now;
            instance.LastUpdatedAtUtc = now;
            instance.OutcomeReason = $"No {triggerType} transition found from step '{completedHumanStep.StepKey}'.";

            AddAuditLog(auditEvents, instance, instance.WorkflowDefinitionId, actorUserId,
                WorkflowEventType.InstanceFailed,
                stepKey: completedHumanStep.StepKey,
                summary: instance.OutcomeReason,
                occurredAt: now);
            return;
        }

        if (!stepsById.TryGetValue(nextTransition.ToStepId, out var nextStep))
        {
            MarkStepAndInstanceFailed(
                instance,
                instance.WorkflowDefinitionId,
                completedStepExecution,
                completedHumanStep,
                actorUserId,
                auditEvents,
                $"Transition '{nextTransition.Id}' targets missing step '{nextTransition.ToStepId}'.");
            return;
        }

        completedStepExecution.TakenTransitionId = nextTransition.Id;

        AddAuditLog(auditEvents, instance, instance.WorkflowDefinitionId, actorUserId,
            WorkflowEventType.TransitionEvaluated,
            stepExecutionId: completedStepExecution.Id,
            stepKey: completedHumanStep.StepKey,
            fromStepKey: completedHumanStep.StepKey,
            toStepKey: nextStep.StepKey,
            summary: $"Transitioned from '{completedHumanStep.StepKey}' to '{nextStep.StepKey}' via {nextTransition.TriggerType}.",
            details: new
            {
                transitionId = nextTransition.Id,
                triggerType = nextTransition.TriggerType.ToString(),
                condition = nextTransition.ConditionExpression,
                isDefault = nextTransition.IsDefault
            },
            occurredAt: now);

        instance.Status = WorkflowInstanceStatus.Running;
        instance.CurrentStepId = nextStep.Id;
        instance.LastUpdatedAtUtc = now;

        ExecuteLoop(
            instance,
            instance.WorkflowDefinitionId,
            nextStep,
            actorUserId,
            stepsById,
            outgoingByStepId,
            attemptCounts,
            executedSteps,
            auditEvents,
            directRejectionOutcome: triggerType == TransitionTriggerType.OnRejected,
            rejectionReason: outcomeComment);
    }

    public async Task<IReadOnlyList<WorkflowInstanceSummaryDto>> GetInstancesAsync(
        Guid actorUserId,
        string actorRole,
        CancellationToken cancellationToken = default)
    {
        Guid? actorRoleId = null;
        if (string.Equals(actorRole, SystemRoles.Approver, StringComparison.OrdinalIgnoreCase))
        {
            actorRoleId = await store.GetUserRoleIdAsync(actorUserId, cancellationToken);
        }

        return await store.GetAccessibleInstancesAsync(actorUserId, actorRole, actorRoleId, cancellationToken);
    }

    public async Task<EngineServiceResult<WorkflowInstanceDetailDto>> GetInstanceByIdAsync(
        Guid instanceId,
        Guid actorUserId,
        string actorRole,
        CancellationToken cancellationToken = default)
    {
        var record = await store.GetInstanceWithDetailsAsync(instanceId, cancellationToken);
        if (record is null)
        {
            return EngineServiceResult<WorkflowInstanceDetailDto>.Fail(
                EngineFailureReason.NotFound,
                "Workflow instance not found.");
        }

        var canAccess = await CanAccessInstanceAsync(record, actorUserId, actorRole, cancellationToken);
        if (!canAccess)
        {
            return EngineServiceResult<WorkflowInstanceDetailDto>.Fail(
                EngineFailureReason.Forbidden,
                "You do not have permission to view this workflow instance.");
        }

        return EngineServiceResult<WorkflowInstanceDetailDto>.Success(record.Detail);
    }

    public async Task<EngineServiceResult<RevisionContextDto>> GetRevisionContextAsync(
        Guid instanceId,
        Guid actorUserId,
        CancellationToken cancellationToken = default)
    {
        var instance = await store.GetInstanceForRevisionReadAsync(instanceId, cancellationToken);
        if (instance is null)
        {
            return EngineServiceResult<RevisionContextDto>.Fail(
                EngineFailureReason.NotFound,
                $"Workflow instance '{instanceId}' was not found.");
        }

        if (instance.StartedByUserId != actorUserId)
        {
            return EngineServiceResult<RevisionContextDto>.Fail(
                EngineFailureReason.Forbidden,
                "Only the employee who submitted this workflow instance can access revision details.");
        }

        if (instance.Status != WorkflowInstanceStatus.WaitingForRevision)
        {
            return EngineServiceResult<RevisionContextDto>.Fail(
                EngineFailureReason.Conflict,
                $"Workflow instance '{instanceId}' is in status '{instance.Status}' and is not waiting for employee revision.");
        }

        var formFields = FormPayloadValidator.ExtractStartFormFields(instance.WorkflowVersion);
        var context = new RevisionContextDto(
            instance.Id,
            instance.WorkflowDefinitionId,
            instance.WorkflowDefinition.Code,
            instance.WorkflowDefinition.Name,
            instance.WorkflowVersion.VersionNumber,
            instance.CorrelationKey,
            instance.Priority,
            instance.Status,
            instance.CurrentStep?.StepKey,
            instance.CurrentStep?.Name,
            instance.OutcomeReason,
            instance.InputPayloadJson,
            formFields,
            instance.DueAtUtc,
            instance.LastUpdatedAtUtc);

        return EngineServiceResult<RevisionContextDto>.Success(context);
    }

    public async Task<EngineServiceResult<WorkflowInstanceDetailDto>> ReviseAndResubmitAsync(
        Guid instanceId,
        ReviseWorkflowInstanceRequest request,
        Guid actorUserId,
        CancellationToken cancellationToken = default)
    {
        if (!TryNormalizeJsonInputs(request.InputPayload, request.InputPayloadJson, out var revisedJson, out var jsonError))
        {
            return EngineServiceResult<WorkflowInstanceDetailDto>.Fail(
                EngineFailureReason.ValidationError,
                jsonError!);
        }

        EngineServiceResult<WorkflowInstanceDetailDto>? earlyFailure = null;
        string? workflowCode = null;
        int? versionNumber = null;
        WorkflowInstanceStatus? finalStatus = null;

        try
        {
            await store.ExecuteInTransactionAsync(async ct =>
        {
            var instance = await store.GetTrackedInstanceForRevisionAsync(instanceId, ct);
            if (instance is null)
            {
                earlyFailure = EngineServiceResult<WorkflowInstanceDetailDto>.Fail(
                    EngineFailureReason.NotFound,
                    $"Workflow instance '{instanceId}' was not found.");
                return;
            }

            if (instance.StartedByUserId != actorUserId)
            {
                earlyFailure = EngineServiceResult<WorkflowInstanceDetailDto>.Fail(
                    EngineFailureReason.Forbidden,
                    "Only the employee who submitted this workflow instance can revise and resubmit it.");
                return;
            }

            if (instance.Status != WorkflowInstanceStatus.WaitingForRevision)
            {
                earlyFailure = EngineServiceResult<WorkflowInstanceDetailDto>.Fail(
                    EngineFailureReason.Conflict,
                    $"Workflow instance '{instanceId}' cannot be revised because its status is '{instance.Status}'.");
                return;
            }

            var version = instance.WorkflowVersion;
            var currentStep = instance.CurrentStepId.HasValue
                ? version.Steps.FirstOrDefault(s => s.Id == instance.CurrentStepId.Value)
                : null;

            if (currentStep is null || currentStep.StepType != WorkflowStepType.EmployeeRevision)
            {
                earlyFailure = EngineServiceResult<WorkflowInstanceDetailDto>.Fail(
                    EngineFailureReason.Conflict,
                    "Workflow instance is not paused at an EmployeeRevision step.");
                return;
            }

            var waitingStepExecution = instance.StepExecutions
                .ForStep(currentStep.Id)
                .WithStatus(StepExecutionStatus.WaitingForRevision)
                .LatestAttempt();

            if (waitingStepExecution is null)
            {
                earlyFailure = EngineServiceResult<WorkflowInstanceDetailDto>.Fail(
                    EngineFailureReason.Conflict,
                    $"No waiting StepExecution was found for EmployeeRevision step '{currentStep.StepKey}'.");
                return;
            }

            var effectiveRevisedJson = revisedJson ?? instance.InputPayloadJson;
            var formFields = FormPayloadValidator.ExtractStartFormFields(version);
            var validationErrors = FormPayloadValidator.ValidatePayloadAgainstFormFields(effectiveRevisedJson, formFields);
            if (validationErrors.Count > 0)
            {
                earlyFailure = EngineServiceResult<WorkflowInstanceDetailDto>.Fail(
                    EngineFailureReason.ValidationError,
                    string.Join(" ", validationErrors));
                return;
            }

            var now = DateTimeOffset.UtcNow;
            var changedFields = FormPayloadValidator.ComputeChangedFieldNames(
                instance.InputPayloadJson,
                effectiveRevisedJson);
            var revisionComment = string.IsNullOrWhiteSpace(request.RevisionComment)
                ? null
                : request.RevisionComment.Trim();

            instance.InputPayloadJson = effectiveRevisedJson;
            instance.ContextDataJson = effectiveRevisedJson;
            instance.OutcomeReason = null;
            instance.Status = WorkflowInstanceStatus.Running;
            instance.LastUpdatedAtUtc = now;

            waitingStepExecution.Status = StepExecutionStatus.Completed;
            waitingStepExecution.ExecutedByUserId = actorUserId;
            waitingStepExecution.OutputDataJson = JsonSerializer.Serialize(new
            {
                changedFields,
                changedCount = changedFields.Count,
                hasComment = revisionComment is not null,
                resubmittedAtUtc = now
            });
            waitingStepExecution.CompletedAtUtc = now;
            waitingStepExecution.DurationMs = Math.Max(0, (long)(now - waitingStepExecution.StartedAtUtc).TotalMilliseconds);

            var auditEvents = new List<WorkflowEventLog>();
            var executedSteps = new List<StepExecution>();

            // Never persist complete form payloads inside audit logs; store metadata & changed field names only.
            AddAuditLog(auditEvents, instance, instance.WorkflowDefinitionId, actorUserId,
                WorkflowEventType.RevisionSubmitted,
                stepExecutionId: waitingStepExecution.Id,
                stepKey: currentStep.StepKey,
                summary: $"Employee submitted revision at step '{currentStep.StepKey}' ({changedFields.Count} field(s) updated).",
                details: new
                {
                    stepKey = currentStep.StepKey,
                    attemptNumber = waitingStepExecution.AttemptNumber,
                    changedFields,
                    changedCount = changedFields.Count,
                    revisionComment
                },
                occurredAt: now);

            AddAuditLog(auditEvents, instance, instance.WorkflowDefinitionId, actorUserId,
                WorkflowEventType.StepCompleted,
                stepExecutionId: waitingStepExecution.Id,
                stepKey: currentStep.StepKey,
                summary: $"Completed EmployeeRevision step '{currentStep.StepKey}'.",
                details: new
                {
                    stepType = currentStep.StepType.ToString(),
                    attemptNumber = waitingStepExecution.AttemptNumber,
                    durationMs = waitingStepExecution.DurationMs
                },
                occurredAt: now);

            var stepsById = version.Steps.ToDictionary(s => s.Id);
            var outgoingByStepId = version.Transitions
                .GroupBy(t => t.FromStepId)
                .ToDictionary(g => g.Key, g => (IReadOnlyList<WorkflowTransition>)g.ToList());

            var attemptCounts = instance.StepExecutions
                .GroupBy(se => se.WorkflowStepId)
                .ToDictionary(g => g.Key, g => g.Max(se => se.AttemptNumber));

            var outgoing = outgoingByStepId.GetValueOrDefault(currentStep.Id) ?? Array.Empty<WorkflowTransition>();
            WorkflowTransition? nextTransition;
            try
            {
                nextTransition = transitionResolver.ResolveNextTransition(
                    outgoing,
                    instance.InputPayloadJson,
                    instance.ContextDataJson);
            }
            catch (ConditionEvaluationException ex)
            {
                MarkStepAndInstanceFailed(
                    instance,
                    instance.WorkflowDefinitionId,
                    waitingStepExecution,
                    currentStep,
                    actorUserId,
                    auditEvents,
                    $"Condition evaluation failed on transition from '{currentStep.StepKey}': {ex.Message}");
                await store.SaveChangesAsync(ct);
                return;
            }

            if (nextTransition is null)
            {
                MarkStepAndInstanceFailed(
                    instance,
                    instance.WorkflowDefinitionId,
                    waitingStepExecution,
                    currentStep,
                    actorUserId,
                    auditEvents,
                    $"No outgoing transition resolved from EmployeeRevision step '{currentStep.StepKey}'.");
                await store.SaveChangesAsync(ct);
                return;
            }

            if (!stepsById.TryGetValue(nextTransition.ToStepId, out var nextStep))
            {
                MarkStepAndInstanceFailed(
                    instance,
                    instance.WorkflowDefinitionId,
                    waitingStepExecution,
                    currentStep,
                    actorUserId,
                    auditEvents,
                    $"Transition '{nextTransition.Id}' targets missing step '{nextTransition.ToStepId}'.");
                await store.SaveChangesAsync(ct);
                return;
            }

            waitingStepExecution.TakenTransitionId = nextTransition.Id;

            AddAuditLog(auditEvents, instance, instance.WorkflowDefinitionId, actorUserId,
                WorkflowEventType.TransitionEvaluated,
                stepExecutionId: waitingStepExecution.Id,
                stepKey: currentStep.StepKey,
                fromStepKey: currentStep.StepKey,
                toStepKey: nextStep.StepKey,
                summary: $"Transitioned from '{currentStep.StepKey}' to '{nextStep.StepKey}' via {nextTransition.TriggerType}.",
                details: new
                {
                    transitionId = nextTransition.Id,
                    triggerType = nextTransition.TriggerType.ToString(),
                    condition = nextTransition.ConditionExpression,
                    isDefault = nextTransition.IsDefault
                },
                occurredAt: now);

            AddAuditLog(auditEvents, instance, instance.WorkflowDefinitionId, actorUserId,
                WorkflowEventType.WorkflowResumed,
                stepExecutionId: waitingStepExecution.Id,
                stepKey: currentStep.StepKey,
                fromStepKey: currentStep.StepKey,
                toStepKey: nextStep.StepKey,
                summary: $"Workflow instance resumed after employee revision from '{currentStep.StepKey}' to '{nextStep.StepKey}'.",
                details: new
                {
                    resumedFromStepKey = currentStep.StepKey,
                    resumedToStepKey = nextStep.StepKey,
                    changedFields,
                    changedCount = changedFields.Count
                },
                occurredAt: now);

            ExecuteLoop(
                instance,
                instance.WorkflowDefinitionId,
                nextStep,
                actorUserId,
                stepsById,
                outgoingByStepId,
                attemptCounts,
                executedSteps,
                auditEvents,
                directRejectionOutcome: false);

            await store.SaveChangesAsync(ct);

            var combinedAttachmentIds = CombineAttachmentIds(request.AttachmentIds, effectiveRevisedJson, formFields);
            if (attachmentService is not null && combinedAttachmentIds.Count > 0)
            {
                var attachResult = await attachmentService.AttachTemporaryFilesAsync(
                    instance.Id, combinedAttachmentIds, waitingStepExecution.AttemptNumber + 1, actorUserId, ct);
                if (!attachResult.Succeeded)
                {
                    earlyFailure = EngineServiceResult<WorkflowInstanceDetailDto>.Fail(
                        attachResult.FailureReason,
                        attachResult.ErrorMessage!);
                    throw new AttachmentBindingAbortException();
                }
            }

                workflowCode = instance.WorkflowDefinition.Code;
                versionNumber = version.VersionNumber;
                finalStatus = instance.Status;
            }, cancellationToken);
        }
        catch (AttachmentBindingAbortException) when (earlyFailure is not null)
        {
            return earlyFailure;
        }
        catch (Exception ex) when (ConcurrencyConflictClassifier.IsWorkflowConcurrencyConflict(ex))
        {
            logger.LogWarning(ex, "Concurrent modification detected while revising workflow instance {InstanceId}.", instanceId);
            return EngineServiceResult<WorkflowInstanceDetailDto>.Fail(
                EngineFailureReason.Conflict,
                "This workflow instance was revised or updated concurrently. Refresh and check its current status.");
        }

        if (earlyFailure is not null)
        {
            return earlyFailure;
        }

        if (notificationService is not null)
        {
            await notificationService.TryEnqueuePostExecutionNotificationsAsync(instanceId, cancellationToken);
        }

        if (workflowCode is not null)
        {
            logger.LogInformation(
                "Workflow instance {InstanceId} for '{Code}' v{Version} resumed after revision and reached status {Status}.",
                instanceId, workflowCode, versionNumber, finalStatus);
        }

        var updatedRecord = await store.GetInstanceWithDetailsAsync(instanceId, cancellationToken);
        if (updatedRecord is null)
        {
            return EngineServiceResult<WorkflowInstanceDetailDto>.Fail(
                EngineFailureReason.NotFound,
                $"Workflow instance '{instanceId}' was not found after revision.");
        }

        return EngineServiceResult<WorkflowInstanceDetailDto>.Success(updatedRecord.Detail);
    }

    private void ExecuteLoop(
        WorkflowInstance instance,
        Guid definitionId,
        WorkflowStep initialStep,
        Guid? actorUserId,
        IReadOnlyDictionary<Guid, WorkflowStep> stepsById,
        IReadOnlyDictionary<Guid, IReadOnlyList<WorkflowTransition>> outgoingByStepId,
        Dictionary<Guid, int> stepAttemptCounts,
        List<StepExecution> executedSteps,
        List<WorkflowEventLog> auditEvents,
        bool directRejectionOutcome,
        string? rejectionReason = null)
    {
        var stepsExecuted = 0;
        WorkflowStep? currentStep = initialStep;

        while (currentStep is not null)
        {
            if (stepsExecuted >= _maxStepsPerExecution)
            {
                var failTime = DateTimeOffset.UtcNow;
                instance.Status = WorkflowInstanceStatus.Failed;
                instance.CurrentStepId = currentStep.Id;
                instance.CompletedAtUtc = failTime;
                instance.LastUpdatedAtUtc = failTime;
                instance.OutcomeReason =
                    $"Execution halted after reaching maximum step limit ({_maxStepsPerExecution}) to prevent an infinite loop.";

                AddAuditLog(auditEvents, instance, definitionId, actorUserId, WorkflowEventType.InstanceFailed,
                    stepKey: currentStep.StepKey,
                    summary: instance.OutcomeReason,
                    details: new { maxSteps = _maxStepsPerExecution, stepsExecuted },
                    occurredAt: failTime);
                break;
            }

            stepsExecuted++;
            var attempt = stepAttemptCounts.GetValueOrDefault(currentStep.Id, 0) + 1;
            stepAttemptCounts[currentStep.Id] = attempt;

            var stepStart = DateTimeOffset.UtcNow;
            var stopwatch = Stopwatch.StartNew();

            var stepExecution = new StepExecution
            {
                Id = Guid.NewGuid(),
                WorkflowInstanceId = instance.Id,
                WorkflowStepId = currentStep.Id,
                AttemptNumber = attempt,
                Status = StepExecutionStatus.InProgress,
                ExecutedByUserId = actorUserId,
                InputDataJson = instance.ContextDataJson ?? instance.InputPayloadJson,
                StartedAtUtc = stepStart
            };

            store.AddStepExecution(stepExecution);
            executedSteps.Add(stepExecution);

            AddAuditLog(auditEvents, instance, definitionId, actorUserId, WorkflowEventType.StepEntered,
                stepExecutionId: stepExecution.Id,
                stepKey: currentStep.StepKey,
                summary: $"Entered step '{currentStep.StepKey}' ({currentStep.StepType}), attempt {attempt}.",
                occurredAt: stepStart);

            if (currentStep.StepType == WorkflowStepType.HumanApproval)
            {
                var pauseTime = DateTimeOffset.UtcNow;
                stepExecution.Status = StepExecutionStatus.WaitingForHuman;
                instance.Status = WorkflowInstanceStatus.WaitingForApproval;
                instance.CurrentStepId = currentStep.Id;
                instance.LastUpdatedAtUtc = pauseTime;

                var humanTask = new HumanTask
                {
                    Id = Guid.NewGuid(),
                    WorkflowInstanceId = instance.Id,
                    StepExecutionId = stepExecution.Id,
                    Title = currentStep.Name,
                    Instructions = currentStep.Description,
                    Status = HumanTaskStatus.Pending,
                    AssignedRoleId = currentStep.AssignedRoleId,
                    CreatedAtUtc = pauseTime,
                    DueAtUtc = currentStep.SlaMinutes.HasValue
                        ? pauseTime.AddMinutes(currentStep.SlaMinutes.Value)
                        : null
                };
                store.AddHumanTask(humanTask);

                AddAuditLog(auditEvents, instance, definitionId, actorUserId, WorkflowEventType.TaskAssigned,
                    stepExecutionId: stepExecution.Id,
                    humanTaskId: humanTask.Id,
                    stepKey: currentStep.StepKey,
                    summary: $"Paused at human approval step '{currentStep.StepKey}'; task '{humanTask.Title}' assigned.",
                    details: new { assignedRoleId = humanTask.AssignedRoleId, dueAtUtc = humanTask.DueAtUtc },
                    occurredAt: pauseTime);
                break;
            }

            if (currentStep.StepType == WorkflowStepType.EmployeeRevision)
            {
                var pauseTime = DateTimeOffset.UtcNow;
                var normalizedNotes = string.IsNullOrWhiteSpace(rejectionReason)
                    ? null
                    : rejectionReason.Trim();

                stepExecution.Status = StepExecutionStatus.WaitingForRevision;
                stepExecution.OutputDataJson = BuildStepOutputJson(currentStep, "Paused waiting for employee revision.");

                instance.Status = WorkflowInstanceStatus.WaitingForRevision;
                instance.CurrentStepId = currentStep.Id;
                if (normalizedNotes is not null)
                {
                    instance.OutcomeReason = normalizedNotes;
                }
                instance.LastUpdatedAtUtc = pauseTime;

                AddAuditLog(auditEvents, instance, definitionId, actorUserId, WorkflowEventType.RevisionRequested,
                    stepExecutionId: stepExecution.Id,
                    stepKey: currentStep.StepKey,
                    summary: $"Paused at employee revision step '{currentStep.StepKey}'; awaiting submitter revision.",
                    details: new
                    {
                        stepKey = currentStep.StepKey,
                        attemptNumber = attempt,
                        revisionNotes = normalizedNotes
                    },
                    occurredAt: pauseTime);
                break;
            }

            if (currentStep.StepType == WorkflowStepType.End)
            {
                stopwatch.Stop();
                var endTime = DateTimeOffset.UtcNow;
                stepExecution.Status = StepExecutionStatus.Completed;
                stepExecution.OutputDataJson = BuildStepOutputJson(currentStep, "Workflow terminal step reached.");
                stepExecution.CompletedAtUtc = endTime;
                stepExecution.DurationMs = stopwatch.ElapsedMilliseconds;

                AddAuditLog(auditEvents, instance, definitionId, actorUserId, WorkflowEventType.StepCompleted,
                    stepExecutionId: stepExecution.Id,
                    stepKey: currentStep.StepKey,
                    summary: $"Completed terminal step '{currentStep.StepKey}'.",
                    occurredAt: endTime);

                if (directRejectionOutcome)
                {
                    instance.Status = WorkflowInstanceStatus.Rejected;
                    instance.OutcomeReason = string.IsNullOrWhiteSpace(rejectionReason)
                        ? $"Rejected at terminal step '{currentStep.StepKey}'."
                        : rejectionReason.Trim();
                }
                else
                {
                    instance.Status = WorkflowInstanceStatus.Completed;
                    instance.OutcomeReason = $"Completed at step '{currentStep.StepKey}'.";
                }

                instance.CurrentStepId = currentStep.Id;
                instance.CompletedAtUtc = endTime;
                instance.LastUpdatedAtUtc = endTime;

                AddAuditLog(auditEvents, instance, definitionId, actorUserId,
                    directRejectionOutcome ? WorkflowEventType.InstanceRejected : WorkflowEventType.InstanceCompleted,
                    stepKey: currentStep.StepKey,
                    summary: instance.OutcomeReason,
                    occurredAt: endTime);
                break;
            }

            // Entering a non-terminal automated/decision/notification step resets directRejectionOutcome (rework path).
            directRejectionOutcome = false;

            var outputSummary = ExecuteAutomatedStep(currentStep);
            stopwatch.Stop();
            var stepCompleteTime = DateTimeOffset.UtcNow;

            stepExecution.Status = StepExecutionStatus.Completed;
            stepExecution.OutputDataJson = BuildStepOutputJson(currentStep, outputSummary);
            stepExecution.CompletedAtUtc = stepCompleteTime;
            stepExecution.DurationMs = stopwatch.ElapsedMilliseconds;

            AddAuditLog(auditEvents, instance, definitionId, actorUserId, WorkflowEventType.StepCompleted,
                stepExecutionId: stepExecution.Id,
                stepKey: currentStep.StepKey,
                summary: $"Completed step '{currentStep.StepKey}' ({currentStep.StepType}).",
                occurredAt: stepCompleteTime);

            var outgoing = outgoingByStepId.GetValueOrDefault(currentStep.Id) ?? Array.Empty<WorkflowTransition>();
            WorkflowTransition? nextTransition;
            try
            {
                nextTransition = transitionResolver.ResolveNextTransition(
                    outgoing,
                    instance.InputPayloadJson,
                    instance.ContextDataJson);
            }
            catch (ConditionEvaluationException ex)
            {
                MarkStepAndInstanceFailed(
                    instance, definitionId, stepExecution, currentStep, actorUserId, auditEvents,
                    $"Condition evaluation failed at step '{currentStep.StepKey}': {ex.Message}");
                break;
            }

            if (nextTransition is null)
            {
                MarkStepAndInstanceFailed(
                    instance, definitionId, stepExecution, currentStep, actorUserId, auditEvents,
                    $"No matching outgoing transition found from step '{currentStep.StepKey}'.");
                break;
            }

            if (!stepsById.TryGetValue(nextTransition.ToStepId, out var nextStep))
            {
                MarkStepAndInstanceFailed(
                    instance, definitionId, stepExecution, currentStep, actorUserId, auditEvents,
                    $"Transition '{nextTransition.Id}' targets missing step '{nextTransition.ToStepId}'.");
                break;
            }

            stepExecution.TakenTransitionId = nextTransition.Id;

            var transitionTime = DateTimeOffset.UtcNow;
            AddAuditLog(auditEvents, instance, definitionId, actorUserId, WorkflowEventType.TransitionEvaluated,
                stepExecutionId: stepExecution.Id,
                stepKey: currentStep.StepKey,
                fromStepKey: currentStep.StepKey,
                toStepKey: nextStep.StepKey,
                summary: $"Transitioned from '{currentStep.StepKey}' to '{nextStep.StepKey}' via {nextTransition.TriggerType}.",
                details: new
                {
                    transitionId = nextTransition.Id,
                    triggerType = nextTransition.TriggerType.ToString(),
                    condition = nextTransition.ConditionExpression,
                    isDefault = nextTransition.IsDefault
                },
                occurredAt: transitionTime);

            instance.CurrentStepId = nextStep.Id;
            instance.LastUpdatedAtUtc = transitionTime;
            currentStep = nextStep;
        }
    }

    private async Task<bool> CanAccessInstanceAsync(
        InstanceAccessRecord record,
        Guid actorUserId,
        string actorRole,
        CancellationToken cancellationToken)
    {
        if (string.Equals(actorRole, SystemRoles.Admin, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (record.Detail.StartedByUserId == actorUserId)
        {
            return true;
        }

        if (!string.Equals(actorRole, SystemRoles.Approver, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var actorRoleId = await store.GetUserRoleIdAsync(actorUserId, cancellationToken);
        return record.TaskAssignments.Any(t =>
            t.AssignedToUserId == actorUserId ||
            t.CompletedByUserId == actorUserId ||
            (t.AssignedToUserId is null && actorRoleId.HasValue && t.AssignedRoleId == actorRoleId.Value));
    }

    private void MarkStepAndInstanceFailed(
        WorkflowInstance instance,
        Guid definitionId,
        StepExecution stepExecution,
        WorkflowStep currentStep,
        Guid? actorUserId,
        List<WorkflowEventLog> auditEvents,
        string errorMessage)
    {
        var failTime = DateTimeOffset.UtcNow;

        stepExecution.Status = StepExecutionStatus.Failed;
        stepExecution.ErrorMessage = errorMessage;
        stepExecution.CompletedAtUtc = failTime;
        stepExecution.DurationMs = Math.Max(0, (long)(failTime - stepExecution.StartedAtUtc).TotalMilliseconds);

        AddAuditLog(auditEvents, instance, definitionId, actorUserId, WorkflowEventType.StepFailed,
            stepExecutionId: stepExecution.Id,
            stepKey: currentStep.StepKey,
            summary: errorMessage,
            occurredAt: failTime);

        instance.Status = WorkflowInstanceStatus.Failed;
        instance.CurrentStepId = currentStep.Id;
        instance.OutcomeReason = errorMessage;
        instance.CompletedAtUtc = failTime;
        instance.LastUpdatedAtUtc = failTime;

        AddAuditLog(auditEvents, instance, definitionId, actorUserId, WorkflowEventType.InstanceFailed,
            stepKey: currentStep.StepKey,
            summary: errorMessage,
            occurredAt: failTime);
    }

    private void AddAuditLog(
        List<WorkflowEventLog> auditEvents,
        WorkflowInstance instance,
        Guid definitionId,
        Guid? actorUserId,
        WorkflowEventType eventType,
        string summary,
        Guid? stepExecutionId = null,
        Guid? humanTaskId = null,
        string? stepKey = null,
        string? fromStepKey = null,
        string? toStepKey = null,
        object? details = null,
        DateTimeOffset? occurredAt = null)
    {
        var timestamp = occurredAt ?? DateTimeOffset.UtcNow;
        var entry = new WorkflowEventLog
        {
            Id = Guid.NewGuid(),
            WorkflowInstanceId = instance.Id,
            WorkflowDefinitionId = definitionId,
            StepExecutionId = stepExecutionId,
            HumanTaskId = humanTaskId,
            ActorUserId = actorUserId,
            EventType = eventType,
            StepKey = stepKey,
            FromStepKey = fromStepKey,
            ToStepKey = toStepKey,
            Summary = summary,
            DetailsJson = details is null ? null : JsonSerializer.Serialize(details),
            OccurredAtUtc = timestamp,
            RecordedAtUtc = DateTimeOffset.UtcNow
        };

        store.AddEventLog(entry);
        auditEvents.Add(entry);
    }

    private static string ExecuteAutomatedStep(WorkflowStep step) => step.StepType switch
    {
        WorkflowStepType.Start => "Workflow entry initialized.",
        WorkflowStepType.Decision => "Decision gateway evaluated.",
        WorkflowStepType.Notification => $"Notification step '{step.Name}' processed.",
        WorkflowStepType.AutomatedTask => $"Automated task '{step.Name}' executed.",
        _ => $"Step '{step.Name}' executed."
    };

    private static string BuildStepOutputJson(WorkflowStep step, string message) =>
        JsonSerializer.Serialize(new
        {
            stepKey = step.StepKey,
            stepType = step.StepType.ToString(),
            message,
            executedAtUtc = DateTimeOffset.UtcNow
        });

    private static bool TryNormalizeInputJson(
        StartWorkflowInstanceRequest request,
        out string? normalizedJson,
        out string? error) =>
        TryNormalizeJsonInputs(request.InputPayload, request.InputPayloadJson, out normalizedJson, out error);

    private static bool TryNormalizeJsonInputs(
        JsonElement? inputPayload,
        string? inputPayloadJson,
        out string? normalizedJson,
        out string? error)
    {
        if (inputPayload.HasValue && inputPayload.Value.ValueKind != JsonValueKind.Undefined)
        {
            normalizedJson = inputPayload.Value.GetRawText();
            error = null;
            return true;
        }

        if (string.IsNullOrWhiteSpace(inputPayloadJson))
        {
            normalizedJson = null;
            error = null;
            return true;
        }

        try
        {
            using var doc = JsonDocument.Parse(inputPayloadJson);
            normalizedJson = doc.RootElement.GetRawText();
            error = null;
            return true;
        }
        catch (JsonException)
        {
            normalizedJson = null;
            error = "InputPayloadJson must be valid JSON.";
            return false;
        }
    }

    private static WorkflowInstanceDetailDto BuildDetailDto(
        WorkflowInstance instance,
        WorkflowDefinition definition,
        WorkflowVersion version,
        IReadOnlyDictionary<Guid, WorkflowStep> stepsById,
        IReadOnlyList<StepExecution> stepExecutions,
        IReadOnlyList<WorkflowEventLog> eventLogs)
    {
        var currentStep = instance.CurrentStepId.HasValue && stepsById.TryGetValue(instance.CurrentStepId.Value, out var s)
            ? s
            : null;

        var stepDtos = stepExecutions
            .Select(se =>
            {
                var step = stepsById[se.WorkflowStepId];
                return new StepExecutionDto(
                    se.Id,
                    se.WorkflowStepId,
                    step.StepKey,
                    step.Name,
                    step.StepType,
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
                    se.CompletedAtUtc);
            })
            .ToList();

        var logDtos = eventLogs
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

        return new WorkflowInstanceDetailDto(
            instance.Id,
            definition.Id,
            definition.Code,
            definition.Name,
            version.Id,
            version.VersionNumber,
            instance.CurrentStepId,
            currentStep?.StepKey,
            currentStep?.Name,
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
            stepDtos,
            logDtos);
    }

    private static IReadOnlyList<Guid> CombineAttachmentIds(
        IReadOnlyList<Guid>? explicitIds,
        string? payloadJson,
        IReadOnlyList<Ai.GeneratedFormFieldDto> formFields)
    {
        var set = new HashSet<Guid>();
        if (explicitIds is not null)
        {
            foreach (var id in explicitIds)
            {
                if (id != Guid.Empty) set.Add(id);
            }
        }

        foreach (var fieldId in FormPayloadValidator.ExtractFileAttachmentIds(payloadJson, formFields))
        {
            if (fieldId != Guid.Empty) set.Add(fieldId);
        }

        return set.ToList();
    }

    private sealed class AttachmentBindingAbortException : Exception
    {
    }
}
