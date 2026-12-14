using System.Security.Claims;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WorkWeave.API.Domain.Constants;
using WorkWeave.API.Workflows.Models;
using WorkWeave.API.Workflows.Services;

namespace WorkWeave.API.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/workflows")]
[Route("api/v{version:apiVersion}/workflows")]
[Authorize(Policy = AuthorizationPolicies.AuthenticatedUser)]
public class WorkflowsController(IWorkflowDefinitionService workflowService) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<WorkflowDefinitionSummaryDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetWorkflows(CancellationToken cancellationToken)
    {
        var isAdmin = User.IsInRole(SystemRoles.Admin);
        var workflows = await workflowService.GetWorkflowsAsync(includeAllVersions: isAdmin, cancellationToken);
        return Ok(workflows);
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(WorkflowDefinitionDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetWorkflowById(Guid id, CancellationToken cancellationToken)
    {
        var isAdmin = User.IsInRole(SystemRoles.Admin);
        var workflow = await workflowService.GetWorkflowByIdAsync(id, includeAllVersions: isAdmin, cancellationToken);
        return workflow is null ? NotFound() : Ok(workflow);
    }

    [HttpPost]
    [Authorize(Policy = AuthorizationPolicies.AdminOnly)]
    [ProducesResponseType(typeof(WorkflowDefinitionDetailDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> CreateWorkflow(
        [FromBody] CreateWorkflowRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetActorUserId(out var actorUserId))
        {
            return Unauthorized();
        }

        var result = await workflowService.CreateWorkflowAsync(request, actorUserId, cancellationToken);
        if (result.Succeeded && result.Data is not null)
        {
            return CreatedAtAction(nameof(GetWorkflowById), new { id = result.Data.Id }, result.Data);
        }

        return MapFailureResult(result);
    }

    [HttpPost("{id:guid}/versions")]
    [Authorize(Policy = AuthorizationPolicies.AdminOnly)]
    [ProducesResponseType(typeof(WorkflowVersionDetailDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> CreateDraftVersion(
        Guid id,
        [FromBody] CreateWorkflowVersionRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetActorUserId(out var actorUserId))
        {
            return Unauthorized();
        }

        var result = await workflowService.CreateDraftVersionAsync(id, request, actorUserId, cancellationToken);
        if (result.Succeeded && result.Data is not null)
        {
            return Created($"/api/workflows/{id}/versions/{result.Data.Id}", result.Data);
        }

        return MapFailureResult(result);
    }

    [HttpPut("{id:guid}/versions/{versionId:guid}")]
    [Authorize(Policy = AuthorizationPolicies.AdminOnly)]
    [ProducesResponseType(typeof(WorkflowVersionDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> UpdateDraftVersion(
        Guid id,
        Guid versionId,
        [FromBody] CreateWorkflowVersionRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetActorUserId(out var actorUserId))
        {
            return Unauthorized();
        }

        var result = await workflowService.UpdateDraftVersionAsync(id, versionId, request, actorUserId, cancellationToken);
        return result.Succeeded ? Ok(result.Data) : MapFailureResult(result);
    }

    [HttpPost("{id:guid}/versions/{versionId:guid}/publish")]
    [Authorize(Policy = AuthorizationPolicies.AdminOnly)]
    [ProducesResponseType(typeof(WorkflowVersionDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> PublishVersion(
        Guid id,
        Guid versionId,
        CancellationToken cancellationToken)
    {
        if (!TryGetActorUserId(out var actorUserId))
        {
            return Unauthorized();
        }

        var result = await workflowService.PublishVersionAsync(id, versionId, actorUserId, cancellationToken);
        return result.Succeeded ? Ok(result.Data) : MapFailureResult(result);
    }

    private bool TryGetActorUserId(out Guid userId)
    {
        var rawUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(rawUserId, out userId);
    }

    private IActionResult MapFailureResult<T>(WorkflowServiceResult<T> result)
    {
        if (result.FailureReason == WorkflowFailureReason.ValidationError && result.Errors is { Count: > 0 })
        {
            var modelState = new Microsoft.AspNetCore.Mvc.ModelBinding.ModelStateDictionary();
            foreach (var error in result.Errors)
            {
                modelState.AddModelError("graph", error);
            }

            return ValidationProblem(
                title: "Workflow validation failed",
                detail: result.ErrorMessage,
                modelStateDictionary: modelState);
        }

        return result.FailureReason switch
        {
            WorkflowFailureReason.NotFound => Problem(
                title: "Workflow resource not found",
                detail: result.ErrorMessage,
                statusCode: StatusCodes.Status404NotFound),
            WorkflowFailureReason.Conflict => Problem(
                title: "Workflow state conflict",
                detail: result.ErrorMessage,
                statusCode: StatusCodes.Status409Conflict),
            _ => Problem(
                title: "Invalid workflow request",
                detail: result.ErrorMessage,
                statusCode: StatusCodes.Status400BadRequest)
        };
    }
}
