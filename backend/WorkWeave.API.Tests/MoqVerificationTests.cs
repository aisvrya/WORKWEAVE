using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using WorkWeave.API.Domain.Entities;
using WorkWeave.API.Domain.Enums;
using WorkWeave.API.Workflows.Ai;
using WorkWeave.API.Workflows.Engine;
using WorkWeave.API.Workflows.Models;

namespace WorkWeave.API.Tests;

public class MoqVerificationTests
{
    [Fact]
    public async Task StartWorkflowAsync_WithMoqStore_VerifiesCallbacksAndTransitions()
    {
        var mockStore = new Mock<IWorkflowExecutionStore>();
        var mockTransitionResolver = new Mock<ITransitionResolver>();

        var defId = Guid.NewGuid();
        var verId = Guid.NewGuid();
        var startId = Guid.NewGuid();
        var endId = Guid.NewGuid();
        var actorId = Guid.NewGuid();

        var transition = new WorkflowTransition
        {
            Id = Guid.NewGuid(),
            FromStepId = startId,
            ToStepId = endId,
            TriggerType = TransitionTriggerType.Sequential,
            Priority = 1,
            IsDefault = true
        };

        var version = new WorkflowVersion
        {
            Id = verId,
            WorkflowDefinitionId = defId,
            VersionNumber = 1,
            Status = WorkflowVersionStatus.Published,
            DefaultSlaMinutes = 60,
            Steps =
            [
                new WorkflowStep { Id = startId, StepKey = "start", Name = "Start", StepType = WorkflowStepType.Start, SequenceOrder = 1 },
                new WorkflowStep { Id = endId, StepKey = "done", Name = "Done", StepType = WorkflowStepType.End, SequenceOrder = 2 }
            ],
            Transitions = [transition]
        };

        var definition = new WorkflowDefinition
        {
            Id = defId,
            Code = "MOQ_TEST",
            Name = "Moq Workflow",
            IsActive = true,
            Versions = [version]
        };

        var addedSteps = new List<StepExecution>();
        var loggedEvents = new List<WorkflowEventType>();

        mockStore.Setup(s => s.GetActiveWorkflowWithPublishedVersionAsync(defId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(definition);

        mockStore.Setup(s => s.ExecuteInTransactionAsync(It.IsAny<Func<CancellationToken, Task>>(), It.IsAny<CancellationToken>()))
            .Returns((Func<CancellationToken, Task> op, CancellationToken ct) => op(ct));

        mockStore.Setup(s => s.AddStepExecution(It.IsAny<StepExecution>()))
            .Callback<StepExecution>(step => addedSteps.Add(step));

        mockStore.Setup(s => s.AddEventLog(It.IsAny<WorkflowEventLog>()))
            .Callback<WorkflowEventLog>(evt => loggedEvents.Add(evt.EventType));

        mockStore.Setup(s => s.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        mockTransitionResolver.Setup(r => r.ResolveNextTransition(
                It.IsAny<IEnumerable<WorkflowTransition>>(),
                It.IsAny<string?>(),
                It.IsAny<string?>()))
            .Returns(transition);

        var service = new WorkflowEngineService(
            mockStore.Object,
            mockTransitionResolver.Object,
            Options.Create(new WorkflowEngineOptions { MaxStepsPerExecution = 20 }),
            NullLogger<WorkflowEngineService>.Instance);

        var result = await service.StartWorkflowAsync(
            new StartWorkflowInstanceRequest(defId, null, WorkflowPriority.Normal, null),
            actorId);

        Assert.True(result.Succeeded);
        Assert.Equal(WorkflowInstanceStatus.Completed, result.Data!.Status);
        Assert.Equal(2, addedSteps.Count);
        Assert.Contains(WorkflowEventType.InstanceCompleted, loggedEvents);

        mockStore.Verify(s => s.AddInstance(It.Is<WorkflowInstance>(i => i.WorkflowDefinitionId == defId && i.StartedByUserId == actorId)), Times.Once);
        mockStore.Verify(s => s.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.AtLeastOnce);
        mockTransitionResolver.Verify(
            r => r.ResolveNextTransition(It.IsAny<IEnumerable<WorkflowTransition>>(), It.IsAny<string?>(), It.IsAny<string?>()),
            Times.Once);
    }

    [Fact]
    public async Task GeminiProvider_WithMoqHttpClientFactory_SendsHeaderKeyAndParsesResult()
    {
        var capturedHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var handler = new DelegateHttpMessageHandler((req, _) =>
        {
            foreach (var h in req.Headers)
            {
                capturedHeaders[h.Key] = string.Join(",", h.Value);
            }

            const string payload = """
                {
                  "candidates": [{
                    "content": {
                      "parts": [{
                        "text": "{\"code\":\"MOQ_AI\",\"name\":\"Moq AI\",\"steps\":[{\"stepKey\":\"start\",\"name\":\"Start\",\"stepType\":\"Start\",\"sequenceOrder\":1},{\"stepKey\":\"done\",\"name\":\"Done\",\"stepType\":\"End\",\"sequenceOrder\":2}],\"transitions\":[{\"fromStepKey\":\"start\",\"toStepKey\":\"done\",\"triggerType\":\"Sequential\",\"priority\":1,\"isDefault\":true}],\"formFields\":[]}"
                      }]
                    }
                  }]
                }
                """;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(payload)
            });
        });

        var mockFactory = new Mock<IHttpClientFactory>();
        mockFactory.Setup(f => f.CreateClient(nameof(GeminiAiWorkflowProvider)))
            .Returns(new HttpClient(handler));

        var provider = new GeminiAiWorkflowProvider(
            mockFactory.Object,
            Options.Create(new WeaveAiOptions
            {
                Provider = WeaveAiProviders.Gemini,
                ApiKey = "secret-test-key",
                Model = "models/gemini-3.5-flash-lite",
                TimeoutSeconds = 15
            }),
            NullLogger<GeminiAiWorkflowProvider>.Instance);

        var spec = await provider.GenerateWorkflowSpecAsync(
            new AiWorkflowGenerationContext("Simple onboarding flow", "MOQ_AI", "HR", 60, []));

        Assert.Equal("MOQ_AI", spec.Code);
        Assert.Equal("secret-test-key", capturedHeaders["x-goog-api-key"]);
        mockFactory.Verify(f => f.CreateClient(nameof(GeminiAiWorkflowProvider)), Times.Once);
    }

    private sealed class DelegateHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            handler(request, cancellationToken);
    }
}
