using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using WorkWeave.API.Domain.Constants;
using WorkWeave.API.Domain.Entities;
using WorkWeave.API.Domain.Enums;
using WorkWeave.API.Workflows.Engine;
using WorkWeave.API.Workflows.Models;

namespace WorkWeave.API.Tests;

public class WorkflowEngineServiceTests
{
    private readonly Guid _adminUserId = Guid.NewGuid();
    private readonly Guid _employeeUserId = Guid.NewGuid();
    private readonly Guid _approverUserId = Guid.NewGuid();
    private readonly Guid _approverRoleId = Guid.NewGuid();
    private readonly Guid _employeeRoleId = Guid.NewGuid();

    [Fact]
    public async Task StartWorkflowAsync_SequentialWorkflow_CompletesAndLogsAuditTrail()
    {
        var store = CreateStore();
        var definition = BuildPublishedWorkflow(
            "SEQ-01",
            steps =>
            {
                var start = MakeStep("start", WorkflowStepType.Start, 1);
                var auto = MakeStep("enrich", WorkflowStepType.AutomatedTask, 2);
                var notify = MakeStep("notify", WorkflowStepType.Notification, 3);
                var end = MakeStep("end", WorkflowStepType.End, 4);
                steps.AddRange([start, auto, notify, end]);
                return
                [
                    MakeTransition(start, auto),
                    MakeTransition(auto, notify),
                    MakeTransition(notify, end)
                ];
            });
        store.Workflows.Add(definition);

        var engine = CreateEngine(store, maxSteps: 20);
        var result = await engine.StartWorkflowAsync(
            new StartWorkflowInstanceRequest(definition.Id, "CORR-1", WorkflowPriority.Normal),
            _employeeUserId);

        Assert.True(result.Succeeded);
        Assert.NotNull(result.Data);
        Assert.Equal(WorkflowInstanceStatus.Completed, result.Data.Status);
        Assert.Equal("end", result.Data.CurrentStepKey);
        Assert.Equal(4, result.Data.StepExecutions.Count);
        Assert.All(result.Data.StepExecutions, se => Assert.Equal(StepExecutionStatus.Completed, se.Status));
        Assert.Contains(result.Data.EventLogs, e => e.EventType == WorkflowEventType.InstanceCreated);
        Assert.Contains(result.Data.EventLogs, e => e.EventType == WorkflowEventType.InstanceStarted);
        Assert.Contains(result.Data.EventLogs, e => e.EventType == WorkflowEventType.InstanceCompleted);
        Assert.Equal(3, result.Data.EventLogs.Count(e => e.EventType == WorkflowEventType.TransitionEvaluated));
    }

    [Fact]
    public async Task StartWorkflowAsync_ConditionalBranching_RoutesBasedOnInputPayload()
    {
        var store = CreateStore();
        var definition = BuildPublishedWorkflow(
            "COND-01",
            steps =>
            {
                var start = MakeStep("start", WorkflowStepType.Start, 1);
                var decision = MakeStep("route", WorkflowStepType.Decision, 2);
                var fastTrack = MakeStep("auto_approve", WorkflowStepType.AutomatedTask, 3);
                var escalate = MakeStep("escalate_notify", WorkflowStepType.Notification, 4);
                var endFast = MakeStep("end_fast", WorkflowStepType.End, 5);
                var endEscalate = MakeStep("end_escalate", WorkflowStepType.End, 6);
                steps.AddRange([start, decision, fastTrack, escalate, endFast, endEscalate]);
                return
                [
                    MakeTransition(start, decision),
                    MakeTransition(decision, escalate, TransitionTriggerType.Conditional, "amount >= 5000", priority: 1),
                    MakeTransition(decision, fastTrack, TransitionTriggerType.Sequential, isDefault: true, priority: 2),
                    MakeTransition(fastTrack, endFast),
                    MakeTransition(escalate, endEscalate)
                ];
            });
        store.Workflows.Add(definition);

        var engine = CreateEngine(store, maxSteps: 20);

        var highAmount = await engine.StartWorkflowAsync(
            new StartWorkflowInstanceRequest(definition.Id, InputPayloadJson: """{"amount": 7500}"""),
            _employeeUserId);

        Assert.True(highAmount.Succeeded);
        Assert.Equal(WorkflowInstanceStatus.Completed, highAmount.Data!.Status);
        Assert.Equal("end_escalate", highAmount.Data.CurrentStepKey);
        Assert.Contains(highAmount.Data.StepExecutions, s => s.StepKey == "escalate_notify");
        Assert.DoesNotContain(highAmount.Data.StepExecutions, s => s.StepKey == "auto_approve");

        var lowAmount = await engine.StartWorkflowAsync(
            new StartWorkflowInstanceRequest(definition.Id, InputPayloadJson: """{"amount": 500}"""),
            _employeeUserId);

        Assert.True(lowAmount.Succeeded);
        Assert.Equal("end_fast", lowAmount.Data!.CurrentStepKey);
        Assert.Contains(lowAmount.Data.StepExecutions, s => s.StepKey == "auto_approve");
    }

    [Fact]
    public async Task StartWorkflowAsync_HumanApprovalStep_PausesExecutionAndCreatesTask()
    {
        var store = CreateStore();
        var definition = BuildPublishedWorkflow(
            "APPROVAL-01",
            steps =>
            {
                var start = MakeStep("start", WorkflowStepType.Start, 1);
                var approval = MakeStep("manager_approval", WorkflowStepType.HumanApproval, 2, _approverRoleId, slaMinutes: 60);
                var end = MakeStep("end", WorkflowStepType.End, 3);
                steps.AddRange([start, approval, end]);
                return
                [
                    MakeTransition(start, approval),
                    MakeTransition(approval, end, TransitionTriggerType.OnApproved)
                ];
            });
        store.Workflows.Add(definition);

        var engine = CreateEngine(store, maxSteps: 20);
        var result = await engine.StartWorkflowAsync(
            new StartWorkflowInstanceRequest(definition.Id),
            _employeeUserId);

        Assert.True(result.Succeeded);
        Assert.Equal(WorkflowInstanceStatus.WaitingForApproval, result.Data!.Status);
        Assert.Equal("manager_approval", result.Data.CurrentStepKey);
        Assert.Null(result.Data.CompletedAtUtc);

        var pausedStep = Assert.Single(result.Data.StepExecutions, s => s.StepKey == "manager_approval");
        Assert.Equal(StepExecutionStatus.WaitingForHuman, pausedStep.Status);
        Assert.Single(store.HumanTasks);
        Assert.Equal(_approverRoleId, store.HumanTasks[0].AssignedRoleId);
        Assert.Contains(result.Data.EventLogs, e => e.EventType == WorkflowEventType.TaskAssigned);
    }

    [Fact]
    public async Task StartWorkflowAsync_InfiniteLoop_HaltsAtMaxStepLimitAndFails()
    {
        var store = CreateStore();
        var definition = BuildPublishedWorkflow(
            "LOOP-01",
            steps =>
            {
                var start = MakeStep("start", WorkflowStepType.Start, 1);
                var stepA = MakeStep("step_a", WorkflowStepType.AutomatedTask, 2);
                var stepB = MakeStep("step_b", WorkflowStepType.AutomatedTask, 3);
                var end = MakeStep("end", WorkflowStepType.End, 4);
                steps.AddRange([start, stepA, stepB, end]);
                return
                [
                    MakeTransition(start, stepA),
                    MakeTransition(stepA, stepB),
                    MakeTransition(stepB, stepA)
                ];
            });
        store.Workflows.Add(definition);

        var engine = CreateEngine(store, maxSteps: 4);
        var result = await engine.StartWorkflowAsync(
            new StartWorkflowInstanceRequest(definition.Id),
            _employeeUserId);

        Assert.True(result.Succeeded);
        Assert.Equal(WorkflowInstanceStatus.Failed, result.Data!.Status);
        Assert.Equal(4, result.Data.StepExecutions.Count);
        Assert.Contains("maximum step limit (4)", result.Data.OutcomeReason, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(result.Data.EventLogs, e => e.EventType == WorkflowEventType.InstanceFailed);
    }

    [Fact]
    public async Task StartWorkflowAsync_DraftOnlyWorkflow_ReturnsConflict()
    {
        var store = CreateStore();
        var definition = BuildPublishedWorkflow("DRAFT-01", steps =>
        {
            var start = MakeStep("start", WorkflowStepType.Start, 1);
            var end = MakeStep("end", WorkflowStepType.End, 2);
            steps.AddRange([start, end]);
            return [MakeTransition(start, end)];
        }, versionStatus: WorkflowVersionStatus.Draft);
        store.Workflows.Add(definition);

        var engine = CreateEngine(store, maxSteps: 20);
        var result = await engine.StartWorkflowAsync(
            new StartWorkflowInstanceRequest(definition.Id),
            _employeeUserId);

        Assert.False(result.Succeeded);
        Assert.Equal(EngineFailureReason.Conflict, result.FailureReason);
    }

    [Fact]
    public async Task GetInstancesAndById_EnforcesRoleBasedVisibility()
    {
        var store = CreateStore();
        var otherEmployeeId = Guid.NewGuid();
        store.UserRoles[otherEmployeeId] = _employeeRoleId;

        var approvalWorkflow = BuildPublishedWorkflow(
            "RBAC-01",
            steps =>
            {
                var start = MakeStep("start", WorkflowStepType.Start, 1);
                var approval = MakeStep("approve", WorkflowStepType.HumanApproval, 2, _approverRoleId);
                var end = MakeStep("end", WorkflowStepType.End, 3);
                steps.AddRange([start, approval, end]);
                return [MakeTransition(start, approval), MakeTransition(approval, end, TransitionTriggerType.OnApproved)];
            });
        store.Workflows.Add(approvalWorkflow);

        var engine = CreateEngine(store, maxSteps: 20);

        var empInstance = (await engine.StartWorkflowAsync(
            new StartWorkflowInstanceRequest(approvalWorkflow.Id), _employeeUserId)).Data!;

        var otherEmpInstance = (await engine.StartWorkflowAsync(
            new StartWorkflowInstanceRequest(approvalWorkflow.Id), otherEmployeeId)).Data!;

        var empList = await engine.GetInstancesAsync(_employeeUserId, SystemRoles.Employee);
        Assert.Single(empList);
        Assert.Equal(empInstance.Id, empList[0].Id);

        var empForbidden = await engine.GetInstanceByIdAsync(otherEmpInstance.Id, _employeeUserId, SystemRoles.Employee);
        Assert.False(empForbidden.Succeeded);
        Assert.Equal(EngineFailureReason.Forbidden, empForbidden.FailureReason);

        var approverList = await engine.GetInstancesAsync(_approverUserId, SystemRoles.Approver);
        Assert.Equal(2, approverList.Count);
        var approverAccess = await engine.GetInstanceByIdAsync(empInstance.Id, _approverUserId, SystemRoles.Approver);
        Assert.True(approverAccess.Succeeded);

        var adminList = await engine.GetInstancesAsync(_adminUserId, SystemRoles.Admin);
        Assert.Equal(2, adminList.Count);
    }

    private InMemoryWorkflowExecutionStore CreateStore()
    {
        var store = new InMemoryWorkflowExecutionStore();
        store.UserRoles[_employeeUserId] = _employeeRoleId;
        store.UserRoles[_approverUserId] = _approverRoleId;
        return store;
    }

    private static WorkflowEngineService CreateEngine(InMemoryWorkflowExecutionStore store, int maxSteps)
    {
        var evaluator = new ConditionEvaluator();
        var resolver = new TransitionResolver(evaluator);
        return new WorkflowEngineService(
            store,
            resolver,
            Options.Create(new WorkflowEngineOptions { MaxStepsPerExecution = maxSteps }),
            NullLogger<WorkflowEngineService>.Instance);
    }

    internal static WorkflowDefinition BuildPublishedWorkflow(
        string code,
        Func<List<WorkflowStep>, List<WorkflowTransition>> buildGraph,
        WorkflowVersionStatus versionStatus = WorkflowVersionStatus.Published)
    {
        var defId = Guid.NewGuid();
        var verId = Guid.NewGuid();
        var steps = new List<WorkflowStep>();
        var transitions = buildGraph(steps);

        foreach (var s in steps) s.WorkflowVersionId = verId;
        foreach (var t in transitions) t.WorkflowVersionId = verId;

        var version = new WorkflowVersion
        {
            Id = verId,
            WorkflowDefinitionId = defId,
            VersionNumber = 1,
            Status = versionStatus,
            Steps = steps,
            Transitions = transitions
        };

        return new WorkflowDefinition
        {
            Id = defId,
            Code = code,
            Name = code,
            IsActive = true,
            Versions = [version]
        };
    }

    internal static WorkflowStep MakeStep(
        string key,
        WorkflowStepType type,
        int order,
        Guid? assignedRoleId = null,
        int? slaMinutes = null,
        bool allowRejection = false) =>
        new()
        {
            Id = Guid.NewGuid(),
            StepKey = key,
            Name = key,
            StepType = type,
            SequenceOrder = order,
            AssignedRoleId = assignedRoleId,
            SlaMinutes = slaMinutes,
            RequiresApproval = type == WorkflowStepType.HumanApproval,
            AllowRejection = allowRejection,
            OutgoingTransitions = new List<WorkflowTransition>()
        };

    internal static WorkflowTransition MakeTransition(
        WorkflowStep from,
        WorkflowStep to,
        TransitionTriggerType trigger = TransitionTriggerType.Sequential,
        string? condition = null,
        bool isDefault = false,
        int priority = 0)
    {
        var transition = new WorkflowTransition
        {
            Id = Guid.NewGuid(),
            FromStepId = from.Id,
            ToStepId = to.Id,
            FromStep = from,
            ToStep = to,
            TriggerType = trigger,
            ConditionExpression = condition,
            IsDefault = isDefault,
            Priority = priority
        };
        from.OutgoingTransitions.Add(transition);
        return transition;
    }
}
