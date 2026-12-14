using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WorkWeave.API.Domain.Constants;
using WorkWeave.API.Workflows.Notifications;

namespace WorkWeave.API.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/notifications")]
[Route("api/v{version:apiVersion}/notifications")]
[Authorize(Policy = AuthorizationPolicies.AdminOnly)]
public class NotificationsController(IWorkflowNotificationService notificationService) : ControllerBase
{
    [HttpGet("outbox")]
    [ProducesResponseType(typeof(IReadOnlyList<NotificationOutboxDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetOutbox([FromQuery] int limit = 100, CancellationToken cancellationToken = default)
    {
        var messages = await notificationService.GetOutboxAsync(limit, cancellationToken);
        return Ok(messages);
    }
}
