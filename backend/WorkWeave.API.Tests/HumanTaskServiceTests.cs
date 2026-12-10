using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using WorkWeave.API.Domain.Constants;
using WorkWeave.API.Domain.Entities;
using WorkWeave.API.Domain.Enums;
using WorkWeave.API.Workflows.Engine;
using WorkWeave.API.Workflows.Models;

namespace WorkWeave.API.Tests;

public class HumanTaskServiceTests
{
    private readonly Guid _adminUserId = Guid.NewGuid();
    private readonly Guid _approver1Id = Guid.NewGuid();
    private readonly Guid _approver2Id = Guid.NewGuid();
    private readonly Guid _employeeId = Guid.NewGuid();
    private readonly Guid _approverRoleId = Guid.NewGuid();
    private readonly Guid _otherRoleId = Guid.NewGuid();
    private readonly Guid _employeeRoleId = Guid.NewGuid();

    [Fact]
    public async Task ClaimAndApproveTask_ResumesWorkflowToCompletionAndLogsAuditEvents()
    {
        var (store, engine, taskService, workflow) = SetupApprovalScenario(allowRejection: true, withReworkOnReject: false);

        await engine.StartWorkflowAsync(new StartWorkflowInstanceRequest(workflow.Id), _employeeId);
        var task = Assert.Single(store.HumanTasks);

        var claim = await taskService.ClaimTaskAsync(task.Id, _approver1Id, SystemRoles.Approver);
        Assert.True(claim.Succeeded);
        Assert.Equal(HumanTaskStatus.Claimed, claim.Data!.Status);
        Assert.Equal(_approver1Id, claim.Data.AssignedToUserId);
        Assert.NotNull(claim.Data.ClaimedAtUtc);

        var approve = await taskService.ApproveTaskAsync(
            task.Id,
            new TaskDecisionRequest("Verified invoice and PO."),
            _approver1Id,
            SystemRoles.Approver);

        Assert.True(approve.Succeeded);
        Assert.Equal(HumanTaskStatus.Approved, approve.Data!.Task.Status);
        Assert.Equal("Verified invoice and PO.", approve.Data.Task.DecisionComment);
        Assert.Equal(WorkflowInstanceStatus.Completed, approve.Data.InstanceStatus);
        Assert.Equal("approved_end", approve.Data.NextStepKey);

        var stepExec = store.StepExecutions.First(s => s.Id == task.StepExecutionId);
        Assert.Equal(StepExecutionStatus.Approved, stepExec.Status);
        Assert.NotNull(stepExec.DurationMs);
        Assert.NotNull(stepExec.CompletedAtUtc);

        Assert.Contains(store.EventLogs, e => e.EventType == WorkflowEventType.TaskClaimed && e.HumanTaskId == task.Id);
        Assert.Contains(store.EventLogs, e => e.EventType == WorkflowEventType.TaskApproved && e.HumanTaskId == task.Id);
        Assert.Contains(store.EventLogs, e => e.EventType == WorkflowEventType.TransitionEvaluated && e.ToStepKey == "approved_end");
        Assert.Contains(store.EventLogs, e => e.EventType == WorkflowEventType.InstanceCompleted);
    }

    [Fact]
    public async Task RejectTask_WithReworkTransition_LoopsBackAndIncrementsAttemptNumber()
    {
        var (store, engine, taskService, workflow) = SetupApprovalScenario(allowRejection: true, withReworkOnReject: true);

        var instance = (await engine.StartWorkflowAsync(new StartWorkflowInstanceRequest(workflow.Id), _employeeId)).Data!;
        var firstTask = Assert.Single(store.HumanTasks);

        await taskService.ClaimTaskAsync(firstTask.Id, _approver1Id, SystemRoles.Approver);
        var reject = await taskService.RejectTaskAsync(
            firstTask.Id,
            new TaskDecisionRequest("Needs updated cost center."),
            _approver1Id,
            SystemRoles.Approver);

        Assert.True(reject.Succeeded);
        Assert.Equal(HumanTaskStatus.Rejected, reject.Data!.Task.Status);
        Assert.Equal(WorkflowInstanceStatus.WaitingForApproval, reject.Data.InstanceStatus);
        Assert.Equal("manager_approval", reject.Data.NextStepKey);

        // Rework created a second attempt + second HumanTask
        Assert.Equal(2, store.HumanTasks.Count);
        var secondStepAttempt = store.StepExecutions
            .Where(se => se.WorkflowInstanceId == instance.Id && se.WorkflowStepId == firstTask.StepExecution.WorkflowStepId)
            .OrderBy(se => se.AttemptNumber)
            .Last();
        Assert.Equal(2, secondStepAttempt.AttemptNumber);

        Assert.Contains(store.EventLogs, e => e.EventType == WorkflowEventType.TaskRejected && e.HumanTaskId == firstTask.Id);
    }

    [Fact]
    public async Task RejectTask_DirectTerminalRejection_MarksInstanceRejected()
    {
        var (store, engine, taskService, workflow) = SetupApprovalScenario(allowRejection: true, withReworkOnReject: false);

        await engine.StartWorkflowAsync(new StartWorkflowInstanceRequest(workflow.Id), _employeeId);
        var task = Assert.Single(store.HumanTasks);

        await taskService.ClaimTaskAsync(task.Id, _approver1Id, SystemRoles.Approver);
        var reject = await taskService.RejectTaskAsync(
            task.Id,
            new TaskDecisionRequest("Out of policy."),
            _approver1Id,
            SystemRoles.Approver);

        Assert.True(reject.Succeeded);
        Assert.Equal(WorkflowInstanceStatus.Rejected, reject.Data!.InstanceStatus);
        Assert.Equal("rejected_end", reject.Data.NextStepKey);
        Assert.Contains(store.EventLogs, e => e.EventType == WorkflowEventType.TaskRejected);
        Assert.Contains(store.EventLogs, e => e.EventType == WorkflowEventType.InstanceRejected);
    }

    [Fact]
    public async Task RejectTask_WhenAllowRejectionIsFalse_ReturnsValidationError()
    {
        var (store, engine, taskService, workflow) = SetupApprovalScenario(allowRejection: false, withReworkOnReject: false);

        await engine.StartWorkflowAsync(new StartWorkflowInstanceRequest(workflow.Id), _employeeId);
        var task = Assert.Single(store.HumanTasks);

        await taskService.ClaimTaskAsync(task.Id, _approver1Id, SystemRoles.Approver);
        var reject = await taskService.RejectTaskAsync(
            task.Id,
            new TaskDecisionRequest("Trying to reject."),
            _approver1Id,
            SystemRoles.Approver);

        Assert.False(reject.Succeeded);
        Assert.Equal(EngineFailureReason.ValidationError, reject.FailureReason);
        Assert.Equal(HumanTaskStatus.Claimed, store.HumanTasks[0].Status);
    }

    [Fact]
    public async Task UnauthorizedAccess_DifferentRoleOrDifferentClaimant_ReturnsForbidden()
    {
        var (store, engine, taskService, workflow) = SetupApprovalScenario(allowRejection: true, withReworkOnReject: false);
        var wrongRoleApproverId = Guid.NewGuid();
        store.UserRoles[wrongRoleApproverId] = _otherRoleId;

        await engine.StartWorkflowAsync(new StartWorkflowInstanceRequest(workflow.Id), _employeeId);
        var task = Assert.Single(store.HumanTasks);

        // Employee cannot claim
        var empClaim = await taskService.ClaimTaskAsync(task.Id, _employeeId, SystemRoles.Employee);
        Assert.False(empClaim.Succeeded);
        Assert.Equal(EngineFailureReason.Forbidden, empClaim.FailureReason);

        // Wrong role approver cannot claim
        var wrongRoleClaim = await taskService.ClaimTaskAsync(task.Id, wrongRoleApproverId, SystemRoles.Approver);
        Assert.False(wrongRoleClaim.Succeeded);
        Assert.Equal(EngineFailureReason.Forbidden, wrongRoleClaim.FailureReason);

        // Approver 1 claims task; Approver 2 cannot approve or see it in accessible list
        await taskService.ClaimTaskAsync(task.Id, _approver1Id, SystemRoles.Approver);

        var approver2Tasks = await taskService.GetAccessibleTasksAsync(_approver2Id, SystemRoles.Approver);
        Assert.Empty(approver2Tasks);

        var approver2Approve = await taskService.ApproveTaskAsync(task.Id, null, _approver2Id, SystemRoles.Approver);
        Assert.False(approver2Approve.Succeeded);
        Assert.Equal(EngineFailureReason.Forbidden, approver2Approve.FailureReason);

        // Even Admin cannot approve a task claimed by another user
        var adminApprove = await taskService.ApproveTaskAsync(task.Id, null, _adminUserId, SystemRoles.Admin);
        Assert.False(adminApprove.Succeeded);
        Assert.Equal(EngineFailureReason.Forbidden, adminApprove.FailureReason);
    }

    [Fact]
    public async Task DuplicateDecisionOrUnclaimedApproval_ReturnsConflict()
    {
        var (store, engine, taskService, workflow) = SetupApprovalScenario(allowRejection: true, withReworkOnReject: false);

        await engine.StartWorkflowAsync(new StartWorkflowInstanceRequest(workflow.Id), _employeeId);
        var task = Assert.Single(store.HumanTasks);

        // Cannot approve unclaimed Pending task
        var unclaimedApprove = await taskService.ApproveTaskAsync(task.Id, null, _approver1Id, SystemRoles.Approver);
        Assert.False(unclaimedApprove.Succeeded);
        Assert.Equal(EngineFailureReason.Conflict, unclaimedApprove.FailureReason);

        // Claim and approve
        await taskService.ClaimTaskAsync(task.Id, _approver1Id, SystemRoles.Approver);
        var firstApprove = await taskService.ApproveTaskAsync(task.Id, null, _approver1Id, SystemRoles.Approver);
        Assert.True(firstApprove.Succeeded);

        // Duplicate approve or reject returns Conflict
        var secondApprove = await taskService.ApproveTaskAsync(task.Id, null, _approver1Id, SystemRoles.Approver);
        Assert.False(secondApprove.Succeeded);
        Assert.Equal(EngineFailureReason.Conflict, secondApprove.FailureReason);

        var secondReject = await taskService.RejectTaskAsync(task.Id, null, _approver1Id, SystemRoles.Approver);
        Assert.False(secondReject.Succeeded);
        Assert.Equal(EngineFailureReason.Conflict, secondReject.FailureReason);
    }

    private (
        InMemoryWorkflowExecutionStore Store,
        WorkflowEngineService Engine,
        HumanTaskService TaskService,
        WorkflowDefinition Workflow)
        SetupApprovalScenario(bool allowRejection, bool withReworkOnReject)
    {
        var store = new InMemoryWorkflowExecutionStore();
        store.UserRoles[_employeeId] = _employeeRoleId;
        store.UserRoles[_approver1Id] = _approverRoleId;
        store.UserRoles[_approver2Id] = _approverRoleId;
        store.RoleNames[_approverRoleId] = SystemRoles.Approver;

        var workflow = WorkflowEngineServiceTests.BuildPublishedWorkflow(
            "TASK-FLOW",
            steps =>
            {
                var start = WorkflowEngineServiceTests.MakeStep("start", WorkflowStepType.Start, 1);
                var approval = WorkflowEngineServiceTests.MakeStep(
                    "manager_approval",
                    WorkflowStepType.HumanApproval,
                    2,
                    _approverRoleId,
                    slaMinutes: 60,
                    allowRejection: allowRejection);
                var approvedEnd = WorkflowEngineServiceTests.MakeStep("approved_end", WorkflowStepType.End, 3);
                var rejectedEnd = WorkflowEngineServiceTests.MakeStep("rejected_end", WorkflowStepType.End, 4);

                steps.AddRange([start, approval, approvedEnd, rejectedEnd]);

                var transitions = new List<WorkflowTransition>
                {
                    WorkflowEngineServiceTests.MakeTransition(start, approval),
                    WorkflowEngineServiceTests.MakeTransition(approval, approvedEnd, TransitionTriggerType.OnApproved)
                };

                if (withReworkOnReject)
                {
                    var rework = WorkflowEngineServiceTests.MakeStep("rework_task", WorkflowStepType.AutomatedTask, 5);
                    steps.Add(rework);
                    transitions.Add(WorkflowEngineServiceTests.MakeTransition(approval, rework, TransitionTriggerType.OnRejected));
                    transitions.Add(WorkflowEngineServiceTests.MakeTransition(rework, approval));
                }
                else
                {
                    transitions.Add(WorkflowEngineServiceTests.MakeTransition(approval, rejectedEnd, TransitionTriggerType.OnRejected));
                }

                return transitions;
            });

        store.Workflows.Add(workflow);

        var resolver = new TransitionResolver(new ConditionEvaluator());
        var engine = new WorkflowEngineService(
            store,
            resolver,
            Options.Create(new WorkflowEngineOptions { MaxStepsPerExecution = 25 }),
            NullLogger<WorkflowEngineService>.Instance);
        var taskService = new HumanTaskService(
            store,
            engine,
            NullLogger<HumanTaskService>.Instance);

        return (store, engine, taskService, workflow);
    }
}
