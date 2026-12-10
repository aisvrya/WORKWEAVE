using WorkWeave.API.Domain.Entities;
using WorkWeave.API.Domain.Enums;
using WorkWeave.API.Workflows.Extensions;

namespace WorkWeave.API.Tests;

public class WorkflowCollectionExtensionsTests
{
    [Fact]
    public void VersionExtensions_FilterAndOrderViaMethodChaining()
    {
        var now = DateTimeOffset.UtcNow;
        var v1Pub = new WorkflowVersion { Id = Guid.NewGuid(), VersionNumber = 1, Status = WorkflowVersionStatus.Published, CreatedAtUtc = now.AddDays(-3) };
        var v2Pub = new WorkflowVersion { Id = Guid.NewGuid(), VersionNumber = 2, Status = WorkflowVersionStatus.Published, CreatedAtUtc = now.AddDays(-2) };
        var v3Draft = new WorkflowVersion { Id = Guid.NewGuid(), VersionNumber = 3, Status = WorkflowVersionStatus.Draft, CreatedAtUtc = now.AddDays(-1) };
        var v4Archived = new WorkflowVersion { Id = Guid.NewGuid(), VersionNumber = 4, Status = WorkflowVersionStatus.Archived, CreatedAtUtc = now };

        var versions = new[] { v1Pub, v3Draft, v4Archived, v2Pub };

        var visiblePublishedOnly = versions.OnlyVisible(includeAllVersions: false).NewestFirst().ToList();
        Assert.Equal([v2Pub.Id, v1Pub.Id], visiblePublishedOnly.Select(v => v.Id).ToArray());

        var visibleAll = versions.OnlyVisible(includeAllVersions: true).NewestFirst().ToList();
        Assert.Equal([v4Archived.Id, v3Draft.Id, v2Pub.Id, v1Pub.Id], visibleAll.Select(v => v.Id).ToArray());

        Assert.Equal(v2Pub.Id, versions.LatestPublished()?.Id);
        Assert.Null(new[] { v3Draft, v4Archived }.LatestPublished());
    }

    [Fact]
    public void StepExtensions_OrderBySequenceAndFilterByType()
    {
        var s3 = new WorkflowStep { Id = Guid.NewGuid(), StepKey = "b_end", StepType = WorkflowStepType.End, SequenceOrder = 3 };
        var s3Alpha = new WorkflowStep { Id = Guid.NewGuid(), StepKey = "a_end", StepType = WorkflowStepType.End, SequenceOrder = 3 };
        var s1 = new WorkflowStep { Id = Guid.NewGuid(), StepKey = "start", StepType = WorkflowStepType.Start, SequenceOrder = 1 };
        var s2 = new WorkflowStep { Id = Guid.NewGuid(), StepKey = "revise", StepType = WorkflowStepType.EmployeeRevision, SequenceOrder = 2 };

        var steps = new[] { s3, s2, s3Alpha, s1 };

        var ordered = steps.OrderedBySequence().ToList();
        Assert.Equal(["start", "revise", "a_end", "b_end"], ordered.Select(s => s.StepKey).ToArray());

        var ends = steps.OfStepType(WorkflowStepType.End).OrderedBySequence().ToList();
        Assert.Equal(["a_end", "b_end"], ends.Select(s => s.StepKey).ToArray());
    }

    [Fact]
    public void TransitionExtensions_ChainTriggerFilteringPriorityOrderingAndDefaultExclusion()
    {
        var baseTime = DateTimeOffset.UtcNow;
        var defaultSeq = new WorkflowTransition { Id = Guid.NewGuid(), TriggerType = TransitionTriggerType.Sequential, Priority = 1, IsDefault = true, CreatedAtUtc = baseTime };
        var highCond = new WorkflowTransition { Id = Guid.NewGuid(), TriggerType = TransitionTriggerType.Conditional, Priority = 1, IsDefault = false, CreatedAtUtc = baseTime.AddSeconds(5) };
        var lowSeq = new WorkflowTransition { Id = Guid.NewGuid(), TriggerType = TransitionTriggerType.Sequential, Priority = 2, IsDefault = false, CreatedAtUtc = baseTime };
        var onApproved = new WorkflowTransition { Id = Guid.NewGuid(), TriggerType = TransitionTriggerType.OnApproved, Priority = 1, IsDefault = false, CreatedAtUtc = baseTime };
        var onRejected = new WorkflowTransition { Id = Guid.NewGuid(), TriggerType = TransitionTriggerType.OnRejected, Priority = 2, IsDefault = false, CreatedAtUtc = baseTime };

        var transitions = new[] { defaultSeq, onRejected, lowSeq, onApproved, highCond };

        var autoOrdered = transitions.ForAutomaticEvaluation().OrderedForEvaluation().ToList();
        Assert.Equal([highCond.Id, lowSeq.Id, defaultSeq.Id], autoOrdered.Select(t => t.Id).ToArray());

        var nonDefaultAuto = transitions.ForAutomaticEvaluation().OrderedForEvaluation().ExcludeDefault().ToList();
        Assert.Equal([highCond.Id, lowSeq.Id], nonDefaultAuto.Select(t => t.Id).ToArray());

        var rejectedOrdered = transitions.ForTrigger(TransitionTriggerType.OnRejected).OrderedByPriority().ToList();
        Assert.Single(rejectedOrdered);
        Assert.Equal(onRejected.Id, rejectedOrdered[0].Id);
    }

    [Fact]
    public void StepExecutionExtensions_FilterByStepStatusAndSelectLatestAttempt()
    {
        var stepA = Guid.NewGuid();
        var stepB = Guid.NewGuid();

        var a1Done = new StepExecution { Id = Guid.NewGuid(), WorkflowStepId = stepA, AttemptNumber = 1, Status = StepExecutionStatus.Completed };
        var a2Wait = new StepExecution { Id = Guid.NewGuid(), WorkflowStepId = stepA, AttemptNumber = 2, Status = StepExecutionStatus.WaitingForRevision };
        var a3Wait = new StepExecution { Id = Guid.NewGuid(), WorkflowStepId = stepA, AttemptNumber = 3, Status = StepExecutionStatus.WaitingForRevision };
        var b1Wait = new StepExecution { Id = Guid.NewGuid(), WorkflowStepId = stepB, AttemptNumber = 4, Status = StepExecutionStatus.WaitingForRevision };

        var executions = new[] { a2Wait, b1Wait, a1Done, a3Wait };

        var latestWaitingForA = executions
            .ForStep(stepA)
            .WithStatus(StepExecutionStatus.WaitingForRevision)
            .LatestAttempt();

        Assert.NotNull(latestWaitingForA);
        Assert.Equal(a3Wait.Id, latestWaitingForA!.Id);

        Assert.Null(executions
            .ForStep(stepA)
            .WithStatus(StepExecutionStatus.Failed)
            .LatestAttempt());

        Assert.Null(Array.Empty<StepExecution>()
            .ForStep(stepA)
            .WithStatus(StepExecutionStatus.WaitingForRevision)
            .LatestAttempt());
    }

    [Fact]
    public void ExtensionMethods_ThrowArgumentNullException_WhenSourceIsNull()
    {
        IEnumerable<WorkflowVersion> nullVersions = null!;
        IEnumerable<WorkflowStep> nullSteps = null!;
        IEnumerable<WorkflowTransition> nullTransitions = null!;
        IEnumerable<StepExecution> nullExecutions = null!;

        Assert.Throws<ArgumentNullException>(() => nullVersions.PublishedOnly());
        Assert.Throws<ArgumentNullException>(() => nullVersions.OnlyVisible(true));
        Assert.Throws<ArgumentNullException>(() => nullVersions.NewestFirst());
        Assert.Throws<ArgumentNullException>(() => nullVersions.LatestPublished());

        Assert.Throws<ArgumentNullException>(() => nullSteps.OrderedBySequence());
        Assert.Throws<ArgumentNullException>(() => nullSteps.OfStepType(WorkflowStepType.Start));

        Assert.Throws<ArgumentNullException>(() => nullTransitions.ForAutomaticEvaluation());
        Assert.Throws<ArgumentNullException>(() => nullTransitions.ForTrigger(TransitionTriggerType.OnApproved));
        Assert.Throws<ArgumentNullException>(() => nullTransitions.OrderedForEvaluation());
        Assert.Throws<ArgumentNullException>(() => nullTransitions.ExcludeDefault());
        Assert.Throws<ArgumentNullException>(() => nullTransitions.OrderedByPriority());

        Assert.Throws<ArgumentNullException>(() => nullExecutions.ForStep(Guid.NewGuid()));
        Assert.Throws<ArgumentNullException>(() => nullExecutions.WithStatus(StepExecutionStatus.Completed));
        Assert.Throws<ArgumentNullException>(() => nullExecutions.LatestAttempt());
    }
}
