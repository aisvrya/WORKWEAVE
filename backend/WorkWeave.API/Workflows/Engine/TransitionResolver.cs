using WorkWeave.API.Domain.Entities;
using WorkWeave.API.Domain.Enums;
using WorkWeave.API.Workflows.Extensions;

namespace WorkWeave.API.Workflows.Engine;

public class TransitionResolver(IConditionEvaluator conditionEvaluator) : ITransitionResolver
{
    public WorkflowTransition? ResolveNextTransition(
        IEnumerable<WorkflowTransition> outgoingTransitions,
        string? inputPayloadJson,
        string? contextDataJson = null)
    {
        var ordered = outgoingTransitions
            .ForAutomaticEvaluation()
            .OrderedForEvaluation()
            .ToList();

        foreach (var transition in ordered.ExcludeDefault())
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
            .ForTrigger(triggerType)
            .OrderedForEvaluation()
            .ToList();

        foreach (var transition in ordered.ExcludeDefault())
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
