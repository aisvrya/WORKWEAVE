using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using WorkWeave.API.Auth.Models;
using WorkWeave.API.Controllers;
using WorkWeave.API.Data;
using WorkWeave.API.Domain.Constants;
using WorkWeave.API.Domain.Entities;
using WorkWeave.API.Domain.Enums;
using WorkWeave.API.Workflows.Engine;
using WorkWeave.API.Workflows.Models;
using WorkWeave.API.Workflows.Sla;

namespace WorkWeave.API.Tests;

public class ConcurrencyHardeningTests : IAsyncLifetime
{
    private string _dbPath = null!;
    private string _connectionString = null!;
    private ConcurrentApiFactory _factory = null!;
    private HttpClient _adminClient = null!;
    private HttpClient _empClient = null!;
    private HttpClient _appClient = null!;
    private Guid _workflowId;

    public async Task InitializeAsync()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"workweave_conc_{Guid.NewGuid():N}.db");
        _connectionString = $"Data Source={_dbPath};Pooling=False;Default Timeout=10";

        var options = new DbContextOptionsBuilder<WorkWeaveDbContext>()
            .UseSqlite(_connectionString)
            .Options;

        await using (var setupCtx = new TestSqliteWorkWeaveDbContext(options))
        {
            await setupCtx.Database.EnsureCreatedAsync();
            await setupCtx.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL; PRAGMA busy_timeout=5000;");
        }

        _factory = new ConcurrentApiFactory(_connectionString);
        _adminClient = _factory.CreateClient();
        _empClient = _factory.CreateClient();
        _appClient = _factory.CreateClient();

        // Seed roles & users via Auth/HTTP
        var adminLogin = await _adminClient.PostAsJsonAsync("/api/auth/login", new LoginRequest("admin@workweave.local", "ConcAdmin!Pass123"));
        Assert.Equal(HttpStatusCode.OK, adminLogin.StatusCode);
        var adminAuth = await ReadJsonAsync<LoginResponse>(adminLogin);
        _adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth!.AccessToken);

        await _adminClient.PostAsJsonAsync("/api/users", new CreateUserRequest("emp.conc@workweave.local", "Conc Emp", "EmpPass!123", SystemRoles.Employee, "QA"));
        await _adminClient.PostAsJsonAsync("/api/users", new CreateUserRequest("app.conc@workweave.local", "Conc App", "AppPass!123", SystemRoles.Approver, "QA"));

        var empAuth = await ReadJsonAsync<LoginResponse>(
            await _empClient.PostAsJsonAsync("/api/auth/login", new LoginRequest("emp.conc@workweave.local", "EmpPass!123")));
        _empClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", empAuth!.AccessToken);

        var appAuth = await ReadJsonAsync<LoginResponse>(
            await _appClient.PostAsJsonAsync("/api/auth/login", new LoginRequest("app.conc@workweave.local", "AppPass!123")));
        _appClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", appAuth!.AccessToken);

        var roles = await ReadJsonAsync<List<RoleDto>>(await _adminClient.GetAsync("/api/auth/roles"));
        var approverRoleId = roles!.First(r => r.Name == SystemRoles.Approver).Id;

        var wfResp = await _adminClient.PostAsJsonAsync("/api/workflows", new CreateWorkflowRequest(
            "CONC-REV-WF",
            "Concurrency Revision Workflow",
            null,
            "QA",
            new CreateWorkflowVersionRequest(
                "v1",
                60,
                [
                    new CreateWorkflowStepRequest("start", "Start", null, WorkflowStepType.Start, 1, null, null, false, false, null, 0, 0),
                    new CreateWorkflowStepRequest("review", "Review", null, WorkflowStepType.HumanApproval, 2, approverRoleId, 1, true, true, null, 100, 0),
                    new CreateWorkflowStepRequest("revise", "Revise", null, WorkflowStepType.EmployeeRevision, 3, null, null, false, false, null, 100, 120),
                    new CreateWorkflowStepRequest("done", "Done", null, WorkflowStepType.End, 4, null, null, false, false, null, 200, 0)
                ],
                [
                    new CreateWorkflowTransitionRequest("start", "review", null, TransitionTriggerType.Sequential, null, 1, true),
                    new CreateWorkflowTransitionRequest("review", "done", null, TransitionTriggerType.OnApproved, null, 1, false),
                    new CreateWorkflowTransitionRequest("review", "revise", null, TransitionTriggerType.OnRejected, null, 2, false),
                    new CreateWorkflowTransitionRequest("revise", "review", null, TransitionTriggerType.Sequential, null, 1, true)
                ])));
        Assert.Equal(HttpStatusCode.Created, wfResp.StatusCode);
        var wf = await ReadJsonAsync<WorkflowDefinitionDetailDto>(wfResp);
        _workflowId = wf!.Id;
        Assert.Equal(HttpStatusCode.OK, (await _adminClient.PostAsync($"/api/workflows/{_workflowId}/versions/{wf.Versions[0].Id}/publish", null)).StatusCode);
    }

    public async Task DisposeAsync()
    {
        _adminClient.Dispose();
        _empClient.Dispose();
        _appClient.Dispose();
        await _factory.DisposeAsync();
        TryDeleteFile(_dbPath);
        TryDeleteFile(_dbPath + "-wal");
        TryDeleteFile(_dbPath + "-shm");
    }

    [Fact]
    public void ConcurrencyConflictClassifier_MatchesOnlyConcurrencyAndStepOrTaskUniqueIndexRaces()
    {
        Assert.True(ConcurrencyConflictClassifier.IsWorkflowConcurrencyConflict(new DbUpdateConcurrencyException("RowVersion mismatch")));

        var genericDbEx = new DbUpdateException("Update failed", new InvalidOperationException("Some FK or truncation failure"));
        Assert.False(ConcurrencyConflictClassifier.IsWorkflowConcurrencyConflict(genericDbEx));

        var userUniqueEx = new DbUpdateException("Update failed", new SqliteException("UNIQUE constraint failed: Users.Email", 19));
        Assert.False(ConcurrencyConflictClassifier.IsWorkflowConcurrencyConflict(userUniqueEx));

        var stepUniqueEx = new DbUpdateException("Update failed", new SqliteException("UNIQUE constraint failed: StepExecutions.WorkflowInstanceId, StepExecutions.WorkflowStepId, StepExecutions.AttemptNumber", 19));
        Assert.True(ConcurrencyConflictClassifier.IsWorkflowConcurrencyConflict(stepUniqueEx));

        var taskUniqueEx = new DbUpdateException("Update failed", new SqliteException("UNIQUE constraint failed: HumanTasks.StepExecutionId", 19));
        Assert.True(ConcurrencyConflictClassifier.IsWorkflowConcurrencyConflict(taskUniqueEx));
    }

    [Fact]
    public async Task ParallelClaimAndApprove_ExactlyOneSucceedsAndLosersReturnConflictWithout500()
    {
        var inst = await StartInstanceAsync("CONC-APPROVE");
        var task = await FindPendingTaskForInstanceAsync(inst.Id);

        // 5 parallel claim attempts
        var claimTasks = Enumerable.Range(0, 5)
            .Select(_ => _appClient.PostAsync($"/api/tasks/{task.Id}/claim", null));
        var claimResponses = await Task.WhenAll(claimTasks);
        var claimCodes = claimResponses.Select(r => r.StatusCode).ToList();

        Assert.Equal(1, claimCodes.Count(c => c == HttpStatusCode.OK));
        Assert.Equal(4, claimCodes.Count(c => c == HttpStatusCode.Conflict));
        Assert.DoesNotContain(claimCodes, c => c == HttpStatusCode.InternalServerError);

        // 5 parallel approve attempts
        var approveTasks = Enumerable.Range(0, 5)
            .Select(i => _appClient.PostAsJsonAsync($"/api/tasks/{task.Id}/approve", new TaskDecisionRequest($"Parallel approve {i}")));
        var approveResponses = await Task.WhenAll(approveTasks);
        var approveCodes = approveResponses.Select(r => r.StatusCode).ToList();

        Assert.Equal(1, approveCodes.Count(c => c == HttpStatusCode.OK));
        Assert.Equal(4, approveCodes.Count(c => c == HttpStatusCode.Conflict));
        Assert.DoesNotContain(approveCodes, c => c == HttpStatusCode.InternalServerError);

        var detail = await ReadJsonAsync<WorkflowInstanceDetailDto>(await _adminClient.GetAsync($"/api/instances/{inst.Id}"));
        Assert.Equal(WorkflowInstanceStatus.Completed, detail!.Status);
        Assert.Single(detail.EventLogs, e => e.EventType == WorkflowEventType.TaskClaimed);
        Assert.Single(detail.EventLogs, e => e.EventType == WorkflowEventType.TaskApproved);
        Assert.Single(detail.EventLogs, e => e.EventType == WorkflowEventType.InstanceCompleted);
    }

    [Fact]
    public async Task ParallelRejectAndRevise_ExactlyOneSucceedsAndLosersReturnConflictWithout500()
    {
        var inst = await StartInstanceAsync("CONC-REVISE");
        var task = await FindPendingTaskForInstanceAsync(inst.Id);
        Assert.Equal(HttpStatusCode.OK, (await _appClient.PostAsync($"/api/tasks/{task.Id}/claim", null)).StatusCode);

        // 5 parallel reject attempts
        var rejectTasks = Enumerable.Range(0, 5)
            .Select(i => _appClient.PostAsJsonAsync($"/api/tasks/{task.Id}/reject", new TaskDecisionRequest($"Parallel reject {i}")));
        var rejectResponses = await Task.WhenAll(rejectTasks);
        var rejectCodes = rejectResponses.Select(r => r.StatusCode).ToList();

        Assert.Equal(1, rejectCodes.Count(c => c == HttpStatusCode.OK));
        Assert.Equal(4, rejectCodes.Count(c => c == HttpStatusCode.Conflict));
        Assert.DoesNotContain(rejectCodes, c => c == HttpStatusCode.InternalServerError);

        // 5 parallel revise attempts
        var reviseTasks = Enumerable.Range(0, 5)
            .Select(i => _empClient.PostAsJsonAsync($"/api/instances/{inst.Id}/revise", new ReviseWorkflowInstanceRequest(
                InputPayloadJson: $"{{\"attempt\":{i}}}",
                RevisionComment: $"Parallel revise {i}")));
        var reviseResponses = await Task.WhenAll(reviseTasks);
        var reviseCodes = reviseResponses.Select(r => r.StatusCode).ToList();

        Assert.Equal(1, reviseCodes.Count(c => c == HttpStatusCode.OK));
        Assert.Equal(4, reviseCodes.Count(c => c == HttpStatusCode.Conflict));
        Assert.DoesNotContain(reviseCodes, c => c == HttpStatusCode.InternalServerError);

        var detail = await ReadJsonAsync<WorkflowInstanceDetailDto>(await _adminClient.GetAsync($"/api/instances/{inst.Id}"));
        Assert.Equal(WorkflowInstanceStatus.WaitingForApproval, detail!.Status);
        Assert.Equal(2, detail.StepExecutions.Count(s => s.StepKey == "review"));
        Assert.Single(detail.EventLogs, e => e.EventType == WorkflowEventType.RevisionSubmitted);
        Assert.Single(detail.EventLogs, e => e.EventType == WorkflowEventType.WorkflowResumed);
    }

    [Fact]
    public async Task SlaMonitorAndHumanApprove_ConcurrentRowVersionRace_HandledCleanlyWithout500OrDuplicates()
    {
        var inst = await StartInstanceAsync("CONC-SLA-RACE");
        var task = await FindPendingTaskForInstanceAsync(inst.Id);
        Assert.Equal(HttpStatusCode.OK, (await _appClient.PostAsync($"/api/tasks/{task.Id}/claim", null)).StatusCode);

        var roles = await ReadJsonAsync<List<RoleDto>>(await _adminClient.GetAsync("/api/auth/roles"));
        var approverUser = (await ReadJsonAsync<List<UserInfoDto>>(await _adminClient.GetAsync("/api/users")))!
            .First(u => u.Email == "app.conc@workweave.local");

        var dbOptions = new DbContextOptionsBuilder<WorkWeaveDbContext>()
            .UseSqlite(_connectionString)
            .Options;

        // Simulate SLA monitor and Approver holding concurrent snapshots of the same task before commit:
        await using var ctxA = new TestSqliteWorkWeaveDbContext(dbOptions);
        await using var ctxB = new TestSqliteWorkWeaveDbContext(dbOptions);

        // ctxA simulates Approver approving first and committing
        var storeA = new EfWorkflowExecutionStore(ctxA);
        var engineOpts = Options.Create(new WorkflowEngineOptions { MaxStepsPerExecution = 50 });
        var resolver = new TransitionResolver(new ConditionEvaluator());
        var engineA = new WorkflowEngineService(storeA, resolver, engineOpts, NullLogger<WorkflowEngineService>.Instance);
        var taskSvcA = new HumanTaskService(storeA, engineA, NullLogger<HumanTaskService>.Instance);

        var approveOutcome = await taskSvcA.ApproveTaskAsync(task.Id, new TaskDecisionRequest("Approve wins"), approverUser.Id, SystemRoles.Approver);
        Assert.True(approveOutcome.Succeeded);

        // ctxB attempts stale concurrency update using an already-loaded tracked task (forced RowVersion conflict)
        var staleTask = await ctxB.HumanTasks.FirstAsync(t => t.Id == task.Id);
        // Simulate SLA having loaded the pre-approval RowVersion before ctxA committed:
        ctxB.Entry(staleTask).Property(t => t.RowVersion).OriginalValue = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 };
        staleTask.Status = HumanTaskStatus.Expired;
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => ctxB.SaveChangesAsync());

        // Also confirm SlaMonitorService classifies concurrency exceptions as cleanly skipped (false/0 processed)
        var conflictSlaService = new SlaMonitorService(
            new ThrowingOnCommitExecutionStore(task.Id, storeA),
            resolver,
            engineA,
            NullLogger<SlaMonitorService>.Instance);
        var slaProcessed = await conflictSlaService.ProcessOverdueTasksAsync(DateTimeOffset.UtcNow.AddHours(1));
        Assert.Equal(0, slaProcessed);
    }

    private async Task<WorkflowInstanceDetailDto> StartInstanceAsync(string corr)
    {
        var resp = await _empClient.PostAsJsonAsync("/api/instances", new StartWorkflowInstanceRequest(
            _workflowId,
            CorrelationKey: corr,
            InputPayloadJson: "{}"));
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        return (await ReadJsonAsync<WorkflowInstanceDetailDto>(resp))!;
    }

    private async Task<HumanTaskDto> FindPendingTaskForInstanceAsync(Guid instanceId)
    {
        var tasks = await ReadJsonAsync<List<HumanTaskDto>>(await _appClient.GetAsync("/api/tasks"));
        return tasks!.First(t => t.WorkflowInstanceId == instanceId && t.Status == HumanTaskStatus.Pending);
    }

    private static async Task<T?> ReadJsonAsync<T>(HttpResponseMessage response)
    {
        var json = await response.Content.ReadAsStringAsync();
        return JsonSerializer.Deserialize<T>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            Converters = { new JsonStringEnumConverter() }
        });
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch { /* ignore cleanup errors */ }
    }

    private sealed class ConcurrentApiFactory(string connectionString) : WebApplicationFactory<AuthController>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("ConnectionStrings:DefaultConnection", connectionString);
            builder.UseSetting("Jwt:Issuer", "WorkWeave.API");
            builder.UseSetting("Jwt:Audience", "WorkWeave.Client");
            builder.UseSetting("Jwt:SigningKey", "ConcurrencyTestSigningKeyAtLeast32Bytes!");
            builder.UseSetting("Jwt:AccessTokenExpirationMinutes", "60");
            builder.UseSetting("SeedAdmin:Email", "admin@workweave.local");
            builder.UseSetting("SeedAdmin:Password", "ConcAdmin!Pass123");
            builder.UseSetting("SeedAdmin:FullName", "Conc Admin");
            builder.UseSetting("SlaMonitor:Enabled", "false");

            builder.ConfigureServices(services =>
            {
                var sqliteOptions = new DbContextOptionsBuilder<WorkWeaveDbContext>()
                    .UseSqlite(connectionString)
                    .Options;
                services.RemoveAll<DbContextOptions<WorkWeaveDbContext>>();
                services.RemoveAll<WorkWeaveDbContext>();
                services.AddSingleton(sqliteOptions);
                services.AddScoped<WorkWeaveDbContext>(_ => new TestSqliteWorkWeaveDbContext(sqliteOptions));
            });
        }
    }

    private sealed class ThrowingOnCommitExecutionStore(Guid taskId, IWorkflowExecutionStore inner) : IWorkflowExecutionStore
    {
        public Task<IReadOnlyList<Guid>> GetOverdueTaskIdsAsync(DateTimeOffset asOfUtc, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Guid>>([taskId]);

        public Task ExecuteInTransactionAsync(Func<CancellationToken, Task> action, CancellationToken cancellationToken = default) =>
            throw new DbUpdateConcurrencyException("Simulated SLA vs Approve RowVersion race");

        public Task<WorkflowDefinition?> GetActiveWorkflowWithPublishedVersionAsync(Guid workflowDefinitionId, CancellationToken cancellationToken = default) => inner.GetActiveWorkflowWithPublishedVersionAsync(workflowDefinitionId, cancellationToken);
        public Task<Guid?> GetUserRoleIdAsync(Guid userId, CancellationToken cancellationToken = default) => inner.GetUserRoleIdAsync(userId, cancellationToken);
        public void AddInstance(WorkflowInstance instance) => inner.AddInstance(instance);
        public void AddStepExecution(StepExecution stepExecution) => inner.AddStepExecution(stepExecution);
        public void AddHumanTask(HumanTask humanTask) => inner.AddHumanTask(humanTask);
        public void AddEventLog(WorkflowEventLog eventLog) => inner.AddEventLog(eventLog);
        public Task SaveChangesAsync(CancellationToken cancellationToken = default) => inner.SaveChangesAsync(cancellationToken);
        public Task<IReadOnlyList<WorkflowInstanceSummaryDto>> GetAccessibleInstancesAsync(Guid actorUserId, string actorRole, Guid? actorRoleId, CancellationToken cancellationToken = default) => inner.GetAccessibleInstancesAsync(actorUserId, actorRole, actorRoleId, cancellationToken);
        public Task<InstanceAccessRecord?> GetInstanceWithDetailsAsync(Guid instanceId, CancellationToken cancellationToken = default) => inner.GetInstanceWithDetailsAsync(instanceId, cancellationToken);
        public Task<IReadOnlyList<HumanTaskDto>> GetAccessibleTasksAsync(Guid actorUserId, string actorRole, Guid? actorRoleId, CancellationToken cancellationToken = default) => inner.GetAccessibleTasksAsync(actorUserId, actorRole, actorRoleId, cancellationToken);
        public Task<HumanTask?> GetTrackedHumanTaskForActionAsync(Guid id, CancellationToken cancellationToken = default) => inner.GetTrackedHumanTaskForActionAsync(id, cancellationToken);
        public Task<WorkflowInstance?> GetInstanceForRevisionReadAsync(Guid instanceId, CancellationToken cancellationToken = default) => inner.GetInstanceForRevisionReadAsync(instanceId, cancellationToken);
        public Task<WorkflowInstance?> GetTrackedInstanceForRevisionAsync(Guid instanceId, CancellationToken cancellationToken = default) => inner.GetTrackedInstanceForRevisionAsync(instanceId, cancellationToken);
    }
}
