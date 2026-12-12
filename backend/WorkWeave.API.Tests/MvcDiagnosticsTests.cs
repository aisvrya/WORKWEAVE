using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using WorkWeave.API.Controllers;
using WorkWeave.API.Data;
using WorkWeave.API.Mvc.Models;
using WorkWeave.API.Workflows.Models;
using WorkWeave.API.Workflows.Services;
using WorkWeave.API.Workflows.Validation;

namespace WorkWeave.API.Tests;

public class MvcDiagnosticsTests : IAsyncLifetime
{
    private SqliteConnection _connection = null!;
    private MvcTestFactory _factory = null!;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        await _connection.OpenAsync();

        var options = new DbContextOptionsBuilder<WorkWeaveDbContext>()
            .UseSqlite(_connection)
            .Options;

        await using var ctx = new TestSqliteWorkWeaveDbContext(options);
        await ctx.Database.EnsureCreatedAsync();

        _factory = new MvcTestFactory(_connection, options);
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task Index_LoadsPublishedWorkflows_PopulatesViewDataAndFiltersByQuery()
    {
        var controller = BuildController([
            new WorkflowDefinitionSummaryDto(Guid.NewGuid(), "LEAVE_V1", "Leave Approval", null, "HR", true, Guid.NewGuid(), DateTimeOffset.UtcNow, null, 1, 1, Guid.NewGuid(), 1),
            new WorkflowDefinitionSummaryDto(Guid.NewGuid(), "INV_01", "Invoice Review", null, "Finance", true, Guid.NewGuid(), DateTimeOffset.UtcNow, null, 1, 1, Guid.NewGuid(), 1)
        ]);

        var result = await controller.Index("leave");

        var viewResult = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<MvcWorkflowDiagnosticsViewModel>(viewResult.Model);
        Assert.Equal("NEXFLOW MVC Diagnostics Portal", controller.ViewData["Title"]);
        Assert.Equal(2, controller.ViewData["TotalPublishedCount"]);
        Assert.Equal("leave", model.Filter);
        var single = Assert.Single(model.Workflows);
        Assert.Equal("LEAVE_V1", single.Code);
    }

    [Fact]
    public async Task ValidateBlueprint_InvalidModelStateOrInvalidGraph_ReturnsViewWithErrors()
    {
        var controller = BuildController([]);
        controller.ModelState.AddModelError("BlueprintInput.WorkflowCode", "Required");

        var invalidModelResult = await controller.ValidateBlueprint(new MvcQuickValidationInputModel());
        Assert.IsType<ViewResult>(invalidModelResult);
        Assert.False(controller.TempData.ContainsKey("StatusMessage"));

        var graphController = BuildController([]);
        var missingEndInput = new MvcQuickValidationInputModel
        {
            WorkflowCode = "NO_END_BP",
            WorkflowName = "Missing End",
            DefaultSlaMinutes = 60,
            IncludeEmployeeRevision = true,
            IncludeEndStep = false
        };

        var invalidGraphResult = await graphController.ValidateBlueprint(missingEndInput);
        var view = Assert.IsType<ViewResult>(invalidGraphResult);
        var vm = Assert.IsType<MvcWorkflowDiagnosticsViewModel>(view.Model);
        Assert.Contains(vm.ValidationErrors, e => e.Contains("End step", StringComparison.OrdinalIgnoreCase));
        Assert.False(graphController.ModelState.IsValid);
    }

    [Fact]
    public async Task ValidateBlueprint_ValidInputAndGraph_SetsTempDataAndRedirectsToIndex()
    {
        var controller = BuildController([]);
        var input = new MvcQuickValidationInputModel
        {
            WorkflowCode = "EXPENSE_BP",
            WorkflowName = "Expense Blueprint",
            DefaultSlaMinutes = 120,
            IncludeEmployeeRevision = true,
            IncludeEndStep = true
        };

        var result = await controller.ValidateBlueprint(input);

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(nameof(DiagnosticsController.Index), redirect.ActionName);
        Assert.Contains("EXPENSE_BP", controller.TempData["StatusMessage"]?.ToString());
        Assert.Equal("EXPENSE_BP", controller.TempData["LastValidatedCode"]);
    }

    [Fact]
    public async Task MvcHttpPipeline_RendersViewsEnforcesAntiforgeryValidatesModelAndPersistsTempDataAcrossPrgRedirect()
    {
        using var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });

        // 1. GET renders strongly typed view with Layout, ViewData, Partial View & AntiForgery token
        var getResp = await client.GetAsync("/mvc/diagnostics");
        Assert.Equal(HttpStatusCode.OK, getResp.StatusCode);
        var html = await getResp.Content.ReadAsStringAsync();
        Assert.Contains("NEXFLOW MVC Diagnostics Portal", html);
        Assert.Contains("Published Workflow Catalog", html);
        Assert.Contains("__RequestVerificationToken", html);

        var tokenMatch = Regex.Match(
            html,
            "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"",
            RegexOptions.IgnoreCase);
        Assert.True(tokenMatch.Success);
        var antiForgeryToken = tokenMatch.Groups[1].Value;

        // 2. POST without antiforgery token is blocked (400)
        var missingTokenResp = await client.PostAsync(
            "/mvc/diagnostics/ValidateBlueprint",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["BlueprintInput.WorkflowCode"] = "VALID_CODE",
                ["BlueprintInput.WorkflowName"] = "Valid Blueprint"
            }));
        Assert.Equal(HttpStatusCode.BadRequest, missingTokenResp.StatusCode);

        // 3. POST with valid token but invalid DataAnnotations renders validation errors in view
        var invalidFormResp = await client.PostAsync(
            "/mvc/diagnostics/ValidateBlueprint",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = antiForgeryToken,
                ["BlueprintInput.WorkflowCode"] = "x", // violates min length 3
                ["BlueprintInput.WorkflowName"] = "ab",
                ["BlueprintInput.DefaultSlaMinutes"] = "5000" // violates Range(1, 1440)
            }));
        Assert.Equal(HttpStatusCode.OK, invalidFormResp.StatusCode);
        var invalidHtml = await invalidFormResp.Content.ReadAsStringAsync();
        Assert.Contains("between 3 and 64 characters", invalidHtml);
        Assert.Contains("between 1 and 1440 minutes", invalidHtml);

        // 4. POST with valid DataAnnotations + graph redirects (302 PRG) and TempData survives redirect
        var validFormResp = await client.PostAsync(
            "/mvc/diagnostics/ValidateBlueprint",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = antiForgeryToken,
                ["BlueprintInput.WorkflowCode"] = "MVC_TEST_FLOW",
                ["BlueprintInput.WorkflowName"] = "MVC Test Blueprint",
                ["BlueprintInput.DefaultSlaMinutes"] = "45",
                ["BlueprintInput.IncludeEmployeeRevision"] = "true",
                ["BlueprintInput.IncludeEndStep"] = "true"
            }));
        Assert.Equal(HttpStatusCode.Redirect, validFormResp.StatusCode);
        var redirectLocation = validFormResp.Headers.Location?.ToString();
        Assert.NotNull(redirectLocation);

        var redirectedResp = await client.GetAsync(redirectLocation);
        Assert.Equal(HttpStatusCode.OK, redirectedResp.StatusCode);
        var redirectedHtml = await redirectedResp.Content.ReadAsStringAsync();
        Assert.Contains("MVC_TEST_FLOW", redirectedHtml);
        Assert.Contains("passed NEXFLOW graph validation", redirectedHtml);

        // 5. OpenAPI stays REST-only and excludes MVC Diagnostics controller
        var openApiResp = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, openApiResp.StatusCode);
        var openApi = await openApiResp.Content.ReadAsStringAsync();
        Assert.DoesNotContain("/mvc/diagnostics", openApi, StringComparison.OrdinalIgnoreCase);
    }

    private static DiagnosticsController BuildController(IReadOnlyList<WorkflowDefinitionSummaryDto> workflows)
    {
        var controller = new DiagnosticsController(
            new StubWorkflowDefinitionService(workflows),
            new WorkflowGraphValidator());
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
        controller.TempData = new TempDataDictionary(controller.HttpContext, new StubTempDataProvider());
        return controller;
    }

    private sealed class StubWorkflowDefinitionService(IReadOnlyList<WorkflowDefinitionSummaryDto> workflows)
        : IWorkflowDefinitionService
    {
        public Task<IReadOnlyList<WorkflowDefinitionSummaryDto>> GetWorkflowsAsync(
            bool includeAllVersions, CancellationToken cancellationToken = default) =>
            Task.FromResult(workflows);

        public Task<WorkflowDefinitionDetailDto?> GetWorkflowByIdAsync(Guid workflowId, bool includeAllVersions, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<WorkflowServiceResult<WorkflowDefinitionDetailDto>> CreateWorkflowAsync(CreateWorkflowRequest request, Guid actorUserId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<WorkflowServiceResult<WorkflowVersionDetailDto>> CreateDraftVersionAsync(Guid workflowId, CreateWorkflowVersionRequest request, Guid actorUserId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<WorkflowServiceResult<WorkflowVersionDetailDto>> UpdateDraftVersionAsync(Guid workflowId, Guid versionId, CreateWorkflowVersionRequest request, Guid actorUserId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<WorkflowServiceResult<WorkflowVersionDetailDto>> PublishVersionAsync(Guid workflowId, Guid versionId, Guid actorUserId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class StubTempDataProvider : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }

    private sealed class MvcTestFactory(
        SqliteConnection connection,
        DbContextOptions<WorkWeaveDbContext> dbOptions) : WebApplicationFactory<AuthController>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("ConnectionStrings:DefaultConnection", "DataSource=:memory:");
            builder.UseSetting("Jwt:Issuer", "WorkWeave.API");
            builder.UseSetting("Jwt:Audience", "WorkWeave.Client");
            builder.UseSetting("Jwt:SigningKey", "IntegrationTestSigningKeyAtLeast32Bytes!");
            builder.UseSetting("SeedAdmin:Email", "admin@workweave.local");
            builder.UseSetting("SeedAdmin:Password", "IntegrationAdmin!Pass123");
            builder.UseSetting("SlaMonitor:Enabled", "false");

            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<WorkWeaveDbContext>>();
                services.RemoveAll<WorkWeaveDbContext>();
                services.AddSingleton(connection);
                services.AddSingleton(dbOptions);
                services.AddScoped<WorkWeaveDbContext>(_ => new TestSqliteWorkWeaveDbContext(dbOptions));
            });
        }
    }
}
