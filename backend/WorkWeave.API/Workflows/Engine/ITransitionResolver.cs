using WorkWeave.API.Domain.Entities;
using WorkWeave.API.Domain.Enums;

namespace WorkWeave.API.Workflows.Engine;

public interface ITransitionResolver
{
    WorkflowTransition? ResolveNextTransition(
        IEnumerable<WorkflowTransition> outgoingTransitions,
        string? inputPayloadJson,
        string? contextDataJson = null);

    WorkflowTransition? ResolveTriggeredTransition(
        IEnumerable<WorkflowTransition> outgoingTransitions,
        TransitionTriggerType triggerType,
        string? inputPayloadJson,
        string? contextDataJson = null);
}
