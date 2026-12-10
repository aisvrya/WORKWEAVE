using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using WorkWeave.API.Domain.Constants;
using WorkWeave.API.Domain.Entities;
using WorkWeave.API.Domain.Enums;
using WorkWeave.API.Workflows.Analytics;
using WorkWeave.API.Workflows.Engine;
using WorkWeave.API.Workflows.Models;
using WorkWeave.API.Workflows.Sla;

namespace WorkWeave.API.Tests;

public class EmployeeRevisionTests
{
    [Fact]
    public async Task FullEmployeeRevisionLifecycle_SqliteStore_EnforcesOwnershipValidationAuditRedactionAndCompletion()
    {
        await using var db = await SqliteTestDatabase.CreateAsync();
        var adminRole = await db.DbContext.Roles.FirstAsync(r => r.Name == SystemRoles.Admin);
        var employeeRole = await db.DbContext.Roles.FirstAsync(r => r.Name == SystemRoles.Employee);
        var approverRole = await db.DbContext.Roles.FirstAsync(r => r.Name == SystemRoles.Approver);

        var now = DateTimeOffset.UtcNow;
        var admin = new User { Id = Guid.NewGuid(), RoleId = adminRole.Id, Email = "admin@ww.local", FullName = "Admin", PasswordHash = "h", IsActive = true, CreatedAtUtc = now };
        var emp1 = new User { Id = Guid.NewGuid(), RoleId = employeeRole.Id, Email = "emp1@ww.local", FullName = "Emp One", PasswordHash = "h", IsActive = true, CreatedAtUtc = now };
        var emp2 = new User { Id = Guid.NewGuid(), RoleId = employeeRole.Id, Email = "emp2@ww.local", FullName = "Emp Two", PasswordHash = "h", IsActive = true, CreatedAtUtc = now };
        var approver = new User { Id = Guid.NewGuid(), RoleId = approverRole.Id, Email = "app1@ww.local", FullName = "Approver One", PasswordHash = "h", IsActive = true, CreatedAtUtc = now };
        db.DbContext.Users.AddRange(admin, emp1, emp2, approver);

        var wfId = Guid.NewGuid();
        var verId = Guid.NewGuid();
        var startConfigJson = JsonSerializer.Serialize(new
        {
            formFields = new object[]
            {
                new
                {
                    key = "days",
                    label = "Leave Days",
                    type = "number",
                    validation = new { required = true, min = 1, max = 30 }
                },
                new
                {
                    key = "reason",
                    label = "Leave Reason",
                    type = "string",
                    validation = new { required = true, minLength = 5, maxLength = 200 }
                },
                new
                {
                    key = "secretNote",
                    label = "Confidential Note",
                    type = "string",
                    validation = new { required = false }
                }
            }
        });

        var startStep = new WorkflowStep { Id = Guid.NewGuid(), WorkflowVersionId = verId, StepKey = "start", Name = "Submit Request", StepType = WorkflowStepType.Start, SequenceOrder = 1, ConfigurationJson = startConfigJson, CreatedAtUtc = now };
        var approvalStep = new WorkflowStep { Id = Guid.NewGuid(), WorkflowVersionId = verId, StepKey = "manager_approval", Name = "Manager Approval", StepType = WorkflowStepType.HumanApproval, SequenceOrder = 2, AssignedRoleId = approverRole.Id, SlaMinutes = 60, RequiresApproval = true, AllowRejection = true, CreatedAtUtc = now };
        var revisionStep = new WorkflowStep { Id = Guid.NewGuid(), WorkflowVersionId = verId, StepKey = "revise_submission", Name = "Revise & Resubmit", StepType = WorkflowStepType.EmployeeRevision, SequenceOrder = 3, RequiresApproval = false, AllowRejection = false, CreatedAtUtc = now };
        var endStep = new WorkflowStep { Id = Guid.NewGuid(), WorkflowVersionId = verId, StepKey = "completed", Name = "Completed", StepType = WorkflowStepType.End, SequenceOrder = 4, CreatedAtUtc = now };

        var wf = new WorkflowDefinition
        {
            Id = wfId,
            Code = "LEAVE_REV",
            Name = "Leave Request with Employee Revision",
            IsActive = true,
            CreatedByUserId = admin.Id,
            CreatedAtUtc = now,
            Versions =
            [
                new WorkflowVersion
                {
                    Id = verId,
                    WorkflowDefinitionId = wfId,
                    VersionNumber = 1,
                    Status = WorkflowVersionStatus.Published,
                    CreatedByUserId = admin.Id,
                    CreatedAtUtc = now,
                    PublishedAtUtc = now,
                    Steps = [startStep, approvalStep, revisionStep, endStep],
                    Transitions =
                    [
                        new WorkflowTransition { Id = Guid.NewGuid(), WorkflowVersionId = verId, FromStepId = startStep.Id, ToStepId = approvalStep.Id, TriggerType = TransitionTriggerType.Sequential, Priority = 1, IsDefault = true, CreatedAtUtc = now },
                        new WorkflowTransition { Id = Guid.NewGuid(), WorkflowVersionId = verId, FromStepId = approvalStep.Id, ToStepId = endStep.Id, TriggerType = TransitionTriggerType.OnApproved, Priority = 1, CreatedAtUtc = now },
                        new WorkflowTransition { Id = Guid.NewGuid(), WorkflowVersionId = verId, FromStepId = approvalStep.Id, ToStepId = revisionStep.Id, TriggerType = TransitionTriggerType.OnRejected, Priority = 2, CreatedAtUtc = now },
                        new WorkflowTransition { Id = Guid.NewGuid(), WorkflowVersionId = verId, FromStepId = revisionStep.Id, ToStepId = approvalStep.Id, TriggerType = TransitionTriggerType.Sequential, Priority = 1, IsDefault = true, CreatedAtUtc = now }
                    ]
                }
            ]
        };

        db.DbContext.WorkflowDefinitions.Add(wf);
        await db.DbContext.SaveChangesAsync();

        var execStore = new EfWorkflowExecutionStore(db.DbContext);
        var intelStore = new EfProcessIntelligenceStore(db.DbContext);
        var resolver = new TransitionResolver(new ConditionEvaluator());
        var engine = new WorkflowEngineService(
            execStore,
            resolver,
            Options.Create(new WorkflowEngineOptions { MaxStepsPerExecution = 25 }),
            NullLogger<WorkflowEngineService>.Instance);
        var taskService = new HumanTaskService(execStore, engine, NullLogger<HumanTaskService>.Instance);
        var slaService = new SlaMonitorService(execStore, resolver, engine, NullLogger<SlaMonitorService>.Instance);
        var analytics = new ProcessIntelligenceService(
            intelStore,
            Options.Create(new AnalyticsOptions { MaxInstancesForPathAnalysis = 500, MaxExecutionPathsReturned = 10 }));

        // 1. Authoritative backend validation rejects out-of-range initial submit
        var invalidStart = await engine.StartWorkflowAsync(
            new StartWorkflowInstanceRequest(wfId, "REQ-REV-001", WorkflowPriority.Normal, null, "{\"days\":0,\"reason\":\"OK\"}"),
            emp1.Id);
        Assert.False(invalidStart.Succeeded);
        Assert.Equal(EngineFailureReason.ValidationError, invalidStart.FailureReason);
        Assert.Empty(await db.DbContext.WorkflowInstances.ToListAsync());

        // 2. Valid initial submission pauses at Manager Approval (WaitingForApproval)
        var initialPayload = "{\"days\":10,\"reason\":\"Annual family trip\",\"secretNote\":\"initial-confidential-secret\"}";
        var started = await engine.StartWorkflowAsync(
            new StartWorkflowInstanceRequest(wfId, "REQ-REV-001", WorkflowPriority.High, null, initialPayload),
            emp1.Id);
        Assert.True(started.Succeeded);
        var instanceId = started.Data!.Id;
        Assert.Equal(WorkflowInstanceStatus.WaitingForApproval, started.Data.Status);

        // 3. Approver claims and rejects task #1 -> pauses at EmployeeRevision (WaitingForRevision)
        var task1 = await db.DbContext.HumanTasks.SingleAsync(t => t.WorkflowInstanceId == instanceId);
        Assert.True((await taskService.ClaimTaskAsync(task1.Id, approver.Id, SystemRoles.Approver)).Succeeded);
        var rejectResult = await taskService.RejectTaskAsync(
            task1.Id,
            new TaskDecisionRequest("Too many consecutive days; please reduce to 5 or fewer."),
            approver.Id,
            SystemRoles.Approver);
        Assert.True(rejectResult.Succeeded);
        Assert.Equal(WorkflowInstanceStatus.WaitingForRevision, rejectResult.Data!.InstanceStatus);
        Assert.Equal("revise_submission", rejectResult.Data.NextStepKey);

        var pausedInstance = await db.DbContext.WorkflowInstances.AsNoTracking().SingleAsync(i => i.Id == instanceId);
        Assert.Equal(WorkflowInstanceStatus.WaitingForRevision, pausedInstance.Status);
        Assert.Equal("Too many consecutive days; please reduce to 5 or fewer.", pausedInstance.OutcomeReason);

        var revStepExec1 = await db.DbContext.StepExecutions.AsNoTracking()
            .SingleAsync(se => se.WorkflowInstanceId == instanceId && se.WorkflowStepId == revisionStep.Id);
        Assert.Equal(StepExecutionStatus.WaitingForRevision, revStepExec1.Status);
        Assert.Equal(1, revStepExec1.AttemptNumber);

        // Verify SLA monitor does NOT breach anything while WaitingForRevision
        Assert.Equal(0, await slaService.ProcessOverdueTasksAsync(DateTimeOffset.UtcNow.AddHours(48)));

        // 4. Strict original-submitter ownership enforced for Admin, Approver, and another Employee
        foreach (var unauthorizedActor in new[] { admin.Id, approver.Id, emp2.Id })
        {
            var getForbidden = await engine.GetRevisionContextAsync(instanceId, unauthorizedActor);
            Assert.False(getForbidden.Succeeded);
            Assert.Equal(EngineFailureReason.Forbidden, getForbidden.FailureReason);

            var postForbidden = await engine.ReviseAndResubmitAsync(
                instanceId,
                new ReviseWorkflowInstanceRequest(null, "{\"days\":3,\"reason\":\"Unauthorized attempt\"}", "Bypass try"),
                unauthorizedActor);
            Assert.False(postForbidden.Succeeded);
            Assert.Equal(EngineFailureReason.Forbidden, postForbidden.FailureReason);
        }

        // 5. Original employee can read revision context with pre-existing payload & schema
        var revContext = await engine.GetRevisionContextAsync(instanceId, emp1.Id);
        Assert.True(revContext.Succeeded);
        Assert.Equal(WorkflowInstanceStatus.WaitingForRevision, revContext.Data!.Status);
        Assert.Equal("Too many consecutive days; please reduce to 5 or fewer.", revContext.Data.RevisionNotes);
        Assert.Equal(3, revContext.Data.FormFields.Count);
        Assert.Contains("Annual family trip", revContext.Data.CurrentInputPayloadJson);

        // 6. Invalid revised payload returns ValidationError and leaves instance WaitingForRevision
        var invalidRevise = await engine.ReviseAndResubmitAsync(
            instanceId,
            new ReviseWorkflowInstanceRequest(null, "{\"days\":45,\"reason\":\"Too short\"}", "Invalid attempt"),
            emp1.Id);
        Assert.False(invalidRevise.Succeeded);
        Assert.Equal(EngineFailureReason.ValidationError, invalidRevise.FailureReason);
        Assert.Equal(
            WorkflowInstanceStatus.WaitingForRevision,
            (await db.DbContext.WorkflowInstances.AsNoTracking().SingleAsync(i => i.Id == instanceId)).Status);

        // 7. Valid revision & resubmission preserves instance, updates payload, redacts audit DetailsJson, increments attempt
        var revisedPayload = "{\"days\":4,\"reason\":\"Shortened family trip\",\"secretNote\":\"revised-sensitive-token-xyz\"}";
        var resubmitResult = await engine.ReviseAndResubmitAsync(
            instanceId,
            new ReviseWorkflowInstanceRequest(null, revisedPayload, "Reduced days to 4 as requested."),
            emp1.Id);
        Assert.True(resubmitResult.Succeeded);
        Assert.Equal(instanceId, resubmitResult.Data!.Id);
        Assert.Equal(WorkflowInstanceStatus.WaitingForApproval, resubmitResult.Data.Status);
        Assert.Equal("manager_approval", resubmitResult.Data.CurrentStepKey);
        Assert.Contains("\"days\":4", resubmitResult.Data.InputPayloadJson);

        // Prior revision step execution was completed, NOT erased
        var revExecAfter = await db.DbContext.StepExecutions.AsNoTracking().SingleAsync(se => se.Id == revStepExec1.Id);
        Assert.Equal(StepExecutionStatus.Completed, revExecAfter.Status);
        Assert.NotNull(revExecAfter.CompletedAtUtc);

        // Manager Approval attempt #2 + HumanTask #2 created
        var approvalExecs = await db.DbContext.StepExecutions.AsNoTracking()
            .Where(se => se.WorkflowInstanceId == instanceId && se.WorkflowStepId == approvalStep.Id)
            .OrderBy(se => se.AttemptNumber)
            .ToListAsync();
        Assert.Equal(2, approvalExecs.Count);
        Assert.Equal(1, approvalExecs[0].AttemptNumber);
        Assert.Equal(StepExecutionStatus.Rejected, approvalExecs[0].Status);
        Assert.Equal(2, approvalExecs[1].AttemptNumber);
        Assert.Equal(StepExecutionStatus.WaitingForHuman, approvalExecs[1].Status);

        var tasks = await db.DbContext.HumanTasks.AsNoTracking()
            .Where(t => t.WorkflowInstanceId == instanceId)
            .OrderBy(t => t.CreatedAtUtc)
            .ToListAsync();
        Assert.Equal(2, tasks.Count);
        Assert.Equal(HumanTaskStatus.Rejected, tasks[0].Status);
        Assert.Equal(HumanTaskStatus.Pending, tasks[1].Status);

        // Audit logs contain RevisionRequested, RevisionSubmitted, WorkflowResumed & NEVER leak raw form values
        var logs = await db.DbContext.WorkflowEventLogs.AsNoTracking()
            .Where(e => e.WorkflowInstanceId == instanceId)
            .OrderBy(e => e.OccurredAtUtc)
            .ToListAsync();
        Assert.Contains(logs, l => l.EventType == WorkflowEventType.RevisionRequested);
        var revSubmittedLog = Assert.Single(logs, l => l.EventType == WorkflowEventType.RevisionSubmitted);
        Assert.Contains(logs, l => l.EventType == WorkflowEventType.WorkflowResumed);
        Assert.NotNull(revSubmittedLog.DetailsJson);
        Assert.DoesNotContain("revised-sensitive-token-xyz", revSubmittedLog.DetailsJson);
        Assert.DoesNotContain("Shortened family trip", revSubmittedLog.DetailsJson);
        Assert.Contains("days", revSubmittedLog.DetailsJson);
        Assert.Contains("reason", revSubmittedLog.DetailsJson);
        Assert.Contains("secretNote", revSubmittedLog.DetailsJson);
        Assert.Contains("Reduced days to 4 as requested.", revSubmittedLog.DetailsJson);

        // 8. Resubmitting when no longer WaitingForRevision returns Conflict (409)
        var duplicateRevise = await engine.ReviseAndResubmitAsync(
            instanceId,
            new ReviseWorkflowInstanceRequest(null, revisedPayload, "Duplicate"),
            emp1.Id);
        Assert.False(duplicateRevise.Succeeded);
        Assert.Equal(EngineFailureReason.Conflict, duplicateRevise.FailureReason);

        // 9. Approver claims and approves task #2 -> instance completes on the exact same WorkflowInstance
        Assert.True((await taskService.ClaimTaskAsync(tasks[1].Id, approver.Id, SystemRoles.Approver)).Succeeded);
        var approveResult = await taskService.ApproveTaskAsync(
            tasks[1].Id,
            new TaskDecisionRequest("Approved after revision."),
            approver.Id,
            SystemRoles.Approver);
        Assert.True(approveResult.Succeeded);
        Assert.Equal(WorkflowInstanceStatus.Completed, approveResult.Data!.InstanceStatus);

        var stepAgg = await intelStore.GetStepAggregatesAsync(
            new AnalyticsFilterRequest(wfId), admin.Id, SystemRoles.Admin, adminRole.Id, groupByWorkflow: false);
        var managerApprovalAgg = Assert.Single(stepAgg, s => s.StepKey == "manager_approval");
        Assert.Equal(2, managerApprovalAgg.ExecutionCount);
        Assert.Equal(1, managerApprovalAgg.ReworkCount);
        Assert.Contains(stepAgg, s => s.StepKey == "revise_submission" && s.ExecutionCount == 1);

        var dfgEdges = await intelStore.GetDfgEdgesAsync(
            new AnalyticsFilterRequest(wfId), admin.Id, SystemRoles.Admin, adminRole.Id);
        Assert.Contains(dfgEdges, e => e.SourceStepKey == "manager_approval" && e.TargetStepKey == "revise_submission" && e.Frequency == 1);
        Assert.Contains(dfgEdges, e => e.SourceStepKey == "revise_submission" && e.TargetStepKey == "manager_approval" && e.Frequency == 1);
    }

    [Fact]
    public async Task LegacyAutomatedTaskRework_WithoutEmployeeRevision_ExecutesAutomatically()
    {
        var store = new InMemoryWorkflowExecutionStore();
        var resolver = new TransitionResolver(new ConditionEvaluator());
        var engine = new WorkflowEngineService(
            store,
            resolver,
            Options.Create(new WorkflowEngineOptions { MaxStepsPerExecution = 25 }),
            NullLogger<WorkflowEngineService>.Instance);
        var taskService = new HumanTaskService(store, engine, NullLogger<HumanTaskService>.Instance);

        var approverRoleId = Guid.NewGuid();
        var employeeId = Guid.NewGuid();
        var approverId = Guid.NewGuid();
        store.UserRoles[approverId] = approverRoleId;

        var wfId = Guid.NewGuid();
        var verId = Guid.NewGuid();
        var startStep = new WorkflowStep { Id = Guid.NewGuid(), WorkflowVersionId = verId, StepKey = "start", Name = "Start", StepType = WorkflowStepType.Start, SequenceOrder = 1 };
        var approveStep = new WorkflowStep { Id = Guid.NewGuid(), WorkflowVersionId = verId, StepKey = "approve", Name = "Approve", StepType = WorkflowStepType.HumanApproval, SequenceOrder = 2, AssignedRoleId = approverRoleId, RequiresApproval = true, AllowRejection = true };
        var autoRework = new WorkflowStep { Id = Guid.NewGuid(), WorkflowVersionId = verId, StepKey = "auto_rework", Name = "Legacy Rework", StepType = WorkflowStepType.AutomatedTask, SequenceOrder = 3 };
        var endStep = new WorkflowStep { Id = Guid.NewGuid(), WorkflowVersionId = verId, StepKey = "end", Name = "End", StepType = WorkflowStepType.End, SequenceOrder = 4 };

        store.Workflows.Add(new WorkflowDefinition
        {
            Id = wfId,
            Code = "LEGACY_REWORK",
            Name = "Legacy Rework",
            IsActive = true,
            Versions =
            [
                new WorkflowVersion
                {
                    Id = verId,
                    WorkflowDefinitionId = wfId,
                    VersionNumber = 1,
                    Status = WorkflowVersionStatus.Published,
                    Steps = [startStep, approveStep, autoRework, endStep],
                    Transitions =
                    [
                        new WorkflowTransition { Id = Guid.NewGuid(), WorkflowVersionId = verId, FromStepId = startStep.Id, ToStepId = approveStep.Id, TriggerType = TransitionTriggerType.Sequential, Priority = 1, IsDefault = true },
                        new WorkflowTransition { Id = Guid.NewGuid(), WorkflowVersionId = verId, FromStepId = approveStep.Id, ToStepId = endStep.Id, TriggerType = TransitionTriggerType.OnApproved, Priority = 1 },
                        new WorkflowTransition { Id = Guid.NewGuid(), WorkflowVersionId = verId, FromStepId = approveStep.Id, ToStepId = autoRework.Id, TriggerType = TransitionTriggerType.OnRejected, Priority = 2 },
                        new WorkflowTransition { Id = Guid.NewGuid(), WorkflowVersionId = verId, FromStepId = autoRework.Id, ToStepId = approveStep.Id, TriggerType = TransitionTriggerType.Sequential, Priority = 1, IsDefault = true }
                    ]
                }
            ]
        });

        var started = await engine.StartWorkflowAsync(new StartWorkflowInstanceRequest(wfId), employeeId);
        Assert.True(started.Succeeded);

        var task1 = Assert.Single(store.HumanTasks);
        Assert.True((await taskService.ClaimTaskAsync(task1.Id, approverId, SystemRoles.Approver)).Succeeded);
        var rejected = await taskService.RejectTaskAsync(task1.Id, new TaskDecisionRequest("Rework automatically"), approverId, SystemRoles.Approver);

        Assert.True(rejected.Succeeded);
        Assert.Equal(WorkflowInstanceStatus.WaitingForApproval, rejected.Data!.InstanceStatus);
        Assert.Equal(2, store.HumanTasks.Count);
    }
}
