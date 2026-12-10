using WorkWeave.API.Domain.Entities;
using WorkWeave.API.Domain.Enums;

namespace WorkWeave.API.Workflows.Extensions;

/// <summary>
/// Reusable LINQ extension methods for filtering, ordering, and selecting WORKWEAVE workflow domain collections.
/// </summary>
public static class WorkflowCollectionExtensions
{
    public static IEnumerable<WorkflowVersion> PublishedOnly(this IEnumerable<WorkflowVersion> versions)
    {
        ArgumentNullException.ThrowIfNull(versions);
        return versions.Where(v => v.Status == WorkflowVersionStatus.Published);
    }

    public static IEnumerable<WorkflowVersion> OnlyVisible(
        this IEnumerable<WorkflowVersion> versions,
        bool includeAllVersions)
    {
        ArgumentNullException.ThrowIfNull(versions);
        return includeAllVersions ? versions : versions.PublishedOnly();
    }

    public static IOrderedEnumerable<WorkflowVersion> NewestFirst(this IEnumerable<WorkflowVersion> versions)
    {
        ArgumentNullException.ThrowIfNull(versions);
        return versions
            .OrderByDescending(v => v.VersionNumber)
            .ThenByDescending(v => v.CreatedAtUtc);
    }

    public static WorkflowVersion? LatestPublished(this IEnumerable<WorkflowVersion> versions) =>
        versions.PublishedOnly().NewestFirst().FirstOrDefault();

    public static IOrderedEnumerable<WorkflowStep> OrderedBySequence(this IEnumerable<WorkflowStep> steps)
    {
        ArgumentNullException.ThrowIfNull(steps);
        return steps
            .OrderBy(s => s.SequenceOrder)
            .ThenBy(s => s.StepKey, StringComparer.OrdinalIgnoreCase);
    }

    public static IEnumerable<WorkflowStep> OfStepType(
        this IEnumerable<WorkflowStep> steps,
        WorkflowStepType stepType)
    {
        ArgumentNullException.ThrowIfNull(steps);
        return steps.Where(s => s.StepType == stepType);
    }

    public static IEnumerable<WorkflowTransition> ForAutomaticEvaluation(
        this IEnumerable<WorkflowTransition> transitions)
    {
        ArgumentNullException.ThrowIfNull(transitions);
        return transitions.Where(t =>
            t.TriggerType is TransitionTriggerType.Sequential or TransitionTriggerType.Conditional);
    }

    public static IEnumerable<WorkflowTransition> ForTrigger(
        this IEnumerable<WorkflowTransition> transitions,
        TransitionTriggerType triggerType)
    {
        ArgumentNullException.ThrowIfNull(transitions);
        return transitions.Where(t => t.TriggerType == triggerType);
    }

    public static IOrderedEnumerable<WorkflowTransition> OrderedForEvaluation(
        this IEnumerable<WorkflowTransition> transitions)
    {
        ArgumentNullException.ThrowIfNull(transitions);
        // Evaluate explicit non-default rules first, ordered by deterministic priority.
        return transitions
            .OrderBy(t => t.IsDefault)
            .ThenBy(t => t.Priority)
            .ThenBy(t => t.CreatedAtUtc)
            .ThenBy(t => t.Id);
    }

    public static IEnumerable<WorkflowTransition> ExcludeDefault(
        this IEnumerable<WorkflowTransition> transitions)
    {
        ArgumentNullException.ThrowIfNull(transitions);
        return transitions.Where(t => !t.IsDefault);
    }

    public static IOrderedEnumerable<WorkflowTransition> OrderedByPriority(
        this IEnumerable<WorkflowTransition> transitions)
    {
        ArgumentNullException.ThrowIfNull(transitions);
        return transitions
            .OrderBy(t => t.Priority)
            .ThenBy(t => t.CreatedAtUtc);
    }

    public static IEnumerable<StepExecution> ForStep(
        this IEnumerable<StepExecution> executions,
        Guid workflowStepId)
    {
        ArgumentNullException.ThrowIfNull(executions);
        return executions.Where(se => se.WorkflowStepId == workflowStepId);
    }

    public static IEnumerable<StepExecution> WithStatus(
        this IEnumerable<StepExecution> executions,
        StepExecutionStatus status)
    {
        ArgumentNullException.ThrowIfNull(executions);
        return executions.Where(se => se.Status == status);
    }

    public static StepExecution? LatestAttempt(this IEnumerable<StepExecution> executions)
    {
        ArgumentNullException.ThrowIfNull(executions);
        return executions.OrderByDescending(se => se.AttemptNumber).FirstOrDefault();
    }
}
