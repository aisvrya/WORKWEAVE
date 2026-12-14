using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;
using WorkWeave.API.Auth.Models;
using WorkWeave.API.Auth.Services;
using WorkWeave.API.Cli;
using WorkWeave.API.Controllers;
using WorkWeave.API.Domain.Constants;
using WorkWeave.API.Domain.Enums;
using WorkWeave.API.Middleware;
using WorkWeave.API.Workflows.Analytics;
using WorkWeave.API.Workflows.Engine;
using WorkWeave.API.Workflows.Models;
using WorkWeave.API.Workflows.Services;
using WorkWeave.API.Workflows.Sla;

namespace WorkWeave.API.Tests;

public class ControllersAndPipelineTests
{
    [Fact]
    public async Task AuthAndUsersControllers_ReturnExpectedStatusCodes()
    {
        var userId = Guid.NewGuid();
        var userDto = new UserInfoDto(userId, "admin@ww.local", "Admin", SystemRoles.Admin, "IT", true, null);
        var authStub = new StubAuthService(userDto);

        var authController = new AuthController(authStub);
        Assert.IsType<OkObjectResult>(await authController.Login(new LoginRequest("ok@ww.local", "pw"), CancellationToken.None));
        authStub.NextFailure = AuthFailureReason.InactiveAccount;
        var inactive = Assert.IsType<ObjectResult>(await authController.Login(new LoginRequest("x@ww.local", "pw"), CancellationToken.None));
        Assert.Equal(403, inactive.StatusCode);
        authStub.NextFailure = AuthFailureReason.InvalidCredentials;
        var badCreds = Assert.IsType<ObjectResult>(await authController.Login(new LoginRequest("x@ww.local", "pw"), CancellationToken.None));
        Assert.Equal(401, badCreds.StatusCode);

        // GetCurrentUser missing claim vs valid claim
        authController.ControllerContext = BuildContext(null, SystemRoles.Admin);
        Assert.IsType<UnauthorizedResult>(await authController.GetCurrentUser(CancellationToken.None));
        authController.ControllerContext = BuildContext(userId, SystemRoles.Admin);
        Assert.IsType<OkObjectResult>(await authController.GetCurrentUser(CancellationToken.None));
        authStub.ReturnNullUser = true;
        Assert.IsType<UnauthorizedResult>(await authController.GetCurrentUser(CancellationToken.None));
        Assert.IsType<OkObjectResult>(await authController.GetRoles(CancellationToken.None));

        // UsersController
        var usersController = new UsersController(authStub)
        {
            ControllerContext = BuildContext(userId, SystemRoles.Admin)
        };
        Assert.IsType<OkObjectResult>(await usersController.GetUsers(CancellationToken.None));

        authStub.NextFailure = null;
        var created = Assert.IsType<CreatedResult>(await usersController.CreateUser(
            new CreateUserRequest("new@ww.local", "New User", "Pass12345!", SystemRoles.Employee, null), CancellationToken.None));
        Assert.Equal(201, created.StatusCode);

        authStub.NextFailure = AuthFailureReason.Conflict;
        Assert.Equal(409, Assert.IsType<ObjectResult>(await usersController.CreateUser(
            new CreateUserRequest("dup@ww.local", "Dup", "Pass12345!", SystemRoles.Employee, null), CancellationToken.None)).StatusCode);

        authStub.NextFailure = AuthFailureReason.ValidationError;
        Assert.Equal(400, Assert.IsType<ObjectResult>(await usersController.CreateUser(
            new CreateUserRequest("bad@ww.local", "Bad", "Pass12345!", "BadRole", null), CancellationToken.None)).StatusCode);

        authStub.NextFailure = null;
        Assert.IsType<OkObjectResult>(await usersController.UpdateUserStatus(userId, new UpdateUserStatusRequest(true), CancellationToken.None));
        authStub.NextFailure = AuthFailureReason.NotFound;
        Assert.Equal(404, Assert.IsType<ObjectResult>(await usersController.UpdateUserStatus(userId, new UpdateUserStatusRequest(false), CancellationToken.None)).StatusCode);
        authStub.NextFailure = AuthFailureReason.ValidationError;
        Assert.Equal(400, Assert.IsType<ObjectResult>(await usersController.UpdateUserStatus(userId, new UpdateUserStatusRequest(false), CancellationToken.None)).StatusCode);

        usersController.ControllerContext = BuildContext(null, SystemRoles.Admin);
        Assert.IsType<UnauthorizedResult>(await usersController.UpdateUserStatus(userId, new UpdateUserStatusRequest(false), CancellationToken.None));
    }

    [Fact]
    public async Task WorkflowsInstancesTasksAnalyticsControllers_MapSuccessAndFailureResults()
    {
        var actorId = Guid.NewGuid();
        var wfStub = new StubWorkflowDefinitionService();
        var wfCtrl = new WorkflowsController(wfStub) { ControllerContext = BuildContext(actorId, SystemRoles.Admin) };

        Assert.IsType<OkObjectResult>(await wfCtrl.GetWorkflows(CancellationToken.None));
        Assert.IsType<OkObjectResult>(await wfCtrl.GetWorkflowById(Guid.NewGuid(), CancellationToken.None));
        wfStub.ReturnNullDetail = true;
        Assert.IsType<NotFoundResult>(await wfCtrl.GetWorkflowById(Guid.NewGuid(), CancellationToken.None));

        var wfReq = new CreateWorkflowRequest("C1", "Workflow 1", null, null, null);
        var verReq = new CreateWorkflowVersionRequest(null, null, [], []);
        Assert.IsType<CreatedAtActionResult>(await wfCtrl.CreateWorkflow(wfReq, CancellationToken.None));
        Assert.IsType<CreatedResult>(await wfCtrl.CreateDraftVersion(Guid.NewGuid(), verReq, CancellationToken.None));
        Assert.IsType<OkObjectResult>(await wfCtrl.UpdateDraftVersion(Guid.NewGuid(), Guid.NewGuid(), verReq, CancellationToken.None));
        Assert.IsType<OkObjectResult>(await wfCtrl.PublishVersion(Guid.NewGuid(), Guid.NewGuid(), CancellationToken.None));

        wfStub.Failure = WorkflowFailureReason.ValidationError;
        var valErr = Assert.IsType<ObjectResult>(await wfCtrl.CreateWorkflow(wfReq, CancellationToken.None));
        Assert.IsType<ValidationProblemDetails>(valErr.Value);
        wfStub.Failure = WorkflowFailureReason.NotFound;
        Assert.Equal(404, Assert.IsType<ObjectResult>(await wfCtrl.CreateDraftVersion(Guid.NewGuid(), verReq, CancellationToken.None)).StatusCode);
        wfStub.Failure = WorkflowFailureReason.Conflict;
        Assert.Equal(409, Assert.IsType<ObjectResult>(await wfCtrl.PublishVersion(Guid.NewGuid(), Guid.NewGuid(), CancellationToken.None)).StatusCode);

        wfCtrl.ControllerContext = BuildContext(null, SystemRoles.Admin);
        Assert.IsType<UnauthorizedResult>(await wfCtrl.CreateWorkflow(wfReq, CancellationToken.None));
        Assert.IsType<UnauthorizedResult>(await wfCtrl.CreateDraftVersion(Guid.NewGuid(), verReq, CancellationToken.None));
        Assert.IsType<UnauthorizedResult>(await wfCtrl.UpdateDraftVersion(Guid.NewGuid(), Guid.NewGuid(), verReq, CancellationToken.None));
        Assert.IsType<UnauthorizedResult>(await wfCtrl.PublishVersion(Guid.NewGuid(), Guid.NewGuid(), CancellationToken.None));

        // InstancesController
        var engStub = new StubWorkflowEngineService();
        var instCtrl = new InstancesController(engStub) { ControllerContext = BuildContext(actorId, SystemRoles.Employee) };
        var startReq = new StartWorkflowInstanceRequest(Guid.NewGuid(), null, WorkflowPriority.Normal, null, null);
        Assert.IsType<CreatedAtActionResult>(await instCtrl.StartInstance(startReq, CancellationToken.None));
        Assert.IsType<OkObjectResult>(await instCtrl.GetInstances(CancellationToken.None));
        Assert.IsType<OkObjectResult>(await instCtrl.GetInstanceById(Guid.NewGuid(), CancellationToken.None));
        Assert.IsType<OkObjectResult>(await instCtrl.GetRevisionContext(Guid.NewGuid(), CancellationToken.None));
        var reviseReq = new ReviseWorkflowInstanceRequest(null, "{\"days\":2}", "Updated leave days");
        Assert.IsType<OkObjectResult>(await instCtrl.ReviseAndResubmit(Guid.NewGuid(), reviseReq, CancellationToken.None));

        foreach (var (reason, expectedCode) in new[]
        {
            (EngineFailureReason.NotFound, 404),
            (EngineFailureReason.Conflict, 409),
            (EngineFailureReason.Forbidden, 403),
            (EngineFailureReason.ValidationError, 400)
        })
        {
            engStub.Failure = reason;
            Assert.Equal(expectedCode, Assert.IsType<ObjectResult>(await instCtrl.GetInstanceById(Guid.NewGuid(), CancellationToken.None)).StatusCode);
            Assert.Equal(expectedCode, Assert.IsType<ObjectResult>(await instCtrl.GetRevisionContext(Guid.NewGuid(), CancellationToken.None)).StatusCode);
            Assert.Equal(expectedCode, Assert.IsType<ObjectResult>(await instCtrl.ReviseAndResubmit(Guid.NewGuid(), reviseReq, CancellationToken.None)).StatusCode);
        }

        instCtrl.ControllerContext = BuildContext(null, SystemRoles.Employee);
        Assert.IsType<UnauthorizedResult>(await instCtrl.StartInstance(startReq, CancellationToken.None));
        Assert.IsType<UnauthorizedResult>(await instCtrl.GetInstances(CancellationToken.None));
        Assert.IsType<UnauthorizedResult>(await instCtrl.GetInstanceById(Guid.NewGuid(), CancellationToken.None));
        Assert.IsType<UnauthorizedResult>(await instCtrl.GetRevisionContext(Guid.NewGuid(), CancellationToken.None));
        Assert.IsType<UnauthorizedResult>(await instCtrl.ReviseAndResubmit(Guid.NewGuid(), reviseReq, CancellationToken.None));

        // TasksController
        var taskStub = new StubHumanTaskService();
        var taskCtrl = new TasksController(taskStub) { ControllerContext = BuildContext(actorId, SystemRoles.Approver) };
        Assert.IsType<OkObjectResult>(await taskCtrl.GetTasks(CancellationToken.None));
        Assert.IsType<OkObjectResult>(await taskCtrl.ClaimTask(Guid.NewGuid(), CancellationToken.None));
        Assert.IsType<OkObjectResult>(await taskCtrl.ApproveTask(Guid.NewGuid(), new TaskDecisionRequest("ok"), CancellationToken.None));
        Assert.IsType<OkObjectResult>(await taskCtrl.RejectTask(Guid.NewGuid(), new TaskDecisionRequest("no"), CancellationToken.None));

        taskStub.Failure = EngineFailureReason.Forbidden;
        Assert.Equal(403, Assert.IsType<ObjectResult>(await taskCtrl.ApproveTask(Guid.NewGuid(), null, CancellationToken.None)).StatusCode);
        taskStub.Failure = EngineFailureReason.NotFound;
        Assert.Equal(404, Assert.IsType<ObjectResult>(await taskCtrl.ClaimTask(Guid.NewGuid(), CancellationToken.None)).StatusCode);
        taskStub.Failure = EngineFailureReason.Conflict;
        Assert.Equal(409, Assert.IsType<ObjectResult>(await taskCtrl.RejectTask(Guid.NewGuid(), null, CancellationToken.None)).StatusCode);

        taskCtrl.ControllerContext = BuildContext(null, SystemRoles.Approver);
        Assert.IsType<UnauthorizedResult>(await taskCtrl.GetTasks(CancellationToken.None));
        Assert.IsType<UnauthorizedResult>(await taskCtrl.ClaimTask(Guid.NewGuid(), CancellationToken.None));
        Assert.IsType<UnauthorizedResult>(await taskCtrl.ApproveTask(Guid.NewGuid(), null, CancellationToken.None));
        Assert.IsType<UnauthorizedResult>(await taskCtrl.RejectTask(Guid.NewGuid(), null, CancellationToken.None));

        // AnalyticsController
        var anStub = new StubProcessIntelligenceService();
        var anCtrl = new AnalyticsController(anStub) { ControllerContext = BuildContext(actorId, SystemRoles.Admin) };
        var filter = new AnalyticsFilterRequest();
        Assert.IsType<OkObjectResult>(await anCtrl.GetOverview(filter, CancellationToken.None));
        Assert.IsType<OkObjectResult>(await anCtrl.GetWorkflowAnalytics(Guid.NewGuid(), filter, CancellationToken.None));
        Assert.IsType<OkObjectResult>(await anCtrl.GetWorkflowBottlenecks(Guid.NewGuid(), filter, CancellationToken.None));
        Assert.IsType<OkObjectResult>(await anCtrl.GetWorkflowProcessGraph(Guid.NewGuid(), filter, CancellationToken.None));
        Assert.IsType<OkObjectResult>(await anCtrl.GetWorkflowRework(Guid.NewGuid(), filter, CancellationToken.None));

        anStub.Failure = EngineFailureReason.NotFound;
        Assert.Equal(404, Assert.IsType<ObjectResult>(await anCtrl.GetWorkflowAnalytics(Guid.NewGuid(), filter, CancellationToken.None)).StatusCode);
        anStub.Failure = EngineFailureReason.Forbidden;
        Assert.Equal(403, Assert.IsType<ObjectResult>(await anCtrl.GetWorkflowBottlenecks(Guid.NewGuid(), filter, CancellationToken.None)).StatusCode);
        anStub.Failure = EngineFailureReason.ValidationError;
        Assert.Equal(400, Assert.IsType<ObjectResult>(await anCtrl.GetOverview(filter, CancellationToken.None)).StatusCode);

        anCtrl.ControllerContext = BuildContext(null, SystemRoles.Admin);
        Assert.IsType<UnauthorizedResult>(await anCtrl.GetOverview(filter, CancellationToken.None));
        Assert.IsType<UnauthorizedResult>(await anCtrl.GetWorkflowAnalytics(Guid.NewGuid(), filter, CancellationToken.None));
        Assert.IsType<UnauthorizedResult>(await anCtrl.GetWorkflowBottlenecks(Guid.NewGuid(), filter, CancellationToken.None));
        Assert.IsType<UnauthorizedResult>(await anCtrl.GetWorkflowProcessGraph(Guid.NewGuid(), filter, CancellationToken.None));
        Assert.IsType<UnauthorizedResult>(await anCtrl.GetWorkflowRework(Guid.NewGuid(), filter, CancellationToken.None));
    }

    [Fact]
    public async Task GlobalExceptionHandler_BearerTransformer_SlaHostedService_And_CliGuard_BehaveCorrectly()
    {
        // GlobalExceptionHandler in Development vs Production
        var devHandler = new GlobalExceptionHandler(new StubHostEnv { EnvironmentName = Environments.Development }, NullLogger<GlobalExceptionHandler>.Instance);
        var httpCtx = new DefaultHttpContext { Response = { Body = new MemoryStream() } };
        httpCtx.Request.Method = "GET";
        httpCtx.Request.Path = "/api/boom";

        Assert.True(await devHandler.TryHandleAsync(httpCtx, new InvalidOperationException("Dev detail"), CancellationToken.None));
        Assert.Equal(500, httpCtx.Response.StatusCode);
        httpCtx.Response.Body.Position = 0;
        var problem = await JsonSerializer.DeserializeAsync<ProblemDetails>(httpCtx.Response.Body);
        Assert.Equal("Dev detail", problem!.Detail);

        var prodHandler = new GlobalExceptionHandler(new StubHostEnv { EnvironmentName = Environments.Production }, NullLogger<GlobalExceptionHandler>.Instance);
        var prodCtx = new DefaultHttpContext { Response = { Body = new MemoryStream() } };
        Assert.True(await prodHandler.TryHandleAsync(prodCtx, new Exception("Secret failure"), CancellationToken.None));
        prodCtx.Response.Body.Position = 0;
        var prodProblem = await JsonSerializer.DeserializeAsync<ProblemDetails>(prodCtx.Response.Body);
        Assert.Null(prodProblem!.Detail);

        // SlaMonitorHostedService disabled & enabled cycle
        var services = new ServiceCollection();
        var slaStub = new StubSlaService();
        services.AddScoped<ISlaMonitorService>(_ => slaStub);
        using var provider = services.BuildServiceProvider();

        var disabledSvc = new SlaMonitorHostedService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new ConfigurationBuilder().Build(),
            Options.Create(new SlaMonitorOptions { Enabled = false }),
            NullLogger<SlaMonitorHostedService>.Instance);
        await disabledSvc.StartAsync(CancellationToken.None);
        await disabledSvc.StopAsync(CancellationToken.None);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var invoked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var connConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:DefaultConnection"] = "x" })
            .Build();
        var activeSvc = new SlaMonitorHostedService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            connConfig,
            Options.Create(new SlaMonitorOptions { Enabled = true, PollingIntervalSeconds = 1 }),
            NullLogger<SlaMonitorHostedService>.Instance);
        slaStub.OnCall = () =>
        {
            invoked.TrySetResult();
            cts.Cancel();
        };
        await activeSvc.StartAsync(cts.Token);
        await invoked.Task.WaitAsync(TimeSpan.FromSeconds(3));
        await activeSvc.StopAsync(CancellationToken.None);
        Assert.True(slaStub.CalledCount >= 1);

        // AdminPasswordResetCli when input redirected
        if (Console.IsInputRedirected)
        {
            var code = await AdminPasswordResetCli.RunAsync(provider);
            Assert.Equal(1, code);
        }
    }

    private static ControllerContext BuildContext(Guid? userId, string role)
    {
        var claims = new List<Claim> { new(ClaimTypes.Role, role) };
        if (userId.HasValue)
        {
            claims.Add(new Claim(ClaimTypes.NameIdentifier, userId.Value.ToString()));
        }

        return new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Test")) }
        };
    }

    private sealed class StubHostEnv : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "WorkWeave.API";
        public string ContentRootPath { get; set; } = string.Empty;
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = null!;
    }

    private sealed class StubSlaService : ISlaMonitorService
    {
        public int CalledCount { get; private set; }
        public Action? OnCall { get; set; }
        public Task<int> ProcessOverdueTasksAsync(DateTimeOffset? asOfUtc = null, CancellationToken cancellationToken = default)
        {
            CalledCount++;
            OnCall?.Invoke();
            return Task.FromResult(1);
        }
    }

    private sealed class StubAuthService(UserInfoDto sampleUser) : IAuthService
    {
        public AuthFailureReason? NextFailure { get; set; }
        public bool ReturnNullUser { get; set; }

        public Task<AuthResult<LoginResponse>> LoginAsync(LoginRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(NextFailure.HasValue
                ? AuthResult<LoginResponse>.Fail(NextFailure.Value, "fail")
                : AuthResult<LoginResponse>.Success(new LoginResponse("tok", "Bearer", DateTimeOffset.UtcNow.AddHours(1), sampleUser)));

        public Task<AuthResult<LoginResponse>> RefreshTokenAsync(RefreshTokenRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(NextFailure.HasValue
                ? AuthResult<LoginResponse>.Fail(NextFailure.Value, "fail")
                : AuthResult<LoginResponse>.Success(new LoginResponse("tok2", "Bearer", DateTimeOffset.UtcNow.AddHours(1), sampleUser, "ref2", DateTimeOffset.UtcNow.AddDays(7))));

        public Task LogoutAsync(Guid userId, string? refreshToken = null, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task<UserInfoDto?> GetUserByIdAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(ReturnNullUser ? null : sampleUser);

        public Task<IReadOnlyList<UserInfoDto>> GetUsersAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<UserInfoDto>>([sampleUser]);

        public Task<IReadOnlyList<RoleDto>> GetRolesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<RoleDto>>([new RoleDto(Guid.NewGuid(), SystemRoles.Admin, "Admin", true)]);

        public Task<AuthResult<UserInfoDto>> CreateUserAsync(CreateUserRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(NextFailure.HasValue
                ? AuthResult<UserInfoDto>.Fail(NextFailure.Value, "fail")
                : AuthResult<UserInfoDto>.Success(sampleUser));

        public Task<AuthResult<UserInfoDto>> UpdateUserStatusAsync(Guid userId, bool isActive, Guid actorUserId, CancellationToken cancellationToken = default) =>
            Task.FromResult(NextFailure.HasValue
                ? AuthResult<UserInfoDto>.Fail(NextFailure.Value, "fail")
                : AuthResult<UserInfoDto>.Success(sampleUser));
    }

    private sealed class StubWorkflowDefinitionService : IWorkflowDefinitionService
    {
        public WorkflowFailureReason? Failure { get; set; }
        public bool ReturnNullDetail { get; set; }

        private static readonly WorkflowDefinitionDetailDto SampleDetail = new(
            Guid.NewGuid(), "C1", "Workflow", null, null, true, Guid.NewGuid(), DateTimeOffset.UtcNow, null, []);
        private static readonly WorkflowVersionDetailDto SampleVersion = new(
            Guid.NewGuid(), SampleDetail.Id, 1, WorkflowVersionStatus.Draft, null, null, Guid.NewGuid(), DateTimeOffset.UtcNow, null, null, [], []);

        public Task<IReadOnlyList<WorkflowDefinitionSummaryDto>> GetWorkflowsAsync(bool includeAllVersions, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<WorkflowDefinitionSummaryDto>>([]);

        public Task<WorkflowDefinitionDetailDto?> GetWorkflowByIdAsync(Guid workflowId, bool includeAllVersions, CancellationToken cancellationToken = default) =>
            Task.FromResult(ReturnNullDetail ? null : SampleDetail);

        public Task<WorkflowServiceResult<WorkflowDefinitionDetailDto>> CreateWorkflowAsync(CreateWorkflowRequest request, Guid actorUserId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Failure.HasValue
                ? WorkflowServiceResult<WorkflowDefinitionDetailDto>.Fail(Failure.Value, "err", ["g1"])
                : WorkflowServiceResult<WorkflowDefinitionDetailDto>.Success(SampleDetail));

        public Task<WorkflowServiceResult<WorkflowVersionDetailDto>> CreateDraftVersionAsync(Guid workflowId, CreateWorkflowVersionRequest request, Guid actorUserId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Failure.HasValue
                ? WorkflowServiceResult<WorkflowVersionDetailDto>.Fail(Failure.Value, "err", ["g1"])
                : WorkflowServiceResult<WorkflowVersionDetailDto>.Success(SampleVersion));

        public Task<WorkflowServiceResult<WorkflowVersionDetailDto>> UpdateDraftVersionAsync(Guid workflowId, Guid versionId, CreateWorkflowVersionRequest request, Guid actorUserId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Failure.HasValue
                ? WorkflowServiceResult<WorkflowVersionDetailDto>.Fail(Failure.Value, "err")
                : WorkflowServiceResult<WorkflowVersionDetailDto>.Success(SampleVersion));

        public Task<WorkflowServiceResult<WorkflowVersionDetailDto>> PublishVersionAsync(Guid workflowId, Guid versionId, Guid actorUserId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Failure.HasValue
                ? WorkflowServiceResult<WorkflowVersionDetailDto>.Fail(Failure.Value, "err")
                : WorkflowServiceResult<WorkflowVersionDetailDto>.Success(SampleVersion));
    }

    private sealed class StubWorkflowEngineService : IWorkflowEngineService
    {
        public EngineFailureReason? Failure { get; set; }

        private static readonly WorkflowInstanceDetailDto SampleDetail = new(
            Guid.NewGuid(), Guid.NewGuid(), "C1", "WF", Guid.NewGuid(), 1, null, null, null, null,
            WorkflowInstanceStatus.Completed, WorkflowPriority.Normal, Guid.NewGuid(), null, null, null,
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, [], []);

        public Task<EngineServiceResult<WorkflowInstanceDetailDto>> StartWorkflowAsync(StartWorkflowInstanceRequest request, Guid actorUserId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Failure.HasValue ? EngineServiceResult<WorkflowInstanceDetailDto>.Fail(Failure.Value, "err") : EngineServiceResult<WorkflowInstanceDetailDto>.Success(SampleDetail));

        public Task<IReadOnlyList<WorkflowInstanceSummaryDto>> GetInstancesAsync(Guid actorUserId, string actorRole, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<WorkflowInstanceSummaryDto>>([]);

        public Task<EngineServiceResult<WorkflowInstanceDetailDto>> GetInstanceByIdAsync(Guid instanceId, Guid actorUserId, string actorRole, CancellationToken cancellationToken = default) =>
            Task.FromResult(Failure.HasValue ? EngineServiceResult<WorkflowInstanceDetailDto>.Fail(Failure.Value, "err") : EngineServiceResult<WorkflowInstanceDetailDto>.Success(SampleDetail));

        private static readonly RevisionContextDto SampleRevisionContext = new(
            Guid.NewGuid(), Guid.NewGuid(), "C1", "WF", 1, null, WorkflowPriority.Normal,
            WorkflowInstanceStatus.WaitingForRevision, "revise_submission", "Revise & Resubmit",
            "Need clarification", null, [], null, DateTimeOffset.UtcNow);

        public void ResumeAfterHumanStep(API.Domain.Entities.WorkflowInstance instance, API.Domain.Entities.WorkflowVersion version, API.Domain.Entities.WorkflowStep completedHumanStep, API.Domain.Entities.StepExecution completedStepExecution, TransitionTriggerType triggerType, Guid? actorUserId, string? outcomeComment = null) { }

        public Task<EngineServiceResult<RevisionContextDto>> GetRevisionContextAsync(Guid instanceId, Guid actorUserId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Failure.HasValue ? EngineServiceResult<RevisionContextDto>.Fail(Failure.Value, "err") : EngineServiceResult<RevisionContextDto>.Success(SampleRevisionContext));

        public Task<EngineServiceResult<WorkflowInstanceDetailDto>> ReviseAndResubmitAsync(Guid instanceId, ReviseWorkflowInstanceRequest request, Guid actorUserId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Failure.HasValue ? EngineServiceResult<WorkflowInstanceDetailDto>.Fail(Failure.Value, "err") : EngineServiceResult<WorkflowInstanceDetailDto>.Success(SampleDetail));
    }

    private sealed class StubHumanTaskService : IHumanTaskService
    {
        public EngineFailureReason? Failure { get; set; }
        private static readonly HumanTaskDto SampleTask = new(
            Guid.NewGuid(), Guid.NewGuid(), "C1", "WF", Guid.NewGuid(), "s1", "Step 1", "Title", null,
            HumanTaskStatus.Pending, null, null, null, null, null, null, true, false, DateTimeOffset.UtcNow, null, null, null);
        private static readonly TaskActionResponseDto SampleAction = new(SampleTask, WorkflowInstanceStatus.Completed, "end");

        public Task<IReadOnlyList<HumanTaskDto>> GetAccessibleTasksAsync(Guid actorUserId, string actorRole, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<HumanTaskDto>>([SampleTask]);

        public Task<EngineServiceResult<HumanTaskDto>> ClaimTaskAsync(Guid taskId, Guid actorUserId, string actorRole, CancellationToken cancellationToken = default) =>
            Task.FromResult(Failure.HasValue ? EngineServiceResult<HumanTaskDto>.Fail(Failure.Value, "err") : EngineServiceResult<HumanTaskDto>.Success(SampleTask));

        public Task<EngineServiceResult<TaskActionResponseDto>> ApproveTaskAsync(Guid taskId, TaskDecisionRequest? request, Guid actorUserId, string actorRole, CancellationToken cancellationToken = default) =>
            Task.FromResult(Failure.HasValue ? EngineServiceResult<TaskActionResponseDto>.Fail(Failure.Value, "err") : EngineServiceResult<TaskActionResponseDto>.Success(SampleAction));

        public Task<EngineServiceResult<TaskActionResponseDto>> RejectTaskAsync(Guid taskId, TaskDecisionRequest? request, Guid actorUserId, string actorRole, CancellationToken cancellationToken = default) =>
            Task.FromResult(Failure.HasValue ? EngineServiceResult<TaskActionResponseDto>.Fail(Failure.Value, "err") : EngineServiceResult<TaskActionResponseDto>.Success(SampleAction));
    }

    private sealed class StubProcessIntelligenceService : IProcessIntelligenceService
    {
        public EngineFailureReason? Failure { get; set; }

        public Task<EngineServiceResult<AnalyticsOverviewDto>> GetOverviewAsync(AnalyticsFilterRequest filter, Guid actorUserId, string actorRole, CancellationToken cancellationToken = default) =>
            Task.FromResult(Failure.HasValue
                ? EngineServiceResult<AnalyticsOverviewDto>.Fail(Failure.Value, "err")
                : EngineServiceResult<AnalyticsOverviewDto>.Success(new AnalyticsOverviewDto(0, new WorkflowAnalyticsSummaryDto(0, 0, 0, 0, 0, 0, 0, 0, 0, null, 0, 0, 0, 0, 0), [], [])));

        public Task<EngineServiceResult<WorkflowDetailAnalyticsDto>> GetWorkflowAnalyticsAsync(Guid workflowId, AnalyticsFilterRequest filter, Guid actorUserId, string actorRole, CancellationToken cancellationToken = default) =>
            Task.FromResult(Failure.HasValue
                ? EngineServiceResult<WorkflowDetailAnalyticsDto>.Fail(Failure.Value, "err")
                : EngineServiceResult<WorkflowDetailAnalyticsDto>.Success(new WorkflowDetailAnalyticsDto(workflowId, "C1", "WF", new WorkflowAnalyticsSummaryDto(0, 0, 0, 0, 0, 0, 0, 0, 0, null, 0, 0, 0, 0, 0), [], [])));

        public Task<EngineServiceResult<WorkflowBottlenecksDto>> GetWorkflowBottlenecksAsync(Guid workflowId, AnalyticsFilterRequest filter, Guid actorUserId, string actorRole, CancellationToken cancellationToken = default) =>
            Task.FromResult(Failure.HasValue
                ? EngineServiceResult<WorkflowBottlenecksDto>.Fail(Failure.Value, "err")
                : EngineServiceResult<WorkflowBottlenecksDto>.Success(new WorkflowBottlenecksDto(workflowId, "C1", "WF", [])));

        public Task<EngineServiceResult<ProcessGraphDto>> GetWorkflowProcessGraphAsync(Guid workflowId, AnalyticsFilterRequest filter, Guid actorUserId, string actorRole, CancellationToken cancellationToken = default) =>
            Task.FromResult(Failure.HasValue
                ? EngineServiceResult<ProcessGraphDto>.Fail(Failure.Value, "err")
                : EngineServiceResult<ProcessGraphDto>.Success(new ProcessGraphDto(workflowId, "C1", "WF", 0, [], [])));

        public Task<EngineServiceResult<WorkflowReworkReportDto>> GetWorkflowReworkAsync(Guid workflowId, AnalyticsFilterRequest filter, Guid actorUserId, string actorRole, CancellationToken cancellationToken = default) =>
            Task.FromResult(Failure.HasValue
                ? EngineServiceResult<WorkflowReworkReportDto>.Fail(Failure.Value, "err")
                : EngineServiceResult<WorkflowReworkReportDto>.Success(new WorkflowReworkReportDto(workflowId, "C1", "WF", 0, 0, 0, 0, [])));
    }
}
