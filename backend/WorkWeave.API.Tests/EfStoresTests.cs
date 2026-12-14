using Microsoft.EntityFrameworkCore;
using WorkWeave.API.Domain.Constants;
using WorkWeave.API.Domain.Entities;
using WorkWeave.API.Domain.Enums;
using WorkWeave.API.Workflows.Analytics;
using WorkWeave.API.Workflows.Engine;

namespace WorkWeave.API.Tests;

public class EfStoresTests
{
    [Fact]
    public async Task EfExecutionAndAnalyticsStores_QueryAndFilterAcrossRolesOnSqlite()
    {
        await using var db = await SqliteTestDatabase.CreateAsync();
        var adminRole = await db.DbContext.Roles.FirstAsync(r => r.Name == SystemRoles.Admin);
        var employeeRole = await db.DbContext.Roles.FirstAsync(r => r.Name == SystemRoles.Employee);
        var approverRole = await db.DbContext.Roles.FirstAsync(r => r.Name == SystemRoles.Approver);

        var now = DateTimeOffset.UtcNow;
        var admin = new User { Id = Guid.NewGuid(), RoleId = adminRole.Id, Email = "admin@ww.local", FullName = "Admin", PasswordHash = "h", IsActive = true, CreatedAtUtc = now };
        var emp = new User { Id = Guid.NewGuid(), RoleId = employeeRole.Id, Email = "emp@ww.local", FullName = "Emp", PasswordHash = "h", IsActive = true, CreatedAtUtc = now };
        var approver = new User { Id = Guid.NewGuid(), RoleId = approverRole.Id, Email = "app@ww.local", FullName = "Approver", PasswordHash = "h", IsActive = true, CreatedAtUtc = now };
        db.DbContext.Users.AddRange(admin, emp, approver);

        var wfId = Guid.NewGuid();
        var verId = Guid.NewGuid();
        var startStep = new WorkflowStep { Id = Guid.NewGuid(), WorkflowVersionId = verId, StepKey = "start", Name = "Start", StepType = WorkflowStepType.Start, SequenceOrder = 1, CreatedAtUtc = now };
        var approveStep = new WorkflowStep { Id = Guid.NewGuid(), WorkflowVersionId = verId, StepKey = "approve", Name = "Approve", StepType = WorkflowStepType.HumanApproval, SequenceOrder = 2, AssignedRoleId = approverRole.Id, SlaMinutes = 30, RequiresApproval = true, AllowRejection = true, CreatedAtUtc = now };
        var endStep = new WorkflowStep { Id = Guid.NewGuid(), WorkflowVersionId = verId, StepKey = "end", Name = "End", StepType = WorkflowStepType.End, SequenceOrder = 3, CreatedAtUtc = now };

        var tr1 = new WorkflowTransition { Id = Guid.NewGuid(), WorkflowVersionId = verId, FromStepId = startStep.Id, ToStepId = approveStep.Id, TriggerType = TransitionTriggerType.Sequential, Priority = 1, IsDefault = true, CreatedAtUtc = now };
        var tr2 = new WorkflowTransition { Id = Guid.NewGuid(), WorkflowVersionId = verId, FromStepId = approveStep.Id, ToStepId = endStep.Id, TriggerType = TransitionTriggerType.OnApproved, Priority = 1, CreatedAtUtc = now };

        var wf = new WorkflowDefinition
        {
            Id = wfId,
            Code = "WF-EF-01",
            Name = "EF Test Workflow",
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
                    Steps = [startStep, approveStep, endStep],
                    Transitions = [tr1, tr2]
                }
            ]
        };
        db.DbContext.WorkflowDefinitions.Add(wf);
        await db.DbContext.SaveChangesAsync();

        var execStore = new EfWorkflowExecutionStore(db.DbContext);

        // ExecuteInTransactionAsync + GetActiveWorkflowWithPublishedVersionAsync + GetUserRoleIdAsync
        var activeWf = await execStore.GetActiveWorkflowWithPublishedVersionAsync(wfId);
        Assert.NotNull(activeWf);
        Assert.Equal(approverRole.Id, await execStore.GetUserRoleIdAsync(approver.Id));

        var instId = Guid.NewGuid();
        var stepExec1Id = Guid.NewGuid();
        var stepExec2Id = Guid.NewGuid();
        var taskId = Guid.NewGuid();

        await execStore.ExecuteInTransactionAsync(async ct =>
        {
            execStore.AddInstance(new WorkflowInstance
            {
                Id = instId,
                WorkflowDefinitionId = wfId,
                WorkflowVersionId = verId,
                CurrentStepId = approveStep.Id,
                CorrelationKey = "CORR-1",
                Status = WorkflowInstanceStatus.WaitingForApproval,
                Priority = WorkflowPriority.High,
                StartedByUserId = emp.Id,
                CreatedAtUtc = now.AddMinutes(-10),
                StartedAtUtc = now.AddMinutes(-10),
                LastUpdatedAtUtc = now
            });

            execStore.AddStepExecution(new StepExecution
            {
                Id = stepExec1Id,
                WorkflowInstanceId = instId,
                WorkflowStepId = startStep.Id,
                AttemptNumber = 1,
                Status = StepExecutionStatus.Completed,
                TakenTransitionId = tr1.Id,
                DurationMs = 15,
                StartedAtUtc = now.AddMinutes(-10),
                CompletedAtUtc = now.AddMinutes(-10).AddMilliseconds(15)
            });

            execStore.AddStepExecution(new StepExecution
            {
                Id = stepExec2Id,
                WorkflowInstanceId = instId,
                WorkflowStepId = approveStep.Id,
                AttemptNumber = 1,
                Status = StepExecutionStatus.WaitingForHuman,
                StartedAtUtc = now.AddMinutes(-9)
            });

            execStore.AddHumanTask(new HumanTask
            {
                Id = taskId,
                WorkflowInstanceId = instId,
                StepExecutionId = stepExec2Id,
                Title = "Approve EF Task",
                Status = HumanTaskStatus.Pending,
                AssignedRoleId = approverRole.Id,
                CreatedAtUtc = now.AddMinutes(-9),
                DueAtUtc = now.AddMinutes(-1) // overdue for GetOverdueTaskIdsAsync
            });

            execStore.AddEventLog(new WorkflowEventLog
            {
                Id = Guid.NewGuid(),
                WorkflowInstanceId = instId,
                WorkflowDefinitionId = wfId,
                ActorUserId = emp.Id,
                EventType = WorkflowEventType.TransitionEvaluated,
                StepKey = "start",
                FromStepKey = "start",
                ToStepKey = "approve",
                Summary = "Transitioned start -> approve",
                OccurredAtUtc = now.AddMinutes(-10),
                RecordedAtUtc = now.AddMinutes(-10)
            });

            await execStore.SaveChangesAsync(ct);
        });

        Assert.Single(await execStore.GetAccessibleInstancesAsync(admin.Id, SystemRoles.Admin, adminRole.Id));
        Assert.Single(await execStore.GetAccessibleInstancesAsync(approver.Id, SystemRoles.Approver, approverRole.Id));
        Assert.Single(await execStore.GetAccessibleInstancesAsync(emp.Id, SystemRoles.Employee, employeeRole.Id));

        var detail = await execStore.GetInstanceWithDetailsAsync(instId);
        Assert.NotNull(detail);
        Assert.Equal(2, detail!.Detail.StepExecutions.Count);
        Assert.Null(await execStore.GetInstanceWithDetailsAsync(Guid.NewGuid()));

        Assert.Single(await execStore.GetAccessibleTasksAsync(admin.Id, SystemRoles.Admin, adminRole.Id));
        Assert.Single(await execStore.GetAccessibleTasksAsync(approver.Id, SystemRoles.Approver, approverRole.Id));
        Assert.NotNull(await execStore.GetTrackedHumanTaskForActionAsync(taskId));
        Assert.Single(await execStore.GetOverdueTaskIdsAsync(now));

        // Analytics store checks on relational SQLite
        var intelStore = new EfProcessIntelligenceStore(db.DbContext);
        Assert.Equal(emp.RoleId, await intelStore.GetUserRoleIdAsync(emp.Id));
        var wfInfo = await intelStore.GetWorkflowAccessInfoAsync(wfId);
        Assert.NotNull(wfInfo);
        Assert.True(wfInfo!.HasPublishedVersion);

        Assert.True(await intelStore.HasAnyAccessibleInstancesForWorkflowAsync(wfId, emp.Id, SystemRoles.Employee, employeeRole.Id));
        Assert.Equal(1, await intelStore.GetAccessibleWorkflowCountAsync(admin.Id, SystemRoles.Admin, adminRole.Id));
        Assert.Equal(1, await intelStore.GetAccessibleWorkflowCountAsync(emp.Id, SystemRoles.Employee, employeeRole.Id));

        var filter = new AnalyticsFilterRequest(wfId, now.AddHours(-1), now.AddHours(1), WorkflowInstanceStatus.WaitingForApproval);
        var breakdowns = await intelStore.GetWorkflowBreakdownsAsync(filter, emp.Id, SystemRoles.Employee, employeeRole.Id);
        Assert.Single(breakdowns);

        var stepAggGrouped = await intelStore.GetStepAggregatesAsync(filter, approver.Id, SystemRoles.Approver, approverRole.Id, groupByWorkflow: true);
        Assert.Equal(2, stepAggGrouped.Count);

        var stepAggFlat = await intelStore.GetStepAggregatesAsync(filter, admin.Id, SystemRoles.Admin, adminRole.Id, groupByWorkflow: false);
        Assert.Equal(2, stepAggFlat.Count);

        var dfgEdges = await intelStore.GetDfgEdgesAsync(filter, admin.Id, SystemRoles.Admin, adminRole.Id);
        Assert.Single(dfgEdges);
        Assert.Equal("start", dfgEdges[0].SourceStepKey);
        Assert.Equal("approve", dfgEdges[0].TargetStepKey);

        var seqs = await intelStore.GetBoundedStepSequencesForPathsAsync(filter, admin.Id, SystemRoles.Admin, adminRole.Id, 50);
        Assert.Equal(2, seqs.Count);

        var analyticsSvc = new ProcessIntelligenceService(intelStore, Microsoft.Extensions.Options.Options.Create(new AnalyticsOptions()));
        var wfBottlenecks = await analyticsSvc.GetWorkflowBottlenecksAsync(wfId, new AnalyticsFilterRequest(), admin.Id, SystemRoles.Admin);
        Assert.True(wfBottlenecks.Succeeded);
        Assert.All(wfBottlenecks.Data!.Bottlenecks, b => Assert.Equal("WF-EF-01", b.WorkflowCode));
    }
}
