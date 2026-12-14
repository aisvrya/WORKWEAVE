using System.Text.Json;
using WorkWeave.API.Domain.Enums;
using WorkWeave.API.Workflows.Models;

namespace WorkWeave.API.Workflows.Validation;

public class WorkflowGraphValidator : IWorkflowGraphValidator
{
    public GraphValidationResult Validate(
        IReadOnlyList<CreateWorkflowStepRequest> steps,
        IReadOnlyList<CreateWorkflowTransitionRequest>? transitions,
        IReadOnlySet<Guid> validRoleIds)
    {
        var errors = new List<string>();

        if (steps is null || steps.Count == 0)
        {
            errors.Add("Workflow version must define at least one step.");
            return GraphValidationResult.Invalid(errors);
        }

        var stepKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var startStepCount = 0;
        var endStepCount = 0;

        for (var i = 0; i < steps.Count; i++)
        {
            var step = steps[i];
            var normalizedKey = step.StepKey?.Trim() ?? string.Empty;

            if (string.IsNullOrWhiteSpace(normalizedKey))
            {
                errors.Add($"Step at index {i} must have a non-empty StepKey.");
            }
            else if (!stepKeys.Add(normalizedKey))
            {
                errors.Add($"Duplicate StepKey '{normalizedKey}' found. StepKeys must be unique within a workflow version.");
            }

            if (string.IsNullOrWhiteSpace(step.Name))
            {
                errors.Add($"Step '{normalizedKey}' must have a non-empty Name.");
            }

            if (step.StepType == WorkflowStepType.Start)
            {
                startStepCount++;
            }
            else if (step.StepType == WorkflowStepType.End)
            {
                endStepCount++;
            }

            if (step.StepType == WorkflowStepType.HumanApproval)
            {
                if (!step.AssignedRoleId.HasValue || step.AssignedRoleId.Value == Guid.Empty)
                {
                    errors.Add($"HumanApproval step '{normalizedKey}' must specify a valid AssignedRoleId.");
                }
                else if (!validRoleIds.Contains(step.AssignedRoleId.Value))
                {
                    errors.Add($"HumanApproval step '{normalizedKey}' references unknown AssignedRoleId '{step.AssignedRoleId.Value}'.");
                }
            }
            else
            {
                if (step.StepType == WorkflowStepType.EmployeeRevision && step.RequiresApproval)
                {
                    errors.Add($"EmployeeRevision step '{normalizedKey}' cannot set RequiresApproval to true.");
                }

                if (step.AssignedRoleId.HasValue && !validRoleIds.Contains(step.AssignedRoleId.Value))
                {
                    errors.Add($"Step '{normalizedKey}' references unknown AssignedRoleId '{step.AssignedRoleId.Value}'.");
                }
            }

            if (!string.IsNullOrWhiteSpace(step.ConfigurationJson))
            {
                try
                {
                    using var _ = JsonDocument.Parse(step.ConfigurationJson);
                }
                catch (JsonException)
                {
                    errors.Add($"Step '{normalizedKey}' contains invalid ConfigurationJson.");
                }
            }
        }

        if (startStepCount != 1)
        {
            errors.Add($"Workflow version must contain exactly one Start step, but found {startStepCount}.");
        }

        if (endStepCount < 1)
        {
            errors.Add("Workflow version must contain at least one End step.");
        }

        var outgoingSourceKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (transitions is not null)
        {
            for (var i = 0; i < transitions.Count; i++)
            {
                var transition = transitions[i];
                var fromKey = transition.FromStepKey?.Trim() ?? string.Empty;
                var toKey = transition.ToStepKey?.Trim() ?? string.Empty;

                if (string.IsNullOrWhiteSpace(fromKey) || !stepKeys.Contains(fromKey))
                {
                    errors.Add($"Transition at index {i} references unknown FromStepKey '{fromKey}'.");
                }
                else
                {
                    outgoingSourceKeys.Add(fromKey);
                }

                if (string.IsNullOrWhiteSpace(toKey) || !stepKeys.Contains(toKey))
                {
                    errors.Add($"Transition at index {i} references unknown ToStepKey '{toKey}'.");
                }

                if (!string.IsNullOrWhiteSpace(fromKey)
                    && !string.IsNullOrWhiteSpace(toKey)
                    && string.Equals(fromKey, toKey, StringComparison.OrdinalIgnoreCase))
                {
                    errors.Add($"Transition from '{fromKey}' to '{toKey}' cannot target the same step.");
                }
            }
        }

        foreach (var step in steps)
        {
            var normalizedKey = step.StepKey?.Trim() ?? string.Empty;
            if (step.StepType == WorkflowStepType.EmployeeRevision &&
                !string.IsNullOrWhiteSpace(normalizedKey) &&
                !outgoingSourceKeys.Contains(normalizedKey))
            {
                errors.Add($"EmployeeRevision step '{normalizedKey}' must have at least one outgoing transition to resume execution.");
            }
        }

        if (startStepCount == 1 && endStepCount >= 1)
        {
            ValidateBfsReachability(steps, transitions, errors);
        }

        return errors.Count == 0
            ? GraphValidationResult.Valid()
            : GraphValidationResult.Invalid(errors);
    }

    private static void ValidateBfsReachability(
        IReadOnlyList<CreateWorkflowStepRequest> steps,
        IReadOnlyList<CreateWorkflowTransitionRequest>? transitions,
        List<string> errors)
    {
        var startKey = steps
            .FirstOrDefault(s => s.StepType == WorkflowStepType.Start)
            ?.StepKey?.Trim();

        if (string.IsNullOrWhiteSpace(startKey))
        {
            return;
        }

        var adjacency = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var step in steps)
        {
            var key = step.StepKey?.Trim();
            if (!string.IsNullOrWhiteSpace(key) && !adjacency.ContainsKey(key))
            {
                adjacency[key] = new List<string>();
            }
        }

        if (transitions is not null)
        {
            foreach (var tr in transitions)
            {
                var fromKey = tr.FromStepKey?.Trim() ?? string.Empty;
                var toKey = tr.ToStepKey?.Trim() ?? string.Empty;
                if (adjacency.TryGetValue(fromKey, out var targets) && adjacency.ContainsKey(toKey))
                {
                    targets.Add(toKey);
                }
            }
        }

        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { startKey };
        var queue = new Queue<string>();
        queue.Enqueue(startKey);

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (!adjacency.TryGetValue(current, out var neighbors))
            {
                continue;
            }

            foreach (var next in neighbors)
            {
                if (visited.Add(next))
                {
                    queue.Enqueue(next);
                }
            }
        }

        foreach (var step in steps)
        {
            var key = step.StepKey?.Trim() ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(key) && !visited.Contains(key))
            {
                errors.Add($"Step '{key}' is unreachable from Start step '{startKey}'.");
            }
        }

        var hasReachableEnd = steps.Any(s =>
            s.StepType == WorkflowStepType.End
            && !string.IsNullOrWhiteSpace(s.StepKey)
            && visited.Contains(s.StepKey.Trim()));

        if (!hasReachableEnd)
        {
            errors.Add($"At least one End step must be reachable from Start step '{startKey}'.");
        }
    }
}
