using System.Net;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using WorkWeave.API.Cli;
using WorkWeave.API.Domain.Constants;
using WorkWeave.API.Domain.Entities;
using WorkWeave.API.Domain.Enums;
using WorkWeave.API.Workflows.Ai;
using WorkWeave.API.Workflows.Analytics;
using WorkWeave.API.Workflows.Validation;

namespace WorkWeave.API.Tests;

public class Stage1CoverageBoostTests
{
    [Fact]
    public void FormPayloadValidator_ValidatesAllFieldTypesAndEdgeCases()
    {
        var fields = new List<GeneratedFormFieldDto>
        {
            new("amount", "Amount", "number", new(Required: true, Min: 10, Max: 500)),
            new("urgent", "Urgent", "boolean", new(Required: true)),
            new("startDate", "Start Date", "date", new(Required: true)),
            new("tier", "Tier", "select", new(Required: true), Options: ["Gold", "Silver"]),
            new("code", "Code", "string", new(Required: true, MinLength: 4, MaxLength: 10, Pattern: "^[A-Z]{2}-[0-9]+$")),
            new("meta.dept", "Department", "string", new(Required: false, Pattern: "[invalid-regex("))
        };

        Assert.NotEmpty(FormPayloadValidator.ValidatePayloadAgainstFormFields("{bad-json", fields));
        Assert.NotEmpty(FormPayloadValidator.ValidatePayloadAgainstFormFields("[1,2]", fields));
        Assert.Equal(5, FormPayloadValidator.ValidatePayloadAgainstFormFields("{}", fields).Count);

        const string invalidValuesJson = """
            {
              "amount": "not-a-number",
              "urgent": "maybe",
              "startDate": "99-99-9999",
              "tier": "Bronze",
              "code": "x"
            }
            """;
        var valueErrors = FormPayloadValidator.ValidatePayloadAgainstFormFields(invalidValuesJson, fields);
        Assert.Equal(6, valueErrors.Count);

        const string boundaryErrorsJson = """
            {
              "amount": 5,
              "urgent": "true",
              "startDate": "2026-12-20",
              "tier": "Gold",
              "code": "TOOLONGPREFIX-123"
            }
            """;
        var boundaryErrors = FormPayloadValidator.ValidatePayloadAgainstFormFields(boundaryErrorsJson, fields);
        Assert.Contains(boundaryErrors, e => e.Contains("at least 10"));
        Assert.Contains(boundaryErrors, e => e.Contains("must not exceed 10 characters"));

        const string maxExceededJson = """
            {
              "amount": 900,
              "urgent": true,
              "startDate": "2026-12-20",
              "tier": "Silver",
              "code": "BAD",
              "meta": { "dept": "Finance" }
            }
            """;
        var maxErrors = FormPayloadValidator.ValidatePayloadAgainstFormFields(maxExceededJson, fields);
        Assert.Contains(maxErrors, e => e.Contains("must not exceed 500"));
        Assert.Contains(maxErrors, e => e.Contains("at least 4 characters"));

        const string validJson = """
            {
              "amount": "250",
              "urgent": false,
              "startDate": "2026-12-20",
              "tier": "Gold",
              "code": "HR-42",
              "meta": { "dept": "Finance" }
            }
            """;
        Assert.Empty(FormPayloadValidator.ValidatePayloadAgainstFormFields(validJson, fields));

        var changed = FormPayloadValidator.ComputeChangedFieldNames(
            """{"amount":100,"meta":{"dept":"HR"}}""",
            """{"amount":250,"meta":{"dept":"Finance"},"extra":true}""");
        Assert.Equal(["amount", "extra", "meta.dept"], changed);
    }

    [Fact]
    public async Task GeminiProvider_HandlesFailureModesWithoutExposingSecretKey()
    {
        const string apiKey = "AIzaTestNeverLeakThisSecretKey999";

        var unconfiguredProvider = new GeminiAiWorkflowProvider(
            new SimpleFactory(() => new HttpClient()),
            Options.Create(new WeaveAiOptions { ApiKey = "" }),
            NullLogger<GeminiAiWorkflowProvider>.Instance);

        await Assert.ThrowsAsync<AiProviderException>(() =>
            unconfiguredProvider.GenerateWorkflowSpecAsync(
                new AiWorkflowGenerationContext("Leave request workflow", null, null, null, [])));

        var emptyBodyProvider = CreateGeminiProvider(apiKey, (_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("   ") }));
        await Assert.ThrowsAsync<AiProviderException>(() =>
            emptyBodyProvider.GenerateWorkflowSpecAsync(
                new AiWorkflowGenerationContext("Leave request workflow", null, null, null, [])));

        var badJsonProvider = CreateGeminiProvider(apiKey, (_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{bad") }));
        await Assert.ThrowsAsync<AiProviderException>(() =>
            badJsonProvider.GenerateWorkflowSpecAsync(
                new AiWorkflowGenerationContext("Leave request workflow", null, null, null, [])));

        var timeoutProvider = CreateGeminiProvider(apiKey, (_, _) =>
            throw new OperationCanceledException("timeout"));
        var timeoutEx = await Assert.ThrowsAsync<AiProviderException>(() =>
            timeoutProvider.GenerateWorkflowSpecAsync(
                new AiWorkflowGenerationContext("Leave request workflow", null, null, null, [])));
        Assert.Equal(AiProviderFailureReason.Unavailable, timeoutEx.Reason);
        Assert.DoesNotContain(apiKey, timeoutEx.Message);

        var transportProvider = CreateGeminiProvider(apiKey, (_, _) =>
            throw new HttpRequestException("dns failed"));
        var netEx = await Assert.ThrowsAsync<AiProviderException>(() =>
            transportProvider.GenerateWorkflowSpecAsync(
                new AiWorkflowGenerationContext("Leave request workflow", null, null, null, [])));
        Assert.Equal(AiProviderFailureReason.Unavailable, netEx.Reason);
        Assert.DoesNotContain(apiKey, netEx.Message);

        // Verify thought=true part is skipped in favor of non-thought JSON part
        const string thoughtPayload = """
            {
              "candidates": [{
                "content": {
                  "parts": [
                    { "thought": true, "text": "thinking notes..." },
                    { "thought": false, "text": "{\"code\":\"THOUGHT_OK\",\"name\":\"Thought Test\",\"steps\":[{\"stepKey\":\"start\",\"name\":\"Start\",\"stepType\":\"Start\",\"sequenceOrder\":1},{\"stepKey\":\"done\",\"name\":\"Done\",\"stepType\":\"End\",\"sequenceOrder\":2}],\"transitions\":[{\"fromStepKey\":\"start\",\"toStepKey\":\"done\",\"triggerType\":\"Sequential\",\"priority\":1,\"isDefault\":true}],\"formFields\":[]}" }
                  ]
                }
              }]
            }
            """;
        var thoughtProvider = CreateGeminiProvider(apiKey, (_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(thoughtPayload) }));
        var parsed = await thoughtProvider.GenerateWorkflowSpecAsync(
            new AiWorkflowGenerationContext("Leave request workflow", null, null, null, []));
        Assert.Equal("THOUGHT_OK", parsed.Code);
    }

    [Fact]
    public async Task EfProcessIntelligenceStore_QueriesAccessControlDfgAndSequencesCleanly()
    {
        await using var db = await SqliteTestDatabase.CreateAsync(seedRoles: true);
        var store = new EfProcessIntelligenceStore(db.DbContext);

        var adminRole = db.DbContext.Roles.First(r => r.Name == SystemRoles.Admin);
        var empRole = db.DbContext.Roles.First(r => r.Name == SystemRoles.Employee);
        var adminUser = new User { RoleId = adminRole.Id, Role = adminRole, Email = "a@b.local", FullName = "Admin", PasswordHash = "hash" };
        var empUser = new User { RoleId = empRole.Id, Role = empRole, Email = "e@b.local", FullName = "Emp", PasswordHash = "hash" };

        var def = new WorkflowDefinition { Code = "WF1", Name = "WF1", CreatedByUserId = adminUser.Id, IsActive = true };
        var ver = new WorkflowVersion { WorkflowDefinitionId = def.Id, VersionNumber = 1, Status = WorkflowVersionStatus.Published, CreatedByUserId = adminUser.Id };
        var s1 = new WorkflowStep { WorkflowVersionId = ver.Id, StepKey = "start", Name = "Start", StepType = WorkflowStepType.Start, SequenceOrder = 1 };
        var s2 = new WorkflowStep { WorkflowVersionId = ver.Id, StepKey = "done", Name = "Done", StepType = WorkflowStepType.End, SequenceOrder = 2 };
        var tr = new WorkflowTransition { WorkflowVersionId = ver.Id, FromStepId = s1.Id, ToStepId = s2.Id, TriggerType = TransitionTriggerType.Sequential, Priority = 1, IsDefault = true };

        var started = DateTimeOffset.UtcNow.AddMinutes(-5);
        var inst = new WorkflowInstance
        {
            WorkflowDefinitionId = def.Id,
            WorkflowVersionId = ver.Id,
            StartedByUserId = empUser.Id,
            Status = WorkflowInstanceStatus.Completed,
            StartedAtUtc = started,
            CompletedAtUtc = started.AddMinutes(2)
        };
        var exec1 = new StepExecution
        {
            WorkflowInstanceId = inst.Id,
            WorkflowStepId = s1.Id,
            TakenTransitionId = tr.Id,
            Status = StepExecutionStatus.Completed,
            AttemptNumber = 1,
            StartedAtUtc = started,
            CompletedAtUtc = started.AddSeconds(10),
            DurationMs = 10000
        };
        var exec2 = new StepExecution
        {
            WorkflowInstanceId = inst.Id,
            WorkflowStepId = s2.Id,
            Status = StepExecutionStatus.Completed,
            AttemptNumber = 2,
            StartedAtUtc = started.AddSeconds(10),
            CompletedAtUtc = started.AddMinutes(2),
            DurationMs = 110000
        };

        db.DbContext.AddRange(adminUser, empUser, def, ver, s1, s2, tr, inst, exec1, exec2);
        await db.DbContext.SaveChangesAsync();

        var accessInfo = await store.GetWorkflowAccessInfoAsync(def.Id);
        Assert.NotNull(accessInfo);
        Assert.True(accessInfo!.HasPublishedVersion);

        Assert.Equal(1, await store.GetAccessibleWorkflowCountAsync(empUser.Id, SystemRoles.Employee, empRole.Id));
        Assert.True(await store.HasAnyAccessibleInstancesForWorkflowAsync(def.Id, empUser.Id, SystemRoles.Employee, empRole.Id));
        Assert.False(await store.HasAnyAccessibleInstancesForWorkflowAsync(def.Id, adminUser.Id, SystemRoles.Employee, empRole.Id));

        var filter = new AnalyticsFilterRequest
        {
            WorkflowDefinitionId = def.Id,
            FromUtc = started.AddMinutes(-1),
            ToUtc = started.AddMinutes(10),
            Status = WorkflowInstanceStatus.Completed
        };

        var edges = await store.GetDfgEdgesAsync(filter, adminUser.Id, SystemRoles.Admin, adminRole.Id);
        Assert.Single(edges);
        Assert.Equal("start", edges[0].SourceStepKey);
        Assert.Equal("done", edges[0].TargetStepKey);

        var sequences = await store.GetBoundedStepSequencesForPathsAsync(filter, empUser.Id, SystemRoles.Employee, empRole.Id, 10);
        Assert.Equal(2, sequences.Count);
    }

    [Fact]
    public async Task AdminPasswordResetCli_ExitsWithNonZeroWhenRedirectedOrUnconfigured()
    {
        var services = new ServiceCollection()
            .AddSingleton<IConfiguration>(new ConfigurationBuilder().Build())
            .BuildServiceProvider();

        var exitCode = await AdminPasswordResetCli.RunAsync(services);
        Assert.Equal(1, exitCode);
    }

    private static GeminiAiWorkflowProvider CreateGeminiProvider(
        string apiKey,
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder)
    {
        return new GeminiAiWorkflowProvider(
            new SimpleFactory(() => new HttpClient(new LambdaHandler(responder))),
            Options.Create(new WeaveAiOptions
            {
                Provider = WeaveAiProviders.Gemini,
                ApiKey = apiKey,
                Endpoint = "https://mock.gemini.local",
                Model = "gemini-3.5-flash-lite"
            }),
            NullLogger<GeminiAiWorkflowProvider>.Instance);
    }

    private sealed class SimpleFactory(Func<HttpClient> creator) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => creator();
    }

    private sealed class LambdaHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            responder(request, cancellationToken);
    }
}
