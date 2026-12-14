using System.Security.Claims;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WorkWeave.API.Domain.Constants;
using WorkWeave.API.Workflows.Engine;
using WorkWeave.API.Workflows.Models;

namespace WorkWeave.API.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/instances")]
[Route("api/v{version:apiVersion}/instances")]
[Authorize(Policy = AuthorizationPolicies.AuthenticatedUser)]
public class InstancesController(IWorkflowEngineService engineService) : ControllerBase
{
    [HttpPost]
    [ProducesResponseType(typeof(WorkflowInstanceDetailDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> StartInstance(
        [FromBody] StartWorkflowInstanceRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetCallerIdentity(out var actorUserId, out _))
        {
            return Unauthorized();
        }

        var result = await engineService.StartWorkflowAsync(request, actorUserId, cancellationToken);
        if (result.Succeeded && result.Data is not null)
        {
            return CreatedAtAction(nameof(GetInstanceById), new { id = result.Data.Id }, result.Data);
        }

        return MapFailureResult(result);
    }

    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<WorkflowInstanceSummaryDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetInstances(CancellationToken cancellationToken)
    {
        if (!TryGetCallerIdentity(out var actorUserId, out var actorRole))
        {
            return Unauthorized();
        }

        var instances = await engineService.GetInstancesAsync(actorUserId, actorRole, cancellationToken);
        return Ok(instances);
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(WorkflowInstanceDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetInstanceById(Guid id, CancellationToken cancellationToken)
    {
        if (!TryGetCallerIdentity(out var actorUserId, out var actorRole))
        {
            return Unauthorized();
        }

        var result = await engineService.GetInstanceByIdAsync(id, actorUserId, actorRole, cancellationToken);
        return result.Succeeded ? Ok(result.Data) : MapFailureResult(result);
    }

    [HttpGet("{id:guid}/revision")]
    [ProducesResponseType(typeof(RevisionContextDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> GetRevisionContext(Guid id, CancellationToken cancellationToken)
    {
        if (!TryGetCallerIdentity(out var actorUserId, out _))
        {
            return Unauthorized();
        }

        var result = await engineService.GetRevisionContextAsync(id, actorUserId, cancellationToken);
        return result.Succeeded ? Ok(result.Data) : MapFailureResult(result);
    }

    [HttpPost("{id:guid}/revise")]
    [ProducesResponseType(typeof(WorkflowInstanceDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> ReviseAndResubmit(
        Guid id,
        [FromBody] ReviseWorkflowInstanceRequest? request,
        CancellationToken cancellationToken)
    {
        if (!TryGetCallerIdentity(out var actorUserId, out _))
        {
            return Unauthorized();
        }

        var result = await engineService.ReviseAndResubmitAsync(
            id,
            request ?? new ReviseWorkflowInstanceRequest(),
            actorUserId,
            cancellationToken);

        return result.Succeeded ? Ok(result.Data) : MapFailureResult(result);
    }

    private bool TryGetCallerIdentity(out Guid userId, out string role)
    {
        var rawUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        role = User.FindFirstValue(ClaimTypes.Role) ?? string.Empty;
        return Guid.TryParse(rawUserId, out userId);
    }

    private IActionResult MapFailureResult<T>(EngineServiceResult<T> result) =>
        result.FailureReason switch
        {
            EngineFailureReason.NotFound => Problem(
                title: "Workflow instance or definition not found",
                detail: result.ErrorMessage,
                statusCode: StatusCodes.Status404NotFound),
            EngineFailureReason.Conflict => Problem(
                title: "Workflow state conflict",
                detail: result.ErrorMessage,
                statusCode: StatusCodes.Status409Conflict),
            EngineFailureReason.Forbidden => Problem(
                title: "Access denied",
                detail: result.ErrorMessage,
                statusCode: StatusCodes.Status403Forbidden),
            _ => Problem(
                title: "Invalid workflow execution request",
                detail: result.ErrorMessage,
                statusCode: StatusCodes.Status400BadRequest)
        };
}
