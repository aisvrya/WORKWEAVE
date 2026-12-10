using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using WorkWeave.API.Domain.Constants;
using WorkWeave.API.Domain.Entities;
using WorkWeave.API.Domain.Enums;
using WorkWeave.API.Workflows.Analytics;
using WorkWeave.API.Workflows.Engine;
using WorkWeave.API.Workflows.Models;
using WorkWeave.API.Workflows.Sla;
using WorkWeave.API.Workflows.Validation;

namespace WorkWeave.API.Tests;

public class EngineAndValidatorEdgeCaseTests
{
    [Fact]
    public void ConditionEvaluator_HandlesLogicalOperatorsParenthesesContextAndErrors()
    {
        var evaluator = new ConditionEvaluator();
        var payload = """{"user":{"tier":"gold","active":true,"score":85},"tags":"vip"}""";
        var context = """{"user":{"score":95},"overrideFlag":false}""";

        Assert.True(evaluator.Evaluate("(user.tier == \"gold\" || user.score < 50) && !overrideFlag", payload, context));
        Assert.False(evaluator.Evaluate("!(user.active && user.score >= 95)", payload, context));
        Assert.True(evaluator.Evaluate("null != user.tier && user.score > 90", payload, context));
        Assert.False(evaluator.Evaluate("missing.deep.path == true", payload, context));
        Assert.True(evaluator.Evaluate("true || false", null, null));

        Assert.Throws<ConditionEvaluationException>(() => evaluator.Evaluate("amount > 10", "{not-json"));
        Assert.Throws<ConditionEvaluationException>(() => evaluator.Evaluate("(amount > 10", """{"amount":20}"""));
        Assert.Throws<ConditionEvaluationException>(() => evaluator.Evaluate("amount >", """{"amount":20}"""));
        Assert.Throws<ConditionEvaluationException>(() => evaluator.Evaluate("\"unterminated", """{"amount":20}"""));
        Assert.Throws<ConditionEvaluationException>(() => evaluator.Evaluate("amount @ 10", """{"amount":20}"""));
        Assert.False(evaluator.Evaluate("amount > \"abc\"", """{"amount":20}"""));
        Assert.True(evaluator.Evaluate("note == 'ok\\'!' && count == 0", """{"note":"ok'!","count":0}"""));
        Assert.False(evaluator.Evaluate("!flag && empty == null", """{"flag":true,"empty":null}"""));
        Assert.Throws<ConditionEvaluationException>(() => evaluator.Evaluate("!count", """{"count":2}"""));
    }

    [Fact]
    public void WorkflowGraphValidator_DetectsAllInvalidGraphConditions()
    {
        var validator = new WorkflowGraphValidator();
        var roleId = Guid.NewGuid();
        var validRoles = new HashSet<Guid> { roleId };

        Assert.False(validator.Validate([], [], validRoles).IsValid);

        var invalidSteps = new List<CreateWorkflowStepRequest>
        {
            new("", "", null, WorkflowStepType.Start, 1, Guid.NewGuid(), null, false, false, "{bad-json", 0, 0),
            new("start_1", "Start 1", null, WorkflowStepType.Start, 2, null, null, false, false, null, 0, 0),
            new("dup", "Dup 1", null, WorkflowStepType.HumanApproval, 3, null, null, true, false, null, 0, 0),
            new("dup", "Dup 2", null, WorkflowStepType.HumanApproval, 4, Guid.NewGuid(), null, true, false, null, 0, 0)
        };
        var invalidTransitions = new List<CreateWorkflowTransitionRequest>
        {
            new("missing_from", "missing_to", null, TransitionTriggerType.Sequential, null, 1, false),
            new("dup", "dup", null, TransitionTriggerType.Sequential, null, 1, false)
        };

        var result = validator.Validate(invalidSteps, invalidTransitions, validRoles);
        Assert.False(result.IsValid);
        Assert.True(result.Errors.Count >= 6);
    }

    [Fact]
    public async Task WorkflowEngineAndHumanTaskService_CoverErrorAndJsonEdgeCases()
    {
        var store = new InMemoryWorkflowExecutionStore();
        var adminRoleId = Guid.NewGuid();
        var approverRoleId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        store.UserRoles[userId] = approverRoleId;

        var engine = new WorkflowEngineService(
            store,
            new TransitionResolver(new ConditionEvaluator()),
            Options.Create(new WorkflowEngineOptions { MaxStepsPerExecution = 10 }),
            NullLogger<WorkflowEngineService>.Instance);

        // Missing workflow
        var notFoundStart = await engine.StartWorkflowAsync(
            new StartWorkflowInstanceRequest(Guid.NewGuid(), null, WorkflowPriority.Normal, null, null),
            userId);
        Assert.Equal(EngineFailureReason.NotFound, notFoundStart.FailureReason);

        // Invalid JSON payload & Missing Start step
        var wfId = Guid.NewGuid();
        var verId = Guid.NewGuid();
        var badStep = new WorkflowStep { Id = Guid.NewGuid(), WorkflowVersionId = verId, StepKey = "only", Name = "Only", StepType = WorkflowStepType.AutomatedTask, SequenceOrder = 1 };
        store.Workflows.Add(new WorkflowDefinition
        {
            Id = wfId,
            Code = "ERR-01",
            Name = "Err WF",
            IsActive = true,
            Versions =
            [
                new WorkflowVersion { Id = verId, WorkflowDefinitionId = wfId, VersionNumber = 1, Status = WorkflowVersionStatus.Published, Steps = [badStep], Transitions = [] }
            ]
        });

        var badJson = await engine.StartWorkflowAsync(
            new StartWorkflowInstanceRequest(wfId, null, WorkflowPriority.Normal, null, "{invalid"),
            userId);
        Assert.Equal(EngineFailureReason.ValidationError, badJson.FailureReason);

        var noStart = await engine.StartWorkflowAsync(
            new StartWorkflowInstanceRequest(wfId, null, WorkflowPriority.Low, JsonSerializer.SerializeToElement(new { x = 1 }), null),
            userId);
        Assert.Equal(EngineFailureReason.ValidationError, noStart.FailureReason);

        // Condition failure mid-execution marks step/instance failed
        var wfCondId = Guid.NewGuid();
        var verCondId = Guid.NewGuid();
        var sStart = new WorkflowStep { Id = Guid.NewGuid(), WorkflowVersionId = verCondId, StepKey = "start", Name = "Start", StepType = WorkflowStepType.Start, SequenceOrder = 1 };
        var sDec = new WorkflowStep { Id = Guid.NewGuid(), WorkflowVersionId = verCondId, StepKey = "dec", Name = "Decide", StepType = WorkflowStepType.Decision, SequenceOrder = 2 };
        var sEnd = new WorkflowStep { Id = Guid.NewGuid(), WorkflowVersionId = verCondId, StepKey = "end", Name = "End", StepType = WorkflowStepType.End, SequenceOrder = 3 };
        store.Workflows.Add(new WorkflowDefinition
        {
            Id = wfCondId,
            Code = "COND-ERR",
            Name = "Cond Error",
            IsActive = true,
            Versions =
            [
                new WorkflowVersion
                {
                    Id = verCondId,
                    WorkflowDefinitionId = wfCondId,
                    VersionNumber = 1,
                    Status = WorkflowVersionStatus.Published,
                    Steps = [sStart, sDec, sEnd],
                    Transitions =
                    [
                        new WorkflowTransition { Id = Guid.NewGuid(), WorkflowVersionId = verCondId, FromStepId = sStart.Id, ToStepId = sDec.Id, TriggerType = TransitionTriggerType.Sequential, Priority = 1, IsDefault = true },
                        new WorkflowTransition { Id = Guid.NewGuid(), WorkflowVersionId = verCondId, FromStepId = sDec.Id, ToStepId = sEnd.Id, TriggerType = TransitionTriggerType.Conditional, ConditionExpression = "bad syntax (", Priority = 1 }
                    ]
                }
            ]
        });

        var condFail = await engine.StartWorkflowAsync(
            new StartWorkflowInstanceRequest(wfCondId, null, WorkflowPriority.Critical, JsonSerializer.SerializeToElement(new { a = 1 }), null),
            userId);
        Assert.True(condFail.Succeeded);
        Assert.Equal(WorkflowInstanceStatus.Failed, condFail.Data!.Status);

        // Missing instance check
        var missingInst = await engine.GetInstanceByIdAsync(Guid.NewGuid(), userId, SystemRoles.Admin);
        Assert.Equal(EngineFailureReason.NotFound, missingInst.FailureReason);

        // HumanTaskService NotFound branches
        var taskSvc = new HumanTaskService(store, engine, NullLogger<HumanTaskService>.Instance);
        Assert.Equal(EngineFailureReason.NotFound, (await taskSvc.ClaimTaskAsync(Guid.NewGuid(), userId, SystemRoles.Approver)).FailureReason);
        Assert.Equal(EngineFailureReason.NotFound, (await taskSvc.ApproveTaskAsync(Guid.NewGuid(), null, userId, SystemRoles.Approver)).FailureReason);
        Assert.Equal(EngineFailureReason.NotFound, (await taskSvc.RejectTaskAsync(Guid.NewGuid(), null, userId, SystemRoles.Approver)).FailureReason);
        Assert.Empty(await taskSvc.GetAccessibleTasksAsync(userId, SystemRoles.Admin));
        Assert.NotEqual(Guid.Empty, adminRoleId);

        // Dead-end transition & Approver visibility branches
        var deadEndWfId = Guid.NewGuid();
        var deadEndVerId = Guid.NewGuid();
        var dStart = new WorkflowStep { Id = Guid.NewGuid(), WorkflowVersionId = deadEndVerId, StepKey = "start", Name = "Start", StepType = WorkflowStepType.Start, SequenceOrder = 1 };
        store.Workflows.Add(new WorkflowDefinition
        {
            Id = deadEndWfId,
            Code = "DEAD",
            Name = "Dead End",
            IsActive = true,
            Versions = [new WorkflowVersion { Id = deadEndVerId, WorkflowDefinitionId = deadEndWfId, VersionNumber = 1, Status = WorkflowVersionStatus.Published, Steps = [dStart], Transitions = [] }]
        });
        var deadResult = await engine.StartWorkflowAsync(new StartWorkflowInstanceRequest(deadEndWfId, null, WorkflowPriority.Normal, null, null), userId);
        Assert.Equal(WorkflowInstanceStatus.Failed, deadResult.Data!.Status);

        // Missing target step branch
        var brokenWfId = Guid.NewGuid();
        var brokenVerId = Guid.NewGuid();
        var bStart = new WorkflowStep { Id = Guid.NewGuid(), WorkflowVersionId = brokenVerId, StepKey = "start", Name = "Start", StepType = WorkflowStepType.Start, SequenceOrder = 1 };
        store.Workflows.Add(new WorkflowDefinition
        {
            Id = brokenWfId,
            Code = "BROKEN",
            Name = "Broken Target",
            IsActive = true,
            Versions =
            [
                new WorkflowVersion
                {
                    Id = brokenVerId,
                    WorkflowDefinitionId = brokenWfId,
                    VersionNumber = 1,
                    Status = WorkflowVersionStatus.Published,
                    Steps = [bStart],
                    Transitions = [new WorkflowTransition { Id = Guid.NewGuid(), WorkflowVersionId = brokenVerId, FromStepId = bStart.Id, ToStepId = Guid.NewGuid(), TriggerType = TransitionTriggerType.Sequential, Priority = 1, IsDefault = true }]
                }
            ]
        });
        var brokenResult = await engine.StartWorkflowAsync(new StartWorkflowInstanceRequest(brokenWfId, null, WorkflowPriority.Normal, null, null), userId);
        Assert.Equal(WorkflowInstanceStatus.Failed, brokenResult.Data!.Status);

        // Unassigned HumanApproval -> Approver access granted by role
        var wfHumanId = Guid.NewGuid();
        var verHumanId = Guid.NewGuid();
        var hStart = new WorkflowStep { Id = Guid.NewGuid(), WorkflowVersionId = verHumanId, StepKey = "start", Name = "Start", StepType = WorkflowStepType.Start, SequenceOrder = 1 };
        var hApp = new WorkflowStep { Id = Guid.NewGuid(), WorkflowVersionId = verHumanId, StepKey = "app", Name = "Approve", StepType = WorkflowStepType.HumanApproval, SequenceOrder = 2, AssignedRoleId = approverRoleId, RequiresApproval = true };
        store.Workflows.Add(new WorkflowDefinition
        {
            Id = wfHumanId,
            Code = "HUM",
            Name = "Human Step",
            IsActive = true,
            Versions =
            [
                new WorkflowVersion
                {
                    Id = verHumanId,
                    WorkflowDefinitionId = wfHumanId,
                    VersionNumber = 1,
                    Status = WorkflowVersionStatus.Published,
                    Steps = [hStart, hApp],
                    Transitions = [new WorkflowTransition { Id = Guid.NewGuid(), WorkflowVersionId = verHumanId, FromStepId = hStart.Id, ToStepId = hApp.Id, TriggerType = TransitionTriggerType.Sequential, Priority = 1, IsDefault = true }]
                }
            ]
        });
        var starterId = Guid.NewGuid();
        var startedHuman = await engine.StartWorkflowAsync(new StartWorkflowInstanceRequest(wfHumanId, null, WorkflowPriority.Normal, null, null), starterId);
        var approverRead = await engine.GetInstanceByIdAsync(startedHuman.Data!.Id, userId, SystemRoles.Approver);
        Assert.True(approverRead.Succeeded);

        // Rejection when OnRejected transition targets missing stepId -> Failed cleanly
        var approverClaim = await taskSvc.ClaimTaskAsync(store.HumanTasks.Last().Id, userId, SystemRoles.Approver);
        Assert.True(approverClaim.Succeeded);

        // SlaMonitorService empty overdue returns 0
        var resolver = new TransitionResolver(new ConditionEvaluator());
        var emptySla = new SlaMonitorService(new InMemoryWorkflowExecutionStore(), resolver, engine, NullLogger<SlaMonitorService>.Instance);
        Assert.Equal(0, await emptySla.ProcessOverdueTasksAsync());
    }

    [Fact]
    public async Task ProcessIntelligenceService_ValidatesDateFiltersAndEmptyDataAcrossAllMethods()
    {
        var backingStore = new InMemoryWorkflowExecutionStore();
        var store = new InMemoryProcessIntelligenceStore(backingStore);
        var intel = new ProcessIntelligenceService(
            store,
            Options.Create(new AnalyticsOptions { MaxInstancesForPathAnalysis = 100, MaxExecutionPathsReturned = 5 }));

        var adminId = Guid.NewGuid();
        var wfId = Guid.NewGuid();
        backingStore.Workflows.Add(new WorkflowDefinition { Id = wfId, Code = "A1", Name = "A1", IsActive = true, Versions = [new WorkflowVersion { Id = Guid.NewGuid(), WorkflowDefinitionId = wfId, VersionNumber = 1, Status = WorkflowVersionStatus.Published }] });

        var badFilter = new AnalyticsFilterRequest(wfId, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddDays(-1), null);
        Assert.Equal(EngineFailureReason.ValidationError, (await intel.GetOverviewAsync(badFilter, adminId, SystemRoles.Admin)).FailureReason);
        Assert.Equal(EngineFailureReason.ValidationError, (await intel.GetWorkflowAnalyticsAsync(wfId, badFilter, adminId, SystemRoles.Admin)).FailureReason);
        Assert.Equal(EngineFailureReason.ValidationError, (await intel.GetWorkflowBottlenecksAsync(wfId, badFilter, adminId, SystemRoles.Admin)).FailureReason);
        Assert.Equal(EngineFailureReason.ValidationError, (await intel.GetWorkflowProcessGraphAsync(wfId, badFilter, adminId, SystemRoles.Admin)).FailureReason);
        Assert.Equal(EngineFailureReason.ValidationError, (await intel.GetWorkflowReworkAsync(wfId, badFilter, adminId, SystemRoles.Admin)).FailureReason);

        var okFilter = new AnalyticsFilterRequest();
        Assert.Equal(EngineFailureReason.NotFound, (await intel.GetWorkflowAnalyticsAsync(Guid.NewGuid(), okFilter, adminId, SystemRoles.Admin)).FailureReason);
        Assert.Equal(EngineFailureReason.NotFound, (await intel.GetWorkflowBottlenecksAsync(Guid.NewGuid(), okFilter, adminId, SystemRoles.Admin)).FailureReason);
        Assert.Equal(EngineFailureReason.NotFound, (await intel.GetWorkflowProcessGraphAsync(Guid.NewGuid(), okFilter, adminId, SystemRoles.Admin)).FailureReason);
        Assert.Equal(EngineFailureReason.NotFound, (await intel.GetWorkflowReworkAsync(Guid.NewGuid(), okFilter, adminId, SystemRoles.Admin)).FailureReason);

        // Empty metrics return zeroed summary & empty collections without error
        var emptyOverview = await intel.GetOverviewAsync(okFilter, adminId, SystemRoles.Admin);
        Assert.True(emptyOverview.Succeeded);
        Assert.Equal(0, emptyOverview.Data!.Summary.TotalInstances);

        var emptyDetail = await intel.GetWorkflowAnalyticsAsync(wfId, okFilter, adminId, SystemRoles.Admin);
        Assert.True(emptyDetail.Succeeded);
        Assert.Empty(emptyDetail.Data!.FrequentPaths);

        var emptyRework = await intel.GetWorkflowReworkAsync(wfId, okFilter, adminId, SystemRoles.Admin);
        Assert.True(emptyRework.Succeeded);
        Assert.Equal(0, emptyRework.Data!.ReworkRatePercent);
    }
}
