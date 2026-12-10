using WorkWeave.API.Domain.Entities;
using WorkWeave.API.Domain.Enums;
using WorkWeave.API.Workflows.Engine;

namespace WorkWeave.API.Tests;

public class TransitionResolverTests
{
    private readonly TransitionResolver _resolver = new(new ConditionEvaluator());

    [Fact]
    public void ResolveNextTransition_UsesPriorityOrderAmongMatchingConditionals()
    {
        var lowPriority = new WorkflowTransition
        {
            Id = Guid.NewGuid(),
            TriggerType = TransitionTriggerType.Conditional,
            ConditionExpression = "amount > 100",
            Priority = 10
        };

        var highPriority = new WorkflowTransition
        {
            Id = Guid.NewGuid(),
            TriggerType = TransitionTriggerType.Conditional,
            ConditionExpression = "amount > 500",
            Priority = 1
        };

        var selected = _resolver.ResolveNextTransition([lowPriority, highPriority], """{"amount": 1000}""");

        Assert.NotNull(selected);
        Assert.Equal(highPriority.Id, selected.Id);
    }

    [Fact]
    public void ResolveNextTransition_FallsBackToDefaultWhenNoConditionMatches()
    {
        var conditional = new WorkflowTransition
        {
            Id = Guid.NewGuid(),
            TriggerType = TransitionTriggerType.Conditional,
            ConditionExpression = "amount > 5000",
            Priority = 1,
            IsDefault = false
        };

        var fallback = new WorkflowTransition
        {
            Id = Guid.NewGuid(),
            TriggerType = TransitionTriggerType.Sequential,
            Priority = 10,
            IsDefault = true
        };

        var selected = _resolver.ResolveNextTransition([fallback, conditional], """{"amount": 200}""");

        Assert.NotNull(selected);
        Assert.Equal(fallback.Id, selected.Id);
    }

    [Fact]
    public void ResolveNextTransition_IgnoresApprovalAndTimeoutTriggersDuringAutomatedStep()
    {
        var approvedOnly = new WorkflowTransition
        {
            Id = Guid.NewGuid(),
            TriggerType = TransitionTriggerType.OnApproved,
            Priority = 1
        };

        var rejectedOnly = new WorkflowTransition
        {
            Id = Guid.NewGuid(),
            TriggerType = TransitionTriggerType.OnRejected,
            Priority = 2
        };

        var sequential = new WorkflowTransition
        {
            Id = Guid.NewGuid(),
            TriggerType = TransitionTriggerType.Sequential,
            Priority = 3
        };

        var selected = _resolver.ResolveNextTransition([approvedOnly, rejectedOnly, sequential], null);

        Assert.NotNull(selected);
        Assert.Equal(sequential.Id, selected.Id);
    }

    [Fact]
    public void ResolveNextTransition_NoMatchAndNoDefault_ReturnsNull()
    {
        var conditional = new WorkflowTransition
        {
            Id = Guid.NewGuid(),
            TriggerType = TransitionTriggerType.Conditional,
            ConditionExpression = "amount > 5000",
            Priority = 1,
            IsDefault = false
        };

        var selected = _resolver.ResolveNextTransition([conditional], """{"amount": 100}""");

        Assert.Null(selected);
    }

    [Fact]
    public void ResolveTriggeredTransition_SelectsMatchingTriggerTypeWithPriorityAndConditions()
    {
        var onApprovedLow = new WorkflowTransition
        {
            Id = Guid.NewGuid(),
            TriggerType = TransitionTriggerType.OnApproved,
            Priority = 10,
            IsDefault = true
        };

        var onApprovedHigh = new WorkflowTransition
        {
            Id = Guid.NewGuid(),
            TriggerType = TransitionTriggerType.OnApproved,
            ConditionExpression = "amount > 1000",
            Priority = 1
        };

        var onRejected = new WorkflowTransition
        {
            Id = Guid.NewGuid(),
            TriggerType = TransitionTriggerType.OnRejected,
            Priority = 1
        };

        var onTimeout = new WorkflowTransition
        {
            Id = Guid.NewGuid(),
            TriggerType = TransitionTriggerType.OnTimeout,
            Priority = 1
        };

        var transitions = new[] { onApprovedLow, onApprovedHigh, onRejected, onTimeout };

        var highApproved = _resolver.ResolveTriggeredTransition(transitions, TransitionTriggerType.OnApproved, """{"amount": 2000}""");
        var lowApproved = _resolver.ResolveTriggeredTransition(transitions, TransitionTriggerType.OnApproved, """{"amount": 500}""");
        var rejected = _resolver.ResolveTriggeredTransition(transitions, TransitionTriggerType.OnRejected, null);
        var timedOut = _resolver.ResolveTriggeredTransition(transitions, TransitionTriggerType.OnTimeout, null);

        Assert.Equal(onApprovedHigh.Id, highApproved?.Id);
        Assert.Equal(onApprovedLow.Id, lowApproved?.Id);
        Assert.Equal(onRejected.Id, rejected?.Id);
        Assert.Equal(onTimeout.Id, timedOut?.Id);
    }
}
