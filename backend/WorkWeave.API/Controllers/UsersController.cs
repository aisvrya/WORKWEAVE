using System.Security.Claims;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WorkWeave.API.Auth.Models;
using WorkWeave.API.Auth.Services;
using WorkWeave.API.Domain.Constants;

namespace WorkWeave.API.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/users")]
[Route("api/v{version:apiVersion}/users")]
[Authorize(Policy = AuthorizationPolicies.AdminOnly)]
public class UsersController(IAuthService authService) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<UserInfoDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetUsers(CancellationToken cancellationToken)
    {
        var users = await authService.GetUsersAsync(cancellationToken);
        return Ok(users);
    }

    [HttpPost]
    [ProducesResponseType(typeof(UserInfoDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> CreateUser([FromBody] CreateUserRequest request, CancellationToken cancellationToken)
    {
        var result = await authService.CreateUserAsync(request, cancellationToken);

        if (result.Succeeded && result.Data is not null)
        {
            return Created($"/api/users/{result.Data.Id}", result.Data);
        }

        return result.FailureReason switch
        {
            AuthFailureReason.Conflict => Problem(
                title: "Duplicate email",
                detail: result.ErrorMessage,
                statusCode: StatusCodes.Status409Conflict),
            _ => Problem(
                title: "Invalid user request",
                detail: result.ErrorMessage,
                statusCode: StatusCodes.Status400BadRequest)
        };
    }

    [HttpPatch("{userId:guid}/status")]
    [ProducesResponseType(typeof(UserInfoDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> UpdateUserStatus(
        Guid userId,
        [FromBody] UpdateUserStatusRequest request,
        CancellationToken cancellationToken)
    {
        var rawActorId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(rawActorId, out var actorUserId))
        {
            return Unauthorized();
        }

        var result = await authService.UpdateUserStatusAsync(userId, request.IsActive, actorUserId, cancellationToken);

        if (result.Succeeded)
        {
            return Ok(result.Data);
        }

        return result.FailureReason switch
        {
            AuthFailureReason.NotFound => Problem(
                title: "User not found",
                detail: result.ErrorMessage,
                statusCode: StatusCodes.Status404NotFound),
            _ => Problem(
                title: "Invalid status update",
                detail: result.ErrorMessage,
                statusCode: StatusCodes.Status400BadRequest)
        };
    }
}
