using System.ComponentModel.DataAnnotations;
using WorkWeave.API.Workflows.Models;

namespace WorkWeave.API.Mvc.Models;

public class MvcQuickValidationInputModel
{
    [Required(ErrorMessage = "Workflow code is required.")]
    [StringLength(64, MinimumLength = 3, ErrorMessage = "Workflow code must be between 3 and 64 characters.")]
    [RegularExpression("^[A-Za-z0-9_-]+$", ErrorMessage = "Use only letters, numbers, hyphens, or underscores.")]
    [Display(Name = "Workflow Code")]
    public string WorkflowCode { get; set; } = string.Empty;

    [Required(ErrorMessage = "Workflow name is required.")]
    [StringLength(150, MinimumLength = 3, ErrorMessage = "Workflow name must be between 3 and 150 characters.")]
    [Display(Name = "Workflow Name")]
    public string WorkflowName { get; set; } = string.Empty;

    [Range(1, 1440, ErrorMessage = "Default SLA must be between 1 and 1440 minutes.")]
    [Display(Name = "Default SLA (Minutes)")]
    public int DefaultSlaMinutes { get; set; } = 60;

    [Display(Name = "Include Employee Revision Loop")]
    public bool IncludeEmployeeRevision { get; set; } = true;

    [Display(Name = "Include Terminal End Step")]
    public bool IncludeEndStep { get; set; } = true;
}

public class MvcWorkflowDiagnosticsViewModel
{
    public IReadOnlyList<WorkflowDefinitionSummaryDto> Workflows { get; set; } = [];
    public string? Filter { get; set; }
    public MvcQuickValidationInputModel BlueprintInput { get; set; } = new();
    public IReadOnlyList<string> ValidationErrors { get; set; } = [];
}
