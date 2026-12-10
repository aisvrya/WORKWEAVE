using WorkWeave.API.Domain.Entities;
using WorkWeave.API.Domain.Enums;

namespace WorkWeave.API.Workflows.Engine;

public class TransitionResolver(IConditionEvaluator conditionEvaluator) : ITransitionResolver
{
    public WorkflowTransition? ResolveNextTransition(
        IEnumerable<WorkflowTransition> outgoingTransitions,
        string? inputPayloadJson,
        string? contextDataJson = null)
    {
        var ordered = outgoingTransitions
            .Where(t => t.TriggerType is TransitionTriggerType.Sequential or TransitionTriggerType.Conditional)
            .OrderBy(t => t.IsDefault) // evaluate explicit rules before default fallbacks
            .ThenBy(t => t.Priority)
            .ThenBy(t => t.CreatedAtUtc)
            .ThenBy(t => t.Id)
            .ToList();

        foreach (var transition in ordered.Where(t => !t.IsDefault))
        {
            if (transition.TriggerType == TransitionTriggerType.Sequential)
            {
                if (string.IsNullOrWhiteSpace(transition.ConditionExpression)
                    || conditionEvaluator.Evaluate(transition.ConditionExpression, inputPayloadJson, contextDataJson))
                {
                    return transition;
                }

                continue;
            }

            if (transition.TriggerType == TransitionTriggerType.Conditional)
            {
                if (!string.IsNullOrWhiteSpace(transition.ConditionExpression)
                    && conditionEvaluator.Evaluate(transition.ConditionExpression, inputPayloadJson, contextDataJson))
                {
                    return transition;
                }
            }
        }

        return ordered.FirstOrDefault(t => t.IsDefault);
    }

    public WorkflowTransition? ResolveTriggeredTransition(
        IEnumerable<WorkflowTransition> outgoingTransitions,
        TransitionTriggerType triggerType,
        string? inputPayloadJson,
        string? contextDataJson = null)
    {
        var ordered = outgoingTransitions
            .Where(t => t.TriggerType == triggerType)
            .OrderBy(t => t.IsDefault)
            .ThenBy(t => t.Priority)
            .ThenBy(t => t.CreatedAtUtc)
            .ThenBy(t => t.Id)
            .ToList();

        foreach (var transition in ordered.Where(t => !t.IsDefault))
        {
            if (string.IsNullOrWhiteSpace(transition.ConditionExpression)
                || conditionEvaluator.Evaluate(transition.ConditionExpression, inputPayloadJson, contextDataJson))
            {
                return transition;
            }
        }

        return ordered.FirstOrDefault(t => t.IsDefault);
    }
}
