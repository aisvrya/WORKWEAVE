using Microsoft.AspNetCore.Mvc;
using WorkWeave.API.Domain.Enums;
using WorkWeave.API.Mvc.Models;
using WorkWeave.API.Workflows.Models;
using WorkWeave.API.Workflows.Services;
using WorkWeave.API.Workflows.Validation;

namespace WorkWeave.API.Controllers;

[ApiExplorerSettings(IgnoreApi = true)]
public class DiagnosticsController(
    IWorkflowDefinitionService workflowDefinitionService,
    IWorkflowGraphValidator graphValidator) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(
        string? filter = null,
        CancellationToken cancellationToken = default)
    {
        var model = await BuildDiagnosticsViewModelAsync(
            filter,
            new MvcQuickValidationInputModel(),
            validationErrors: [],
            cancellationToken);

        ViewData["Title"] = "NEXFLOW MVC Diagnostics Portal";
        ViewData["RenderedAtUtc"] = DateTimeOffset.UtcNow.ToString("u");
        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ValidateBlueprint(
        [Bind(Prefix = "BlueprintInput")] MvcQuickValidationInputModel blueprintInput,
        CancellationToken cancellationToken = default)
    {
        ViewData["Title"] = "NEXFLOW MVC Diagnostics Portal";
        ViewData["RenderedAtUtc"] = DateTimeOffset.UtcNow.ToString("u");

        if (!ModelState.IsValid)
        {
            var invalidModel = await BuildDiagnosticsViewModelAsync(
                filter: null,
                blueprintInput,
                validationErrors: [],
                cancellationToken);
            return View("Index", invalidModel);
        }

        var (steps, transitions) = BuildSampleGraph(blueprintInput);
        var validation = graphValidator.Validate(steps, transitions, new HashSet<Guid>());

        if (!validation.IsValid)
        {
            foreach (var error in validation.Errors)
            {
                ModelState.AddModelError(string.Empty, error);
            }

            var invalidGraphModel = await BuildDiagnosticsViewModelAsync(
                filter: null,
                blueprintInput,
                validationErrors: validation.Errors,
                cancellationToken);
            return View("Index", invalidGraphModel);
        }

        TempData["StatusMessage"] =
            $"Blueprint '{blueprintInput.WorkflowCode.Trim()}' ({blueprintInput.WorkflowName.Trim()}) passed NEXFLOW graph validation with {steps.Count} steps and {blueprintInput.DefaultSlaMinutes}m default SLA.";
        TempData["LastValidatedCode"] = blueprintInput.WorkflowCode.Trim();

        return RedirectToAction(nameof(Index), new { filter = blueprintInput.WorkflowCode.Trim() });
    }

    private async Task<MvcWorkflowDiagnosticsViewModel> BuildDiagnosticsViewModelAsync(
        string? filter,
        MvcQuickValidationInputModel input,
        IReadOnlyList<string> validationErrors,
        CancellationToken cancellationToken)
    {
        var allPublished = await workflowDefinitionService.GetWorkflowsAsync(
            includeAllVersions: false,
            cancellationToken);

        ViewData["TotalPublishedCount"] = allPublished.Count;

        var trimmedFilter = string.IsNullOrWhiteSpace(filter) ? null : filter.Trim();
        var filtered = trimmedFilter is null
            ? allPublished
            : allPublished
                .Where(w =>
                    w.Code.Contains(trimmedFilter, StringComparison.OrdinalIgnoreCase) ||
                    w.Name.Contains(trimmedFilter, StringComparison.OrdinalIgnoreCase) ||
                    (w.Category?.Contains(trimmedFilter, StringComparison.OrdinalIgnoreCase) ?? false))
                .ToList();

        return new MvcWorkflowDiagnosticsViewModel
        {
            Workflows = filtered,
            Filter = trimmedFilter,
            BlueprintInput = input,
            ValidationErrors = validationErrors
        };
    }

    private static (List<CreateWorkflowStepRequest> Steps, List<CreateWorkflowTransitionRequest> Transitions) BuildSampleGraph(
        MvcQuickValidationInputModel input)
    {
        var steps = new List<CreateWorkflowStepRequest>
        {
            MakeStep("start", "Submit Request", WorkflowStepType.Start, 1),
            MakeStep("process", "Process Request", WorkflowStepType.AutomatedTask, 2, slaMinutes: input.DefaultSlaMinutes)
        };

        var transitions = new List<CreateWorkflowTransitionRequest>
        {
            new("start", "process", "Initial Route", TransitionTriggerType.Sequential, null, 1, true)
        };

        if (input.IncludeEmployeeRevision)
        {
            steps.Add(MakeStep("revise_submission", "Revise & Resubmit", WorkflowStepType.EmployeeRevision, 3));
            transitions.Add(new("process", "revise_submission", "Request Revision", TransitionTriggerType.Conditional, "needsRevision == true", 1, false));
            transitions.Add(new("revise_submission", "process", "Resubmit", TransitionTriggerType.Sequential, null, 1, true));
        }

        if (input.IncludeEndStep)
        {
            var endOrder = input.IncludeEmployeeRevision ? 4 : 3;
            steps.Add(MakeStep("completed", "Completed", WorkflowStepType.End, endOrder));
            transitions.Add(new("process", "completed", "Complete", TransitionTriggerType.Sequential, null, 2, true));
        }

        return (steps, transitions);
    }

    private static CreateWorkflowStepRequest MakeStep(
        string stepKey,
        string name,
        WorkflowStepType stepType,
        int order,
        int? slaMinutes = null) =>
        new(
            StepKey: stepKey,
            Name: name,
            Description: null,
            StepType: stepType,
            SequenceOrder: order,
            AssignedRoleId: null,
            SlaMinutes: slaMinutes,
            RequiresApproval: false,
            AllowRejection: false,
            ConfigurationJson: null,
            PositionX: 0,
            PositionY: 0);
}
