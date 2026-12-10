using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using WorkWeave.API.Domain.Entities;
using WorkWeave.API.Domain.Enums;
using WorkWeave.API.Workflows.Engine;
using WorkWeave.API.Workflows.Models;
using WorkWeave.API.Workflows.Sla;

namespace WorkWeave.API.Tests;

public class SlaMonitorServiceTests
{
    private readonly Guid _employeeId = Guid.NewGuid();
    private readonly Guid _approverRoleId = Guid.NewGuid();

    [Fact]
    public async Task ProcessOverdueTasksAsync_WithoutTimeoutTransition_MarksSlaBreachedOnce()
    {
        var (store, engine, slaService, workflow) = SetupSlaScenario(includeTimeoutTransition: false, slaMinutes: 15);

        await engine.StartWorkflowAsync(new StartWorkflowInstanceRequest(workflow.Id), _employeeId);
        var task = Assert.Single(store.HumanTasks);

        // Before due date: nothing processed
        var beforeDue = await slaService.ProcessOverdueTasksAsync(task.CreatedAtUtc.AddMinutes(5));
        Assert.Equal(0, beforeDue);
        Assert.False(store.StepExecutions.First(s => s.Id == task.StepExecutionId).IsSlaBreached);

        // Past due date: breach recorded, task stays Pending for approver
        var afterDue = await slaService.ProcessOverdueTasksAsync(task.CreatedAtUtc.AddMinutes(20));
        Assert.Equal(1, afterDue);
        Assert.Equal(HumanTaskStatus.Pending, task.Status);
        Assert.Equal(WorkflowInstanceStatus.WaitingForApproval, store.Instances[0].Status);
        Assert.True(store.StepExecutions.First(s => s.Id == task.StepExecutionId).IsSlaBreached);
        Assert.Single(store.EventLogs, e => e.EventType == WorkflowEventType.SlaBreached);

        // Subsequent poll must not duplicate SLA breach logging
        var secondPoll = await slaService.ProcessOverdueTasksAsync(task.CreatedAtUtc.AddMinutes(30));
        Assert.Equal(0, secondPoll);
        Assert.Single(store.EventLogs, e => e.EventType == WorkflowEventType.SlaBreached);
    }

    [Fact]
    public async Task ProcessOverdueTasksAsync_WithTimeoutTransition_ExpiresTaskAndResumesWorkflowWithoutDuplicates()
    {
        var (store, engine, slaService, workflow) = SetupSlaScenario(includeTimeoutTransition: true, slaMinutes: 10);

        await engine.StartWorkflowAsync(new StartWorkflowInstanceRequest(workflow.Id), _employeeId);
        var task = Assert.Single(store.HumanTasks);

        var processed = await slaService.ProcessOverdueTasksAsync(task.CreatedAtUtc.AddMinutes(15));
        Assert.Equal(1, processed);

        Assert.Equal(HumanTaskStatus.Expired, task.Status);
        Assert.NotNull(task.CompletedAtUtc);

        var timedOutStepExec = store.StepExecutions.First(s => s.Id == task.StepExecutionId);
        Assert.Equal(StepExecutionStatus.TimedOut, timedOutStepExec.Status);
        Assert.True(timedOutStepExec.IsSlaBreached);
        Assert.NotNull(timedOutStepExec.TakenTransitionId);

        var instance = Assert.Single(store.Instances);
        Assert.Equal(WorkflowInstanceStatus.Completed, instance.Status);
        var instanceDetail = (await store.GetInstanceWithDetailsAsync(instance.Id))!.Detail;
        Assert.Contains(instanceDetail.StepExecutions, s => s.StepKey == "escalate_timeout");
        Assert.Single(store.EventLogs, e => e.EventType == WorkflowEventType.SlaBreached);
        Assert.Contains(store.EventLogs, e => e.EventType == WorkflowEventType.TransitionEvaluated && e.ToStepKey == "escalate_timeout");
        Assert.Contains(store.EventLogs, e => e.EventType == WorkflowEventType.InstanceCompleted);

        // Second poll does nothing
        var secondPoll = await slaService.ProcessOverdueTasksAsync(task.CreatedAtUtc.AddMinutes(25));
        Assert.Equal(0, secondPoll);
        Assert.Single(store.EventLogs, e => e.EventType == WorkflowEventType.SlaBreached);
    }

    private (
        InMemoryWorkflowExecutionStore Store,
        WorkflowEngineService Engine,
        SlaMonitorService SlaService,
        WorkflowDefinition Workflow)
        SetupSlaScenario(bool includeTimeoutTransition, int slaMinutes)
    {
        var store = new InMemoryWorkflowExecutionStore();

        var workflow = WorkflowEngineServiceTests.BuildPublishedWorkflow(
            "SLA-FLOW",
            steps =>
            {
                var start = WorkflowEngineServiceTests.MakeStep("start", WorkflowStepType.Start, 1);
                var approval = WorkflowEngineServiceTests.MakeStep(
                    "approval",
                    WorkflowStepType.HumanApproval,
                    2,
                    _approverRoleId,
                    slaMinutes: slaMinutes);
                var approvedEnd = WorkflowEngineServiceTests.MakeStep("approved_end", WorkflowStepType.End, 3);
                steps.AddRange([start, approval, approvedEnd]);

                var transitions = new List<WorkflowTransition>
                {
                    WorkflowEngineServiceTests.MakeTransition(start, approval),
                    WorkflowEngineServiceTests.MakeTransition(approval, approvedEnd, TransitionTriggerType.OnApproved)
                };

                if (includeTimeoutTransition)
                {
                    var escalate = WorkflowEngineServiceTests.MakeStep("escalate_timeout", WorkflowStepType.Notification, 4);
                    var timeoutEnd = WorkflowEngineServiceTests.MakeStep("timeout_end", WorkflowStepType.End, 5);
                    steps.AddRange([escalate, timeoutEnd]);
                    transitions.Add(WorkflowEngineServiceTests.MakeTransition(approval, escalate, TransitionTriggerType.OnTimeout));
                    transitions.Add(WorkflowEngineServiceTests.MakeTransition(escalate, timeoutEnd));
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
        var slaService = new SlaMonitorService(
            store,
            resolver,
            engine,
            NullLogger<SlaMonitorService>.Instance);

        return (store, engine, slaService, workflow);
    }
}
