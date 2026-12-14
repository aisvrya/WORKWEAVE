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

public class ProcessIntelligenceServiceTests
{
    private readonly Guid _adminId = Guid.NewGuid();
    private readonly Guid _employee1Id = Guid.NewGuid();
    private readonly Guid _employee2Id = Guid.NewGuid();
    private readonly Guid _approver1Id = Guid.NewGuid();
    private readonly Guid _approver2Id = Guid.NewGuid();
    private readonly Guid _employeeRoleId = Guid.NewGuid();
    private readonly Guid _approverRole1Id = Guid.NewGuid();
    private readonly Guid _approverRole2Id = Guid.NewGuid();

    [Fact]
    public async Task AnalyticsOverviewAndWorkflowMetrics_ComputesCountsRatesDurationsSlaAndRework()
    {
        var (store, engine, taskService, slaService, analytics, invoiceWf, simpleWf) = CreateTestHarness();

        // 1. Employee 1: Invoice -> approved -> Completed
        var inst1 = (await engine.StartWorkflowAsync(
            new StartWorkflowInstanceRequest(invoiceWf.Id, InputPayloadJson: """{"amount": 2500}"""),
            _employee1Id)).Data!;
        var t1 = store.HumanTasks.First(t => t.WorkflowInstanceId == inst1.Id);
        await taskService.ClaimTaskAsync(t1.Id, _approver1Id, SystemRoles.Approver);
        await taskService.ApproveTaskAsync(t1.Id, new TaskDecisionRequest("OK"), _approver1Id, SystemRoles.Approver);

        // 2. Employee 1: Invoice -> rejected once (rework) -> approved -> Completed + SLA breach
        var inst2 = (await engine.StartWorkflowAsync(
            new StartWorkflowInstanceRequest(invoiceWf.Id, InputPayloadJson: """{"amount": 3000}"""),
            _employee1Id)).Data!;
        var t2 = store.HumanTasks.First(t => t.WorkflowInstanceId == inst2.Id);
        await taskService.ClaimTaskAsync(t2.Id, _approver1Id, SystemRoles.Approver);
        await taskService.RejectTaskAsync(t2.Id, new TaskDecisionRequest("Fix PO"), _approver1Id, SystemRoles.Approver);

        // Second attempt task for inst2 breaches SLA, then gets approved
        var t2Retry = store.HumanTasks.Last(t => t.WorkflowInstanceId == inst2.Id);
        await slaService.ProcessOverdueTasksAsync(t2Retry.DueAtUtc!.Value.AddMinutes(5));
        await taskService.ClaimTaskAsync(t2Retry.Id, _approver1Id, SystemRoles.Approver);
        await taskService.ApproveTaskAsync(t2Retry.Id, new TaskDecisionRequest("Fixed"), _approver1Id, SystemRoles.Approver);

        // 3. Employee 2: Simple workflow -> Completed
        var inst3 = (await engine.StartWorkflowAsync(
            new StartWorkflowInstanceRequest(simpleWf.Id),
            _employee2Id)).Data!;

        // 4. Employee 2: Invoice -> Failed (invalid condition or explicit failure simulation) + Pending/Waiting
        var inst4 = (await engine.StartWorkflowAsync(
            new StartWorkflowInstanceRequest(invoiceWf.Id, InputPayloadJson: """{"amount": 900}"""),
            _employee2Id)).Data!;

        // Seed deterministic durations & completion timestamps on stored entities to test exact math
        SetStepDuration(store, inst1.Id, "start", 10);
        SetStepDuration(store, inst1.Id, "validate", 40);
        SetStepDuration(store, inst1.Id, "approval", 200);
        SetStepDuration(store, inst1.Id, "end", 5);
        SetInstanceTimestamps(store, inst1.Id, DateTimeOffset.UtcNow.AddMinutes(-10), durationMs: 1000);

        SetStepDuration(store, inst2.Id, "start", 12);
        SetStepDuration(store, inst2.Id, "validate", 50);
        SetStepDuration(store, inst2.Id, "approval", 400);
        SetStepDuration(store, inst2.Id, "rework", 80);
        SetStepDuration(store, inst2.Id, "end", 8);
        SetInstanceTimestamps(store, inst2.Id, DateTimeOffset.UtcNow.AddMinutes(-5), durationMs: 3000);

        // Overview for Admin across all workflows
        var overviewResult = await analytics.GetOverviewAsync(new AnalyticsFilterRequest(), _adminId, SystemRoles.Admin);
        Assert.True(overviewResult.Succeeded);
        var overview = overviewResult.Data!;

        Assert.Equal(2, overview.AccessibleWorkflowCount);
        Assert.Equal(4, overview.Summary.TotalInstances);
        Assert.Equal(3, overview.Summary.CompletedCount);
        Assert.Equal(1, overview.Summary.WaitingForApprovalCount);
        Assert.Equal(75.0, overview.Summary.CompletionRatePercent);
        Assert.Equal(1, overview.Summary.SlaBreachCount);
        Assert.Equal(1, overview.Summary.SlaBreachedInstanceCount);
        Assert.Equal(25.0, overview.Summary.SlaBreachPercentage);
        Assert.Equal(1, overview.Summary.ReworkCount);

        // Workflow-specific Invoice analytics
        var wfResult = await analytics.GetWorkflowAnalyticsAsync(
            invoiceWf.Id, new AnalyticsFilterRequest(), _adminId, SystemRoles.Admin);
        Assert.True(wfResult.Succeeded);
        var wfAnalytics = wfResult.Data!;

        Assert.Equal(3, wfAnalytics.Summary.TotalInstances);
        Assert.Equal(2, wfAnalytics.Summary.CompletedCount);
        Assert.Equal(1, wfAnalytics.Summary.WaitingForApprovalCount);
        Assert.Equal(66.67, wfAnalytics.Summary.CompletionRatePercent);
        Assert.Equal(2000.0, wfAnalytics.Summary.AverageCompletionTimeMs); // (1000 + 3000) / 2
        Assert.Equal(1, wfAnalytics.Summary.SlaBreachCount);
        Assert.Equal(33.33, wfAnalytics.Summary.SlaBreachPercentage);
        Assert.Equal(1, wfAnalytics.Summary.ReworkCount);

        // Frequent execution paths
        Assert.NotEmpty(wfAnalytics.FrequentPaths);
        Assert.Contains(wfAnalytics.FrequentPaths, p => p.Path == "start -> validate -> approval -> end");
        Assert.Contains(wfAnalytics.FrequentPaths, p => p.Path == "start -> validate -> approval -> rework -> approval -> end");

        // Bottlenecks ranking (approval avg 400ms must be #1 slowest) + WorkflowCode populated
        var bottlenecksResult = await analytics.GetWorkflowBottlenecksAsync(
            invoiceWf.Id, new AnalyticsFilterRequest(), _adminId, SystemRoles.Admin);
        Assert.True(bottlenecksResult.Succeeded);
        Assert.Equal(invoiceWf.Code, bottlenecksResult.Data!.WorkflowCode);
        Assert.All(bottlenecksResult.Data.Bottlenecks, b => Assert.Equal(invoiceWf.Code, b.WorkflowCode));
        Assert.All(wfAnalytics.StepMetrics, s => Assert.Equal(invoiceWf.Code, s.WorkflowCode));
        var topBottleneck = bottlenecksResult.Data.Bottlenecks[0];
        Assert.Equal(1, topBottleneck.Rank);
        Assert.Equal("approval", topBottleneck.StepKey);
        Assert.Equal(333.33, topBottleneck.AverageDurationMs);
        Assert.Equal(200, topBottleneck.MinDurationMs);
        Assert.Equal(400, topBottleneck.MaxDurationMs);

        // Rework report
        var reworkResult = await analytics.GetWorkflowReworkAsync(
            invoiceWf.Id, new AnalyticsFilterRequest(), _adminId, SystemRoles.Admin);
        Assert.True(reworkResult.Succeeded);
        Assert.Equal(3, reworkResult.Data!.TotalInstances);
        Assert.Equal(1, reworkResult.Data.InstancesWithReworkCount);
        Assert.Equal(33.33, reworkResult.Data.ReworkRatePercent);
        Assert.Equal(1, reworkResult.Data.TotalReworkExecutions);
        var approvalRework = Assert.Single(reworkResult.Data.Steps, s => s.StepKey == "approval");
        Assert.Equal(1, approvalRework.ReworkCount);
        Assert.Equal(2, approvalRework.MaxAttemptNumber);

        // Directly-Follows Graph
        var dfgResult = await analytics.GetWorkflowProcessGraphAsync(
            invoiceWf.Id, new AnalyticsFilterRequest(), _adminId, SystemRoles.Admin);
        Assert.True(dfgResult.Succeeded);
        var dfg = dfgResult.Data!;
        Assert.Equal(3, dfg.TotalInstancesAnalyzed);
        Assert.Contains(dfg.Edges, e => e.SourceStepKey == "start" && e.TargetStepKey == "validate" && e.Frequency == 3);
        Assert.Contains(dfg.Edges, e => e.SourceStepKey == "validate" && e.TargetStepKey == "approval" && e.Frequency == 3);
        Assert.Contains(dfg.Edges, e => e.SourceStepKey == "approval" && e.TargetStepKey == "rework" && e.Frequency == 1);
        Assert.Contains(dfg.Edges, e => e.SourceStepKey == "rework" && e.TargetStepKey == "approval" && e.Frequency == 1);
        Assert.Contains(dfg.Edges, e => e.SourceStepKey == "approval" && e.TargetStepKey == "end" && e.Frequency == 2);
    }

    [Fact]
    public async Task AnalyticsFilters_DateRangeAndStatus_FilterResultsAccurately()
    {
        var (store, engine, _, _, analytics, _, simpleWf) = CreateTestHarness();

        var oldTime = DateTimeOffset.UtcNow.AddDays(-10);
        var recentTime = DateTimeOffset.UtcNow.AddHours(-2);

        var oldInst = (await engine.StartWorkflowAsync(new StartWorkflowInstanceRequest(simpleWf.Id), _employee1Id)).Data!;
        var recentInst = (await engine.StartWorkflowAsync(new StartWorkflowInstanceRequest(simpleWf.Id), _employee1Id)).Data!;

        SetInstanceTimestamps(store, oldInst.Id, oldTime, 500);
        SetInstanceTimestamps(store, recentInst.Id, recentTime, 1200);

        // Date filter excludes oldInst
        var recentOnly = await analytics.GetWorkflowAnalyticsAsync(
            simpleWf.Id,
            new AnalyticsFilterRequest(FromUtc: DateTimeOffset.UtcNow.AddDays(-1), ToUtc: DateTimeOffset.UtcNow),
            _adminId,
            SystemRoles.Admin);

        Assert.True(recentOnly.Succeeded);
        Assert.Equal(1, recentOnly.Data!.Summary.TotalInstances);
        Assert.Equal(1200.0, recentOnly.Data.Summary.AverageCompletionTimeMs);

        // Status filter: Rejected returns 0
        var rejectedOnly = await analytics.GetWorkflowAnalyticsAsync(
            simpleWf.Id,
            new AnalyticsFilterRequest(Status: WorkflowInstanceStatus.Rejected),
            _adminId,
            SystemRoles.Admin);

        Assert.True(rejectedOnly.Succeeded);
        Assert.Equal(0, rejectedOnly.Data!.Summary.TotalInstances);

        // Invalid date range returns ValidationError
        var invalidRange = await analytics.GetOverviewAsync(
            new AnalyticsFilterRequest(FromUtc: DateTimeOffset.UtcNow, ToUtc: DateTimeOffset.UtcNow.AddDays(-1)),
            _adminId,
            SystemRoles.Admin);

        Assert.False(invalidRange.Succeeded);
        Assert.Equal(EngineFailureReason.ValidationError, invalidRange.FailureReason);
    }

    [Fact]
    public async Task AnalyticsSecurity_EnforcesRoleBasedScopingAndHidesInactiveDraftWorkflows()
    {
        var (store, engine, _, _, analytics, invoiceWf, simpleWf) = CreateTestHarness();

        // Draft-only inactive workflow
        var secretDraftWf = WorkflowEngineServiceTests.BuildPublishedWorkflow(
            "SECRET-DRAFT",
            steps =>
            {
                var start = WorkflowEngineServiceTests.MakeStep("start", WorkflowStepType.Start, 1);
                var end = WorkflowEngineServiceTests.MakeStep("end", WorkflowStepType.End, 2);
                steps.AddRange([start, end]);
                return [WorkflowEngineServiceTests.MakeTransition(start, end)];
            },
            versionStatus: WorkflowVersionStatus.Draft);
        secretDraftWf.IsActive = false;
        store.Workflows.Add(secretDraftWf);

        // Employee 1 starts 1 invoice (assigned to ApproverRole1) and 1 simple workflow
        await engine.StartWorkflowAsync(new StartWorkflowInstanceRequest(invoiceWf.Id), _employee1Id);
        await engine.StartWorkflowAsync(new StartWorkflowInstanceRequest(simpleWf.Id), _employee1Id);

        // Employee 2 starts 1 invoice (assigned to ApproverRole1)
        await engine.StartWorkflowAsync(new StartWorkflowInstanceRequest(invoiceWf.Id), _employee2Id);

        // Employee 1 sees only their own 2 instances (not Employee 2's)
        var emp1Overview = await analytics.GetOverviewAsync(new AnalyticsFilterRequest(), _employee1Id, SystemRoles.Employee);
        Assert.True(emp1Overview.Succeeded);
        Assert.Equal(2, emp1Overview.Data!.Summary.TotalInstances);

        // Employee 2 sees only their own 1 instance
        var emp2Overview = await analytics.GetOverviewAsync(new AnalyticsFilterRequest(), _employee2Id, SystemRoles.Employee);
        Assert.True(emp2Overview.Succeeded);
        Assert.Equal(1, emp2Overview.Data!.Summary.TotalInstances);

        // Approver 1 (ApproverRole1) sees both invoice instances assigned to ApproverRole1, NOT Employee 1's simple workflow
        var approver1Overview = await analytics.GetOverviewAsync(new AnalyticsFilterRequest(), _approver1Id, SystemRoles.Approver);
        Assert.True(approver1Overview.Succeeded);
        Assert.Equal(2, approver1Overview.Data!.Summary.TotalInstances);
        Assert.All(approver1Overview.Data.WorkflowBreakdowns, b => Assert.Equal(invoiceWf.Id, b.WorkflowDefinitionId));

        // Approver 2 (ApproverRole2) has 0 tasks on invoiceWf or simpleWf -> sees 0 instances
        var approver2Overview = await analytics.GetOverviewAsync(new AnalyticsFilterRequest(), _approver2Id, SystemRoles.Approver);
        Assert.True(approver2Overview.Succeeded);
        Assert.Equal(0, approver2Overview.Data!.Summary.TotalInstances);

        // Non-Admin cannot view inactive/draft workflow analytics
        var forbidden = await analytics.GetWorkflowAnalyticsAsync(
            secretDraftWf.Id, new AnalyticsFilterRequest(), _employee1Id, SystemRoles.Employee);
        Assert.False(forbidden.Succeeded);
        Assert.Equal(EngineFailureReason.Forbidden, forbidden.FailureReason);

        // Admin can view all 3 instances and inactive draft workflow analytics
        var adminOverview = await analytics.GetOverviewAsync(new AnalyticsFilterRequest(), _adminId, SystemRoles.Admin);
        Assert.True(adminOverview.Succeeded);
        Assert.Equal(3, adminOverview.Data!.Summary.TotalInstances);
        Assert.Equal(3, adminOverview.Data.AccessibleWorkflowCount);
    }

    private (
        InMemoryWorkflowExecutionStore Store,
        WorkflowEngineService Engine,
        HumanTaskService TaskService,
        SlaMonitorService SlaService,
        ProcessIntelligenceService Analytics,
        WorkflowDefinition InvoiceWorkflow,
        WorkflowDefinition SimpleWorkflow)
        CreateTestHarness()
    {
        var store = new InMemoryWorkflowExecutionStore();
        store.UserRoles[_employee1Id] = _employeeRoleId;
        store.UserRoles[_employee2Id] = _employeeRoleId;
        store.UserRoles[_approver1Id] = _approverRole1Id;
        store.UserRoles[_approver2Id] = _approverRole2Id;
        store.RoleNames[_approverRole1Id] = SystemRoles.Approver;
        store.RoleNames[_approverRole2Id] = SystemRoles.Approver;

        var invoiceWf = WorkflowEngineServiceTests.BuildPublishedWorkflow(
            "INV-APPROVAL",
            steps =>
            {
                var start = WorkflowEngineServiceTests.MakeStep("start", WorkflowStepType.Start, 1);
                var validate = WorkflowEngineServiceTests.MakeStep("validate", WorkflowStepType.AutomatedTask, 2);
                var approval = WorkflowEngineServiceTests.MakeStep(
                    "approval", WorkflowStepType.HumanApproval, 3, _approverRole1Id, slaMinutes: 30, allowRejection: true);
                var rework = WorkflowEngineServiceTests.MakeStep("rework", WorkflowStepType.AutomatedTask, 4);
                var end = WorkflowEngineServiceTests.MakeStep("end", WorkflowStepType.End, 5);
                steps.AddRange([start, validate, approval, rework, end]);
                return
                [
                    WorkflowEngineServiceTests.MakeTransition(start, validate),
                    WorkflowEngineServiceTests.MakeTransition(validate, approval),
                    WorkflowEngineServiceTests.MakeTransition(approval, end, TransitionTriggerType.OnApproved),
                    WorkflowEngineServiceTests.MakeTransition(approval, rework, TransitionTriggerType.OnRejected),
                    WorkflowEngineServiceTests.MakeTransition(rework, approval)
                ];
            });

        var simpleWf = WorkflowEngineServiceTests.BuildPublishedWorkflow(
            "SIMPLE-AUTO",
            steps =>
            {
                var start = WorkflowEngineServiceTests.MakeStep("start", WorkflowStepType.Start, 1);
                var end = WorkflowEngineServiceTests.MakeStep("end", WorkflowStepType.End, 2);
                steps.AddRange([start, end]);
                return [WorkflowEngineServiceTests.MakeTransition(start, end)];
            });

        store.Workflows.AddRange([invoiceWf, simpleWf]);

        var resolver = new TransitionResolver(new ConditionEvaluator());
        var engine = new WorkflowEngineService(
            store, resolver, Options.Create(new WorkflowEngineOptions { MaxStepsPerExecution = 25 }),
            NullLogger<WorkflowEngineService>.Instance);
        var taskService = new HumanTaskService(store, engine, NullLogger<HumanTaskService>.Instance);
        var slaService = new SlaMonitorService(store, resolver, engine, NullLogger<SlaMonitorService>.Instance);

        var analyticsStore = new InMemoryProcessIntelligenceStore(store);
        var analytics = new ProcessIntelligenceService(
            analyticsStore,
            Options.Create(new AnalyticsOptions { MaxInstancesForPathAnalysis = 500, MaxExecutionPathsReturned = 10 }));

        return (store, engine, taskService, slaService, analytics, invoiceWf, simpleWf);
    }

    [Fact]
    public async Task AnalyticsSummary_TracksWaitingForRevisionCountAndExcludesFromCompleted()
    {
        var (store, engine, taskService, _, analytics, _, _) = CreateTestHarness();
        var revisionWf = WorkflowEngineServiceTests.BuildPublishedWorkflow(
            "REV-ANALYTICS",
            steps =>
            {
                var start = WorkflowEngineServiceTests.MakeStep("start", WorkflowStepType.Start, 1);
                var approve = WorkflowEngineServiceTests.MakeStep(
                    "manager_approval", WorkflowStepType.HumanApproval, 2, _approverRole1Id,
                    slaMinutes: 30, allowRejection: true);
                var revise = WorkflowEngineServiceTests.MakeStep("revise", WorkflowStepType.EmployeeRevision, 3);
                var end = WorkflowEngineServiceTests.MakeStep("end", WorkflowStepType.End, 4);
                steps.AddRange([start, approve, revise, end]);
                return
                [
                    WorkflowEngineServiceTests.MakeTransition(start, approve),
                    WorkflowEngineServiceTests.MakeTransition(approve, end, TransitionTriggerType.OnApproved),
                    WorkflowEngineServiceTests.MakeTransition(approve, revise, TransitionTriggerType.OnRejected),
                    WorkflowEngineServiceTests.MakeTransition(revise, approve)
                ];
            });
        store.Workflows.Add(revisionWf);

        // Instance 1: rejected into WaitingForRevision
        var inst1 = (await engine.StartWorkflowAsync(
            new StartWorkflowInstanceRequest(revisionWf.Id, InputPayloadJson: """{"days":8}"""), _employee1Id)).Data!;
        var t1 = store.HumanTasks.First(t => t.WorkflowInstanceId == inst1.Id);
        await taskService.ClaimTaskAsync(t1.Id, _approver1Id, SystemRoles.Approver);
        await taskService.RejectTaskAsync(t1.Id, new TaskDecisionRequest("Shorten trip"), _approver1Id, SystemRoles.Approver);

        // Instance 2: stays WaitingForApproval
        await engine.StartWorkflowAsync(
            new StartWorkflowInstanceRequest(revisionWf.Id, InputPayloadJson: """{"days":2}"""), _employee1Id);

        // Instance 3: approved -> Completed
        var inst3 = (await engine.StartWorkflowAsync(
            new StartWorkflowInstanceRequest(revisionWf.Id, InputPayloadJson: """{"days":1}"""), _employee2Id)).Data!;
        var t3 = store.HumanTasks.First(t => t.WorkflowInstanceId == inst3.Id);
        await taskService.ClaimTaskAsync(t3.Id, _approver1Id, SystemRoles.Approver);
        await taskService.ApproveTaskAsync(t3.Id, new TaskDecisionRequest("OK"), _approver1Id, SystemRoles.Approver);

        var overview = await analytics.GetOverviewAsync(new AnalyticsFilterRequest(), _adminId, SystemRoles.Admin);
        Assert.True(overview.Succeeded);
        Assert.Equal(3, overview.Data!.Summary.TotalInstances);
        Assert.Equal(1, overview.Data.Summary.WaitingForRevisionCount);
        Assert.Equal(1, overview.Data.Summary.WaitingForApprovalCount);
        Assert.Equal(1, overview.Data.Summary.CompletedCount);
        Assert.Equal(33.33, overview.Data.Summary.CompletionRatePercent);

        var wfFilter = await analytics.GetWorkflowAnalyticsAsync(
            revisionWf.Id,
            new AnalyticsFilterRequest(Status: WorkflowInstanceStatus.WaitingForRevision),
            _adminId,
            SystemRoles.Admin);
        Assert.True(wfFilter.Succeeded);
        Assert.Equal(1, wfFilter.Data!.Summary.TotalInstances);
        Assert.Equal(1, wfFilter.Data.Summary.WaitingForRevisionCount);
    }

    private static void SetStepDuration(InMemoryWorkflowExecutionStore store, Guid instanceId, string stepKey, long durationMs)
    {
        var wfId = store.Instances.First(i => i.Id == instanceId).WorkflowDefinitionId;
        var stepsById = store.Workflows.First(w => w.Id == wfId).Versions.SelectMany(v => v.Steps).ToDictionary(s => s.Id);
        foreach (var se in store.StepExecutions.Where(s => s.WorkflowInstanceId == instanceId && stepsById[s.WorkflowStepId].StepKey == stepKey))
        {
            se.DurationMs = durationMs;
        }
    }

    private static void SetInstanceTimestamps(
        InMemoryWorkflowExecutionStore store,
        Guid instanceId,
        DateTimeOffset startedAt,
        long durationMs)
    {
        var inst = store.Instances.First(i => i.Id == instanceId);
        inst.CreatedAtUtc = startedAt;
        inst.StartedAtUtc = startedAt;
        if (inst.Status == WorkflowInstanceStatus.Completed)
        {
            inst.CompletedAtUtc = startedAt.AddMilliseconds(durationMs);
        }
    }
}
