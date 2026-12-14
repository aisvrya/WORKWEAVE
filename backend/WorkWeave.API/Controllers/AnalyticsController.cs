using System.Security.Claims;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WorkWeave.API.Domain.Constants;
using WorkWeave.API.Workflows.Analytics;
using WorkWeave.API.Workflows.Engine;

namespace WorkWeave.API.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/analytics")]
[Route("api/v{version:apiVersion}/analytics")]
[Authorize(Policy = AuthorizationPolicies.AuthenticatedUser)]
public class AnalyticsController(IProcessIntelligenceService analyticsService) : ControllerBase
{
    [HttpGet("overview")]
    [ProducesResponseType(typeof(AnalyticsOverviewDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetOverview(
        [FromQuery] AnalyticsFilterRequest filter,
        CancellationToken cancellationToken)
    {
        if (!TryGetCallerIdentity(out var actorUserId, out var actorRole))
        {
            return Unauthorized();
        }

        var result = await analyticsService.GetOverviewAsync(filter, actorUserId, actorRole, cancellationToken);
        return result.Succeeded ? Ok(result.Data) : MapFailureResult(result);
    }

    [HttpGet("workflows/{workflowId:guid}")]
    [ProducesResponseType(typeof(WorkflowDetailAnalyticsDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetWorkflowAnalytics(
        Guid workflowId,
        [FromQuery] AnalyticsFilterRequest filter,
        CancellationToken cancellationToken)
    {
        if (!TryGetCallerIdentity(out var actorUserId, out var actorRole))
        {
            return Unauthorized();
        }

        var result = await analyticsService.GetWorkflowAnalyticsAsync(
            workflowId, filter, actorUserId, actorRole, cancellationToken);
        return result.Succeeded ? Ok(result.Data) : MapFailureResult(result);
    }

    [HttpGet("workflows/{workflowId:guid}/bottlenecks")]
    [ProducesResponseType(typeof(WorkflowBottlenecksDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetWorkflowBottlenecks(
        Guid workflowId,
        [FromQuery] AnalyticsFilterRequest filter,
        CancellationToken cancellationToken)
    {
        if (!TryGetCallerIdentity(out var actorUserId, out var actorRole))
        {
            return Unauthorized();
        }

        var result = await analyticsService.GetWorkflowBottlenecksAsync(
            workflowId, filter, actorUserId, actorRole, cancellationToken);
        return result.Succeeded ? Ok(result.Data) : MapFailureResult(result);
    }

    [HttpGet("workflows/{workflowId:guid}/process-graph")]
    [ProducesResponseType(typeof(ProcessGraphDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetWorkflowProcessGraph(
        Guid workflowId,
        [FromQuery] AnalyticsFilterRequest filter,
        CancellationToken cancellationToken)
    {
        if (!TryGetCallerIdentity(out var actorUserId, out var actorRole))
        {
            return Unauthorized();
        }

        var result = await analyticsService.GetWorkflowProcessGraphAsync(
            workflowId, filter, actorUserId, actorRole, cancellationToken);
        return result.Succeeded ? Ok(result.Data) : MapFailureResult(result);
    }

    [HttpGet("workflows/{workflowId:guid}/rework")]
    [ProducesResponseType(typeof(WorkflowReworkReportDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetWorkflowRework(
        Guid workflowId,
        [FromQuery] AnalyticsFilterRequest filter,
        CancellationToken cancellationToken)
    {
        if (!TryGetCallerIdentity(out var actorUserId, out var actorRole))
        {
            return Unauthorized();
        }

        var result = await analyticsService.GetWorkflowReworkAsync(
            workflowId, filter, actorUserId, actorRole, cancellationToken);
        return result.Succeeded ? Ok(result.Data) : MapFailureResult(result);
    }

    [HttpGet("sla-report")]
    [ProducesResponseType(typeof(AdvancedSlaReportDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetSlaReport(
        [FromQuery] SlaReportFilterRequest filter,
        CancellationToken cancellationToken)
    {
        if (!TryGetCallerIdentity(out var actorUserId, out var actorRole))
        {
            return Unauthorized();
        }

        var slaService = HttpContext.RequestServices.GetRequiredService<ISlaReportingService>();
        var result = await slaService.GetSlaReportAsync(filter, actorUserId, actorRole, cancellationToken: cancellationToken);
        return result.Succeeded ? Ok(result.Data) : MapFailureResult(result);
    }

    [HttpGet("sla-report/export")]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> ExportSlaReportCsv(
        [FromQuery] SlaReportFilterRequest filter,
        CancellationToken cancellationToken)
    {
        if (!TryGetCallerIdentity(out var actorUserId, out var actorRole))
        {
            return Unauthorized();
        }

        var slaService = HttpContext.RequestServices.GetRequiredService<ISlaReportingService>();
        var result = await slaService.GetSlaReportAsync(filter, actorUserId, actorRole, cancellationToken: cancellationToken);
        if (!result.Succeeded || result.Data is null)
        {
            return MapFailureResult(result);
        }

        var csv = slaService.GenerateCsv(result.Data);
        var bytes = System.Text.Encoding.UTF8.GetBytes(csv);
        return File(bytes, "text/csv; charset=utf-8", $"workweave-sla-report-{DateTimeOffset.UtcNow:yyyyMMdd}.csv");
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
                title: "Workflow not found",
                detail: result.ErrorMessage,
                statusCode: StatusCodes.Status404NotFound),
            EngineFailureReason.Forbidden => Problem(
                title: "Analytics access denied",
                detail: result.ErrorMessage,
                statusCode: StatusCodes.Status403Forbidden),
            _ => Problem(
                title: "Invalid analytics filter",
                detail: result.ErrorMessage,
                statusCode: StatusCodes.Status400BadRequest)
        };
}
