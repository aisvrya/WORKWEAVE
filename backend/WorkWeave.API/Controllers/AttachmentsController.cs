using System.Security.Claims;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WorkWeave.API.Domain.Constants;
using WorkWeave.API.Workflows.Attachments;
using WorkWeave.API.Workflows.Engine;

namespace WorkWeave.API.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/attachments")]
[Route("api/v{version:apiVersion}/attachments")]
[Authorize(Policy = AuthorizationPolicies.AuthenticatedUser)]
public class AttachmentsController(IAttachmentService attachmentService) : ControllerBase
{
    [HttpPost("upload")]
    [RequestSizeLimit(15 * 1024 * 1024)]
    [ProducesResponseType(typeof(AttachmentDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Upload(
        IFormFile? file,
        [FromForm] Guid? workflowInstanceId,
        [FromForm] string? fieldKey,
        CancellationToken cancellationToken)
    {
        if (!TryGetCallerIdentity(out var actorUserId, out var actorRole))
        {
            return Unauthorized();
        }

        if (file is null)
        {
            return Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Attachment required",
                detail: "A multipart form file field named 'file' is required.");
        }

        await using var stream = file.OpenReadStream();
        var result = await attachmentService.UploadAsync(
            file.FileName,
            file.ContentType,
            stream,
            workflowInstanceId,
            fieldKey,
            actorUserId,
            actorRole,
            cancellationToken);

        return result.Succeeded && result.Data is not null
            ? CreatedAtAction(nameof(Download), new { attachmentId = result.Data.Id }, result.Data)
            : MapFailureResult(result);
    }

    [HttpGet("instances/{instanceId:guid}")]
    [ProducesResponseType(typeof(IReadOnlyList<AttachmentDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> ListByInstance(Guid instanceId, CancellationToken cancellationToken)
    {
        if (!TryGetCallerIdentity(out var actorUserId, out var actorRole))
        {
            return Unauthorized();
        }

        var result = await attachmentService.ListByInstanceAsync(instanceId, actorUserId, actorRole, cancellationToken);
        return result.Succeeded ? Ok(result.Data) : MapFailureResult(result);
    }

    [HttpGet("{attachmentId:guid}/download")]
    [ProducesResponseType(typeof(FileStreamResult), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Download(Guid attachmentId, CancellationToken cancellationToken)
    {
        if (!TryGetCallerIdentity(out var actorUserId, out var actorRole))
        {
            return Unauthorized();
        }

        var result = await attachmentService.OpenDownloadAsync(attachmentId, actorUserId, actorRole, cancellationToken);
        if (!result.Succeeded || result.Data is null)
        {
            return MapFailureResult(result);
        }

        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(result.Data.Stream, result.Data.ContentType, result.Data.FileName);
    }

    [HttpDelete("{attachmentId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Remove(Guid attachmentId, CancellationToken cancellationToken)
    {
        if (!TryGetCallerIdentity(out var actorUserId, out var actorRole))
        {
            return Unauthorized();
        }

        var result = await attachmentService.RemoveAsync(attachmentId, actorUserId, actorRole, cancellationToken);
        return result.Succeeded ? NoContent() : MapFailureResult(result);
    }

    private bool TryGetCallerIdentity(out Guid userId, out string role)
    {
        userId = Guid.Empty;
        role = string.Empty;

        var rawId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        var rawRole = User.FindFirstValue(ClaimTypes.Role);
        return Guid.TryParse(rawId, out userId) && !string.IsNullOrWhiteSpace(rawRole) && (role = rawRole).Length > 0;
    }

    private IActionResult MapFailureResult<T>(EngineServiceResult<T> result)
    {
        var (statusCode, title) = result.FailureReason switch
        {
            EngineFailureReason.NotFound => (StatusCodes.Status404NotFound, "Resource not found"),
            EngineFailureReason.Forbidden => (StatusCodes.Status403Forbidden, "Access denied"),
            EngineFailureReason.Conflict => (StatusCodes.Status409Conflict, "Conflict"),
            _ => (StatusCodes.Status400BadRequest, "Validation failed")
        };

        return Problem(statusCode: statusCode, title: title, detail: result.ErrorMessage);
    }
}
