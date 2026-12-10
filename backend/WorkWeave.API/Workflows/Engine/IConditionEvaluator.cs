namespace WorkWeave.API.Workflows.Engine;

public sealed class ConditionEvaluationException(string message) : Exception(message);

public interface IConditionEvaluator
{
    bool Evaluate(string? conditionExpression, string? inputPayloadJson, string? contextDataJson = null);
}
