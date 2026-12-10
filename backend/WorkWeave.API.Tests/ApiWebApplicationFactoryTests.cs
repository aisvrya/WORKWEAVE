using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using WorkWeave.API.Auth.Models;
using WorkWeave.API.Controllers;
using WorkWeave.API.Data;
using WorkWeave.API.Domain.Constants;
using WorkWeave.API.Domain.Enums;
using WorkWeave.API.Workflows.Models;

namespace WorkWeave.API.Tests;

public class ApiWebApplicationFactoryTests : IAsyncLifetime
{
    private SqliteConnection _connection = null!;
    private WorkWeaveApiFactory _factory = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        await _connection.OpenAsync();

        var options = new DbContextOptionsBuilder<WorkWeaveDbContext>()
            .UseSqlite(_connection)
            .Options;

        await using (var setupCtx = new TestSqliteWorkWeaveDbContext(options))
        {
            await setupCtx.Database.EnsureCreatedAsync();
        }

        _factory = new WorkWeaveApiFactory(_connection, options);
        _client = _factory.CreateClient();
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task HttpPipeline_EndpointsAuthWorkflowAndTasks_WorkEndToEnd()
    {
        // 1. Health & OpenAPI active; template /weatherforecast removed
        var healthResp = await _client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, healthResp.StatusCode);

        var openApiResp = await _client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, openApiResp.StatusCode);
        var openApiText = await openApiResp.Content.ReadAsStringAsync();
        Assert.Contains("WorkWeave API", openApiText);
        Assert.DoesNotContain("/weatherforecast", openApiText);

        var forecastResp = await _client.GetAsync("/weatherforecast");
        Assert.Equal(HttpStatusCode.NotFound, forecastResp.StatusCode);

        // 2. Unauthenticated check
        var unauthUsers = await _client.GetAsync("/api/users");
        Assert.Equal(HttpStatusCode.Unauthorized, unauthUsers.StatusCode);

        // 3. Seeded Admin login
        var loginResp = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest(
            "admin@workweave.local",
            "IntegrationAdmin!Pass123"));
        Assert.Equal(HttpStatusCode.OK, loginResp.StatusCode);
        var adminAuth = await ReadJsonAsync<LoginResponse>(loginResp);
        Assert.NotNull(adminAuth);

        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth!.AccessToken);

        var meResp = await _client.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.OK, meResp.StatusCode);

        var rolesResp = await _client.GetAsync("/api/auth/roles");
        Assert.Equal(HttpStatusCode.OK, rolesResp.StatusCode);
        var roles = await ReadJsonAsync<List<RoleDto>>(rolesResp);
        var approverRoleId = roles!.First(r => r.Name == SystemRoles.Approver).Id;

        // 4. Create Employee & Approver via HTTP
        var createEmpResp = await _client.PostAsJsonAsync("/api/users", new CreateUserRequest(
            "emp.http@workweave.local", "HTTP Employee", "EmpPass!123", SystemRoles.Employee, "Ops"));
        Assert.Equal(HttpStatusCode.Created, createEmpResp.StatusCode);

        var createAppResp = await _client.PostAsJsonAsync("/api/users", new CreateUserRequest(
            "app.http@workweave.local", "HTTP Approver", "AppPass!123", SystemRoles.Approver, "Finance"));
        Assert.Equal(HttpStatusCode.Created, createAppResp.StatusCode);

        var usersResp = await _client.GetAsync("/api/users");
        Assert.Equal(HttpStatusCode.OK, usersResp.StatusCode);

        // 5. Create & Publish workflow via HTTP
        var createWfResp = await _client.PostAsJsonAsync("/api/workflows", new CreateWorkflowRequest(
            "HTTP-WF-01",
            "HTTP Integration Workflow",
            "End-to-end test workflow",
            "IT",
            new CreateWorkflowVersionRequest(
                "v1",
                60,
                [
                    new CreateWorkflowStepRequest("start", "Start", null, WorkflowStepType.Start, 1, null, null, false, false, null, 0, 0),
                    new CreateWorkflowStepRequest("approve", "Manager Approval", null, WorkflowStepType.HumanApproval, 2, approverRoleId, 30, true, true, null, 200, 0),
                    new CreateWorkflowStepRequest("end", "Done", null, WorkflowStepType.End, 3, null, null, false, false, null, 400, 0)
                ],
                [
                    new CreateWorkflowTransitionRequest("start", "approve", "To Approve", TransitionTriggerType.Sequential, null, 1, true),
                    new CreateWorkflowTransitionRequest("approve", "end", "Approved", TransitionTriggerType.OnApproved, null, 1, false)
                ])));
        Assert.Equal(HttpStatusCode.Created, createWfResp.StatusCode);
        var createdWf = await ReadJsonAsync<WorkflowDefinitionDetailDto>(createWfResp);

        var pubResp = await _client.PostAsync(
            $"/api/workflows/{createdWf!.Id}/versions/{createdWf.Versions[0].Id}/publish",
            null);
        Assert.Equal(HttpStatusCode.OK, pubResp.StatusCode);

        // 6. Employee starts instance via HTTP
        var empLoginResp = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest("emp.http@workweave.local", "EmpPass!123"));
        var empAuth = await ReadJsonAsync<LoginResponse>(empLoginResp);

        using var empClient = _factory.CreateClient();
        empClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", empAuth!.AccessToken);

        // RBAC check: Employee cannot call Admin users or Approver tasks
        Assert.Equal(HttpStatusCode.Forbidden, (await empClient.GetAsync("/api/users")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await empClient.GetAsync("/api/tasks")).StatusCode);

        var startInstResp = await empClient.PostAsJsonAsync("/api/instances", new StartWorkflowInstanceRequest(
            createdWf.Id,
            "HTTP-REQ-1",
            WorkflowPriority.Normal,
            JsonSerializer.SerializeToElement(new { amount = 500 }),
            null));
        Assert.Equal(HttpStatusCode.Created, startInstResp.StatusCode);
        var createdInst = await ReadJsonAsync<WorkflowInstanceDetailDto>(startInstResp);
        Assert.Equal(WorkflowInstanceStatus.WaitingForApproval, createdInst!.Status);

        var empInstancesResp = await empClient.GetAsync("/api/instances");
        Assert.Equal(HttpStatusCode.OK, empInstancesResp.StatusCode);
        var empInstDetailResp = await empClient.GetAsync($"/api/instances/{createdInst.Id}");
        Assert.Equal(HttpStatusCode.OK, empInstDetailResp.StatusCode);

        // 7. Approver claims and approves task via HTTP
        var appLoginResp = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest("app.http@workweave.local", "AppPass!123"));
        var appAuth = await ReadJsonAsync<LoginResponse>(appLoginResp);

        using var appClient = _factory.CreateClient();
        appClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", appAuth!.AccessToken);

        var tasksResp = await appClient.GetAsync("/api/tasks");
        Assert.Equal(HttpStatusCode.OK, tasksResp.StatusCode);
        var tasks = await ReadJsonAsync<List<HumanTaskDto>>(tasksResp);
        var task = Assert.Single(tasks!);

        var claimResp = await appClient.PostAsync($"/api/tasks/{task.Id}/claim", null);
        Assert.Equal(HttpStatusCode.OK, claimResp.StatusCode);

        var approveResp = await appClient.PostAsJsonAsync($"/api/tasks/{task.Id}/approve", new TaskDecisionRequest("Looks good"));
        Assert.Equal(HttpStatusCode.OK, approveResp.StatusCode);
        var actionResult = await ReadJsonAsync<TaskActionResponseDto>(approveResp);
        Assert.Equal(WorkflowInstanceStatus.Completed, actionResult!.InstanceStatus);

        // 8. Analytics HTTP endpoints supported on SQLite + validation/not-found branches
        var bnResp = await appClient.GetAsync($"/api/analytics/workflows/{createdWf.Id}/bottlenecks");
        Assert.True(bnResp.IsSuccessStatusCode, $"Bottlenecks failed ({bnResp.StatusCode}): {await bnResp.Content.ReadAsStringAsync()}");
        Assert.Equal(HttpStatusCode.NotFound, (await appClient.GetAsync($"/api/analytics/workflows/{Guid.NewGuid()}/bottlenecks")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await appClient.GetAsync("/api/analytics/overview?fromUtc=2026-12-10T00:00:00Z&toUtc=2026-12-01T00:00:00Z")).StatusCode);

        // 9. Admin status update & Swagger UI check
        var createdUsers = await ReadJsonAsync<List<UserInfoDto>>(usersResp);
        var empId = createdUsers!.First(u => u.Email == "emp.http@workweave.local").Id;
        Assert.Equal(HttpStatusCode.OK, (await _client.PatchAsJsonAsync($"/api/users/{empId}/status", new UpdateUserStatusRequest(false))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync("/swagger/index.html")).StatusCode);
    }

    private static async Task<T?> ReadJsonAsync<T>(HttpResponseMessage response)
    {
        var json = await response.Content.ReadAsStringAsync();
        return JsonSerializer.Deserialize<T>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
        });
    }

    private sealed class WorkWeaveApiFactory(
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
            builder.UseSetting("Jwt:AccessTokenExpirationMinutes", "60");
            builder.UseSetting("SeedAdmin:Email", "admin@workweave.local");
            builder.UseSetting("SeedAdmin:Password", "IntegrationAdmin!Pass123");
            builder.UseSetting("SeedAdmin:FullName", "Integration Admin");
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
