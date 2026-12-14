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
[Route("api/tasks")]
[Route("api/v{version:apiVersion}/tasks")]
[Authorize(Policy = AuthorizationPolicies.ApproverOrAdmin)]
public class TasksController(IHumanTaskService taskService) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<HumanTaskDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetTasks(CancellationToken cancellationToken)
    {
        if (!TryGetCallerIdentity(out var actorUserId, out var actorRole))
        {
            return Unauthorized();
        }

        var tasks = await taskService.GetAccessibleTasksAsync(actorUserId, actorRole, cancellationToken);
        return Ok(tasks);
    }

    [HttpPost("{taskId:guid}/claim")]
    [ProducesResponseType(typeof(HumanTaskDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> ClaimTask(Guid taskId, CancellationToken cancellationToken)
    {
        if (!TryGetCallerIdentity(out var actorUserId, out var actorRole))
        {
            return Unauthorized();
        }

        var result = await taskService.ClaimTaskAsync(taskId, actorUserId, actorRole, cancellationToken);
        return result.Succeeded ? Ok(result.Data) : MapFailureResult(result);
    }

    [HttpPost("{taskId:guid}/approve")]
    [ProducesResponseType(typeof(TaskActionResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> ApproveTask(
        Guid taskId,
        [FromBody] TaskDecisionRequest? request,
        CancellationToken cancellationToken)
    {
        if (!TryGetCallerIdentity(out var actorUserId, out var actorRole))
        {
            return Unauthorized();
        }

        var result = await taskService.ApproveTaskAsync(taskId, request, actorUserId, actorRole, cancellationToken);
        return result.Succeeded ? Ok(result.Data) : MapFailureResult(result);
    }

    [HttpPost("{taskId:guid}/reject")]
    [ProducesResponseType(typeof(TaskActionResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> RejectTask(
        Guid taskId,
        [FromBody] TaskDecisionRequest? request,
        CancellationToken cancellationToken)
    {
        if (!TryGetCallerIdentity(out var actorUserId, out var actorRole))
        {
            return Unauthorized();
        }

        var result = await taskService.RejectTaskAsync(taskId, request, actorUserId, actorRole, cancellationToken);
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
                title: "Human task not found",
                detail: result.ErrorMessage,
                statusCode: StatusCodes.Status404NotFound),
            EngineFailureReason.Conflict => Problem(
                title: "Human task state conflict",
                detail: result.ErrorMessage,
                statusCode: StatusCodes.Status409Conflict),
            EngineFailureReason.Forbidden => Problem(
                title: "Task access denied",
                detail: result.ErrorMessage,
                statusCode: StatusCodes.Status403Forbidden),
            _ => Problem(
                title: "Invalid human task request",
                detail: result.ErrorMessage,
                statusCode: StatusCodes.Status400BadRequest)
        };
}
