using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using WorkWeave.API.Domain.Constants;
using WorkWeave.API.Workflows.Ai;

namespace WorkWeave.API.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/ai")]
[Route("api/v{version:apiVersion}/ai")]
[Authorize(Policy = AuthorizationPolicies.AdminOnly)]
public class WeaveAiController(IWeaveAiWorkflowGenerator generator) : ControllerBase
{
    /// <summary>
    /// Converts a natural-language business process description into a validated, unsaved workflow draft preview.
    /// Does not save or publish automatically.
    /// </summary>
    [HttpPost("workflows/generate")]
    [ProducesResponseType(typeof(GeneratedWorkflowDraftResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status502BadGateway)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GenerateWorkflowDraft(
        [FromBody] GenerateWorkflowDraftRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await generator.GenerateDraftPreviewAsync(request, cancellationToken);
            if (result.Succeeded && result.Data is not null)
            {
                return Ok(result.Data);
            }

            var modelState = new ModelStateDictionary();
            if (result.ValidationErrors is { Count: > 0 })
            {
                foreach (var err in result.ValidationErrors)
                {
                    modelState.AddModelError("graph", err);
                }
            }

            return ValidationProblem(
                title: "Generated workflow validation failed",
                detail: result.ErrorMessage,
                modelStateDictionary: modelState);
        }
        catch (AiProviderException ex)
        {
            return ex.Reason switch
            {
                AiProviderFailureReason.NotConfigured or AiProviderFailureReason.Unavailable => Problem(
                    title: "WEAVE AI provider unavailable",
                    detail: ex.Message,
                    statusCode: StatusCodes.Status503ServiceUnavailable),
                AiProviderFailureReason.RateLimited => Problem(
                    title: "WEAVE AI rate limit exceeded",
                    detail: ex.Message,
                    statusCode: StatusCodes.Status429TooManyRequests),
                _ => Problem(
                    title: "WEAVE AI generation error",
                    detail: ex.Message,
                    statusCode: StatusCodes.Status502BadGateway)
            };
        }
    }
}
