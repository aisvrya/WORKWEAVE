using WorkWeave.API.Workflows.Models;

namespace WorkWeave.API.Workflows.Validation;

public sealed record GraphValidationResult(bool IsValid, IReadOnlyList<string> Errors)
{
    public static GraphValidationResult Valid() => new(true, Array.Empty<string>());
    public static GraphValidationResult Invalid(IReadOnlyList<string> errors) => new(false, errors);
}

public interface IWorkflowGraphValidator
{
    GraphValidationResult Validate(
        IReadOnlyList<CreateWorkflowStepRequest> steps,
        IReadOnlyList<CreateWorkflowTransitionRequest>? transitions,
        IReadOnlySet<Guid> validRoleIds);
}
