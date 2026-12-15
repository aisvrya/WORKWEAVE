using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Moq;
using WorkWeave.API.Auth.Models;
using WorkWeave.API.Controllers;
using WorkWeave.API.Data;
using WorkWeave.API.Domain.Constants;
using WorkWeave.API.Domain.Enums;
using WorkWeave.API.Workflows.Analytics;
using WorkWeave.API.Workflows.Attachments;
using WorkWeave.API.Workflows.Models;
using WorkWeave.API.Workflows.Notifications;

namespace WorkWeave.API.Tests;

public class V11EndToEndApiTests : IAsyncLifetime
{
    private SqliteConnection _connection = null!;
    private string _storageRoot = null!;
    private Mock<IEmailSender> _mockEmailSender = null!;
    private V11ApiFactory _factory = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        await _connection.OpenAsync();
        _storageRoot = Path.Combine(Path.GetTempPath(), $"ww-v11-e2e-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_storageRoot);

        _mockEmailSender = new Mock<IEmailSender>();
        _mockEmailSender
            .Setup(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var options = new DbContextOptionsBuilder<WorkWeaveDbContext>()
            .UseSqlite(_connection)
            .Options;

        await using (var setupCtx = new TestSqliteWorkWeaveDbContext(options))
        {
            await setupCtx.Database.EnsureCreatedAsync();
        }

        _factory = new V11ApiFactory(_connection, options, _storageRoot, _mockEmailSender.Object);
        _client = _factory.CreateClient();
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
        await _connection.DisposeAsync();
        if (Directory.Exists(_storageRoot))
        {
            Directory.Delete(_storageRoot, recursive: true);
        }
    }

    [Fact]
    public async Task AttachmentsSlaReportingAndNotifications_WorkEndToEndAcrossRoles()
    {
        var adminAuth = await LoginAsync("admin@workweave.local", "IntegrationAdmin!Pass123");
        using var adminClient = CreateAuthClient(adminAuth.AccessToken);

        var roles = await ReadJsonAsync<List<RoleDto>>(await adminClient.GetAsync("/api/auth/roles"));
        var approverRoleId = roles!.First(r => r.Name == SystemRoles.Approver).Id;

        await adminClient.PostAsJsonAsync("/api/users", new CreateUserRequest("emp1.v11@workweave.local", "Emp V11", "EmpPass!123", SystemRoles.Employee, "Ops"));
        await adminClient.PostAsJsonAsync("/api/users", new CreateUserRequest("emp2.v11@workweave.local", "Emp2 V11", "EmpPass!123", SystemRoles.Employee, "Ops"));
        await adminClient.PostAsJsonAsync("/api/users", new CreateUserRequest("app.v11@workweave.local", "App V11", "AppPass!123", SystemRoles.Approver, "Finance"));

        var emp1Auth = await LoginAsync("emp1.v11@workweave.local", "EmpPass!123");
        var emp2Auth = await LoginAsync("emp2.v11@workweave.local", "EmpPass!123");
        var appAuth = await LoginAsync("app.v11@workweave.local", "AppPass!123");

        using var emp1Client = CreateAuthClient(emp1Auth.AccessToken);
        using var emp2Client = CreateAuthClient(emp2Auth.AccessToken);
        using var appClient = CreateAuthClient(appAuth.AccessToken);

        // Create workflow with Start -> HumanApproval (SLA 60m) -> End
        var createWf = await adminClient.PostAsJsonAsync("/api/workflows", new CreateWorkflowRequest(
            "V11_E2E_WF",
            "V11 End to End",
            "Validates attachments, notifications, and SLA reporting",
            "Operations",
            new CreateWorkflowVersionRequest(
                "Initial v1.1 workflow",
                60,
                [
                    new CreateWorkflowStepRequest("start", "Start", null, WorkflowStepType.Start, 1, null, null, false, false,
                        "{\"formFields\":[{\"key\":\"supportingDoc\",\"label\":\"Supporting Doc\",\"type\":\"file\",\"validation\":{\"required\":true},\"allowMultiple\":false,\"maxFiles\":1}]}", 0, 0),
                    new CreateWorkflowStepRequest("mgr", "Manager Review", null, WorkflowStepType.HumanApproval, 2, approverRoleId, 60, true, true, null, 0, 0),
                    new CreateWorkflowStepRequest("end", "End", null, WorkflowStepType.End, 3, null, null, false, false, null, 0, 0)
                ],
                [
                    new CreateWorkflowTransitionRequest("start", "mgr", "To Manager", TransitionTriggerType.Sequential, null, 1, true),
                    new CreateWorkflowTransitionRequest("mgr", "end", "Approved", TransitionTriggerType.OnApproved, null, 1, false),
                    new CreateWorkflowTransitionRequest("mgr", "end", "Rejected", TransitionTriggerType.OnRejected, null, 2, false)
                ])));
        Assert.Equal(HttpStatusCode.Created, createWf.StatusCode);
        var wf = await ReadJsonAsync<WorkflowDefinitionDetailDto>(createWf);
        var pub = await adminClient.PostAsync($"/api/workflows/{wf!.Id}/versions/{wf.Versions[0].Id}/publish", null);
        Assert.Equal(HttpStatusCode.OK, pub.StatusCode);

        // Employee 1 rejects invalid .exe upload, uploads valid PDF
        using var badForm = BuildMultipart("evil.exe", "application/octet-stream", "MZbad"u8.ToArray(), null, "supportingDoc");
        var badUploadResp = await emp1Client.PostAsync("/api/attachments/upload", badForm);
        Assert.Equal(HttpStatusCode.BadRequest, badUploadResp.StatusCode);

        using var goodForm = BuildMultipart("invoice.pdf", "application/pdf", Encoding.ASCII.GetBytes("%PDF-1.7\n1 0 obj\n%%EOF"), null, "supportingDoc");
        var goodUploadResp = await emp1Client.PostAsync("/api/attachments/upload", goodForm);
        Assert.Equal(HttpStatusCode.Created, goodUploadResp.StatusCode);
        var attachment = await ReadJsonAsync<AttachmentDto>(goodUploadResp);
        Assert.Equal(AttachmentStatus.Temporary, attachment!.Status);

        // Employee 1 starts instance referencing uploaded attachment
        var startResp = await emp1Client.PostAsJsonAsync("/api/instances", new StartWorkflowInstanceRequest(
            wf.Id,
            "V11-001",
            WorkflowPriority.High,
            null,
            $"{{\"supportingDoc\":\"{attachment.Id}\"}}",
            [attachment.Id]));
        Assert.Equal(HttpStatusCode.Created, startResp.StatusCode);
        var instance = await ReadJsonAsync<WorkflowInstanceDetailDto>(startResp);

        // Employee 2 forbidden from listing or downloading Employee 1's attachment
        Assert.Equal(HttpStatusCode.Forbidden, (await emp2Client.GetAsync($"/api/attachments/instances/{instance!.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await emp2Client.GetAsync($"/api/attachments/{attachment.Id}/download")).StatusCode);

        // Approver can list & download attachment, claim & approve task
        var appList = await appClient.GetAsync($"/api/attachments/instances/{instance.Id}");
        Assert.Equal(HttpStatusCode.OK, appList.StatusCode);
        var listed = await ReadJsonAsync<List<AttachmentDto>>(appList);
        Assert.Single(listed!);

        var appDl = await appClient.GetAsync($"/api/attachments/{attachment.Id}/download");
        Assert.Equal(HttpStatusCode.OK, appDl.StatusCode);
        Assert.Contains("%PDF-1.7", await appDl.Content.ReadAsStringAsync());

        var tasks = await ReadJsonAsync<List<HumanTaskDto>>(await appClient.GetAsync("/api/tasks"));
        var task = tasks!.Single(t => t.WorkflowInstanceId == instance.Id);
        Assert.Equal(HttpStatusCode.OK, (await appClient.PostAsync($"/api/tasks/{task.Id}/claim", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await appClient.PostAsJsonAsync($"/api/tasks/{task.Id}/approve", new TaskDecisionRequest("Verified PDF"))).StatusCode);

        // Finalized request blocks attachment deletion cleanly with 409 Conflict
        Assert.Equal(HttpStatusCode.Conflict, (await emp1Client.DeleteAsync($"/api/attachments/{attachment.Id}")).StatusCode);

        // Notification outbox captured both HumanTaskAssigned & WorkflowCompleted; Employee blocked from outbox
        Assert.Equal(HttpStatusCode.Forbidden, (await emp1Client.GetAsync("/api/notifications/outbox")).StatusCode);
        var outboxResp = await adminClient.GetAsync("/api/notifications/outbox");
        Assert.Equal(HttpStatusCode.OK, outboxResp.StatusCode);
        var outbox = await ReadJsonAsync<List<NotificationOutboxDto>>(outboxResp);
        Assert.Contains(outbox!, m => m.NotificationType == NotificationType.HumanTaskAssigned && m.RecipientEmail == "app.v11@workweave.local");
        Assert.Contains(outbox!, m => m.NotificationType == NotificationType.WorkflowCompleted && m.RecipientEmail == "emp1.v11@workweave.local");

        // Trigger dispatcher via DI scope -> uses mocked IEmailSender cleanly
        using (var scope = _factory.Services.CreateScope())
        {
            var dispatcher = scope.ServiceProvider.GetRequiredService<INotificationOutboxDispatcher>();
            var sent = await dispatcher.DispatchPendingAsync();
            Assert.True(sent >= 2);
        }
        _mockEmailSender.Verify(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.AtLeast(2));

        // Advanced SLA report & CSV export
        var slaResp = await adminClient.GetAsync($"/api/analytics/sla-report?workflowDefinitionId={wf.Id}");
        Assert.Equal(HttpStatusCode.OK, slaResp.StatusCode);
        var slaReport = await ReadJsonAsync<AdvancedSlaReportDto>(slaResp);
        Assert.Equal(1, slaReport!.Summary.TotalTrackedTasks);
        Assert.Equal(100.0, slaReport.Summary.SlaCompliancePercentage);

        var csvResp = await adminClient.GetAsync($"/api/analytics/sla-report/export?workflowDefinitionId={wf.Id}");
        Assert.Equal(HttpStatusCode.OK, csvResp.StatusCode);
        Assert.Equal("text/csv", csvResp.Content.Headers.ContentType!.MediaType);
        var csv = await csvResp.Content.ReadAsStringAsync();
        Assert.Contains("V11_E2E_WF", csv);
    }

    private async Task<LoginResponse> LoginAsync(string email, string password)
    {
        var resp = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, password));
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        return (await ReadJsonAsync<LoginResponse>(resp))!;
    }

    private HttpClient CreateAuthClient(string token)
    {
        var c = _factory.CreateClient();
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return c;
    }

    private static MultipartFormDataContent BuildMultipart(string fileName, string mimeType, byte[] bytes, Guid? instanceId, string fieldKey)
    {
        var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(bytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue(mimeType);
        form.Add(fileContent, "file", fileName);
        form.Add(new StringContent(fieldKey), "fieldKey");
        if (instanceId.HasValue)
        {
            form.Add(new StringContent(instanceId.Value.ToString()), "workflowInstanceId");
        }
        return form;
    }

    private static async Task<T?> ReadJsonAsync<T>(HttpResponseMessage response)
    {
        var json = await response.Content.ReadAsStringAsync();
        return JsonSerializer.Deserialize<T>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            Converters = { new JsonStringEnumConverter() }
        });
    }

    [Fact]
    public async Task CloudProductionFlags_DisableDiagnosticsOpenApiAndEnableConfiguredCors()
    {
        var dbOptions = new DbContextOptionsBuilder<WorkWeaveDbContext>()
            .UseSqlite(_connection)
            .Options;

        using var prodFactory = new WebApplicationFactory<AuthController>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("ConnectionStrings:DefaultConnection", "DataSource=:memory:");
            builder.UseSetting("Jwt:Issuer", "WorkWeave.Cloud.API");
            builder.UseSetting("Jwt:Audience", "WorkWeave.Cloud.Client");
            builder.UseSetting("Jwt:SigningKey", "CloudTestSigningKeyAtLeast32Characters!!");
            builder.UseSetting("OpenApi:Enabled", "false");
            builder.UseSetting("Diagnostics:Enabled", "false");
            builder.UseSetting("SlaMonitor:Enabled", "false");
            builder.UseSetting("Notifications:Enabled", "false");
            builder.UseSetting("Cors:AllowedOrigins:0", "https://workweave-ui.onrender.com");
            builder.UseSetting("Attachments:Provider", "Supabase");
            builder.UseSetting("Attachments:SupabaseUrl", "https://demo.supabase.co");
            builder.UseSetting("Attachments:SupabaseServiceKey", "dummy-key");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<WorkWeaveDbContext>>();
                services.RemoveAll<WorkWeaveDbContext>();
                services.AddSingleton(dbOptions);
                services.AddScoped<WorkWeaveDbContext>(_ => new TestSqliteWorkWeaveDbContext(dbOptions));
            });
        });

        using var scope = prodFactory.Services.CreateScope();
        Assert.IsType<SupabaseFileStorageService>(scope.ServiceProvider.GetRequiredService<IFileStorageService>());

        using var client = prodFactory.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/mvc/Diagnostics")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/swagger/index.html")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/openapi/v1.json")).StatusCode);

        using var corsReq = new HttpRequestMessage(HttpMethod.Get, "/api/auth/roles");
        corsReq.Headers.TryAddWithoutValidation("Origin", "https://workweave-ui.onrender.com");
        var corsResp = await client.SendAsync(corsReq);
        Assert.True(corsResp.Headers.TryGetValues("Access-Control-Allow-Origin", out var origins));
        Assert.Contains("https://workweave-ui.onrender.com", origins);
    }

    private sealed class V11ApiFactory(
        SqliteConnection connection,
        DbContextOptions<WorkWeaveDbContext> dbOptions,
        string storageRoot,
        IEmailSender emailSender) : WebApplicationFactory<AuthController>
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
            builder.UseSetting("Notifications:Enabled", "true");
            builder.UseSetting("Notifications:SmtpHost", "mock-smtp");
            builder.UseSetting("Attachments:StorageRootPath", storageRoot);

            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<WorkWeaveDbContext>>();
                services.RemoveAll<WorkWeaveDbContext>();
                services.AddSingleton(connection);
                services.AddSingleton(dbOptions);
                services.AddScoped<WorkWeaveDbContext>(_ => new TestSqliteWorkWeaveDbContext(dbOptions));

                services.RemoveAll<IEmailSender>();
                services.AddSingleton(emailSender);
            });
        }
    }
}
