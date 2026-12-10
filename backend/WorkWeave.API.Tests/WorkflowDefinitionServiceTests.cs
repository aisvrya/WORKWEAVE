using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using WorkWeave.API.Domain.Constants;
using WorkWeave.API.Domain.Entities;
using WorkWeave.API.Domain.Enums;
using WorkWeave.API.Workflows.Models;
using WorkWeave.API.Workflows.Services;
using WorkWeave.API.Workflows.Validation;

namespace WorkWeave.API.Tests;

public class WorkflowDefinitionServiceTests
{
    [Fact]
    public async Task CreatePublishUpdateAndQueryWorkflow_CoversLifecycleAndGuards()
    {
        await using var db = await SqliteTestDatabase.CreateAsync();
        var adminRole = await db.DbContext.Roles.FirstAsync(r => r.Name == SystemRoles.Admin);
        var approverRole = await db.DbContext.Roles.FirstAsync(r => r.Name == SystemRoles.Approver);

        var adminUser = new User
        {
            Id = Guid.NewGuid(),
            RoleId = adminRole.Id,
            Email = "admin@workweave.local",
            FullName = "Admin User",
            PasswordHash = "hash",
            IsActive = true,
            CreatedAtUtc = DateTimeOffset.UtcNow
        };
        db.DbContext.Users.Add(adminUser);
        await db.DbContext.SaveChangesAsync();

        var service = new WorkflowDefinitionService(
            db.DbContext,
            new WorkflowGraphValidator(),
            NullLogger<WorkflowDefinitionService>.Instance);

        var v1Request = BuildValidVersionRequest(approverRole.Id, "Initial v1");

        // 1. Create workflow with initial draft v1
        var createResult = await service.CreateWorkflowAsync(
            new CreateWorkflowRequest("EXP-01", "Expense Request", "Employee expenses", "Finance", v1Request),
            adminUser.Id);

        Assert.True(createResult.Succeeded);
        Assert.NotNull(createResult.Data);
        var workflowId = createResult.Data!.Id;
        var v1Id = createResult.Data.Versions[0].Id;
        Assert.Equal(WorkflowVersionStatus.Draft, createResult.Data.Versions[0].Status);

        // 2. Duplicate code conflict
        var duplicateResult = await service.CreateWorkflowAsync(
            new CreateWorkflowRequest("exp-01", "Duplicate", null, null, null),
            adminUser.Id);
        Assert.False(duplicateResult.Succeeded);
        Assert.Equal(WorkflowFailureReason.Conflict, duplicateResult.FailureReason);

        // 3. Invalid initial graph validation failure
        var invalidGraphReq = new CreateWorkflowVersionRequest(
            "Invalid",
            30,
            [new CreateWorkflowStepRequest("only_one", "Only", null, WorkflowStepType.AutomatedTask, 1, null, null, false, false, null, 0, 0)],
            []);
        var invalidCreate = await service.CreateWorkflowAsync(
            new CreateWorkflowRequest("BAD-01", "Bad Graph", null, null, invalidGraphReq),
            adminUser.Id);
        Assert.False(invalidCreate.Succeeded);
        Assert.Equal(WorkflowFailureReason.ValidationError, invalidCreate.FailureReason);

        // 4. Non-admin visibility before publishing returns empty/null
        Assert.Empty(await service.GetWorkflowsAsync(includeAllVersions: false));
        Assert.Null(await service.GetWorkflowByIdAsync(workflowId, includeAllVersions: false));
        Assert.Single(await service.GetWorkflowsAsync(includeAllVersions: true));

        // 5. Update draft v1
        var updatedV1Req = BuildValidVersionRequest(approverRole.Id, "Updated v1");
        var updateResult = await service.UpdateDraftVersionAsync(workflowId, v1Id, updatedV1Req, adminUser.Id);
        Assert.True(updateResult.Succeeded);
        Assert.Equal("Updated v1", updateResult.Data!.ChangeNotes);

        // 6. Publish v1
        var publishResult = await service.PublishVersionAsync(workflowId, v1Id, adminUser.Id);
        Assert.True(publishResult.Succeeded);
        Assert.Equal(WorkflowVersionStatus.Published, publishResult.Data!.Status);

        // 7. Non-admin now sees published workflow & only published version
        var employeeList = await service.GetWorkflowsAsync(includeAllVersions: false);
        Assert.Single(employeeList);
        Assert.Equal(1, employeeList[0].PublishedVersionNumber);

        var employeeDetail = await service.GetWorkflowByIdAsync(workflowId, includeAllVersions: false);
        Assert.NotNull(employeeDetail);
        Assert.Single(employeeDetail!.Versions);

        // 8. Cannot modify or re-publish published version
        var modifyPublished = await service.UpdateDraftVersionAsync(workflowId, v1Id, updatedV1Req, adminUser.Id);
        Assert.False(modifyPublished.Succeeded);
        Assert.Equal(WorkflowFailureReason.Conflict, modifyPublished.FailureReason);

        var republish = await service.PublishVersionAsync(workflowId, v1Id, adminUser.Id);
        Assert.False(republish.Succeeded);
        Assert.Equal(WorkflowFailureReason.Conflict, republish.FailureReason);

        // 9. Create Draft v2 & publish -> archives v1 automatically
        var createV2 = await service.CreateDraftVersionAsync(workflowId, BuildValidVersionRequest(approverRole.Id, "Draft v2"), adminUser.Id);
        Assert.True(createV2.Succeeded);
        Assert.Equal(2, createV2.Data!.VersionNumber);

        var publishV2 = await service.PublishVersionAsync(workflowId, createV2.Data.Id, adminUser.Id);
        Assert.True(publishV2.Succeeded);

        var adminDetailAfterV2 = await service.GetWorkflowByIdAsync(workflowId, includeAllVersions: true);
        Assert.NotNull(adminDetailAfterV2);
        Assert.Equal(2, adminDetailAfterV2!.Versions.Count);
        var archivedV1 = adminDetailAfterV2.Versions.First(v => v.Id == v1Id);
        Assert.Equal(WorkflowVersionStatus.Archived, archivedV1.Status);
        Assert.NotNull(archivedV1.ArchivedAtUtc);

        // 10. NotFound & invalid draft error branches
        Assert.Null(await service.GetWorkflowByIdAsync(Guid.NewGuid(), includeAllVersions: true));

        var draftMissingWf = await service.CreateDraftVersionAsync(Guid.NewGuid(), v1Request, adminUser.Id);
        Assert.Equal(WorkflowFailureReason.NotFound, draftMissingWf.FailureReason);

        var draftBadGraph = await service.CreateDraftVersionAsync(workflowId, invalidGraphReq, adminUser.Id);
        Assert.Equal(WorkflowFailureReason.ValidationError, draftBadGraph.FailureReason);

        var updateMissing = await service.UpdateDraftVersionAsync(workflowId, Guid.NewGuid(), v1Request, adminUser.Id);
        Assert.Equal(WorkflowFailureReason.NotFound, updateMissing.FailureReason);

        var publishMissing = await service.PublishVersionAsync(workflowId, Guid.NewGuid(), adminUser.Id);
        Assert.Equal(WorkflowFailureReason.NotFound, publishMissing.FailureReason);

        var createV3 = await service.CreateDraftVersionAsync(workflowId, v1Request, adminUser.Id);
        var updateBadV3 = await service.UpdateDraftVersionAsync(workflowId, createV3.Data!.Id, invalidGraphReq, adminUser.Id);
        Assert.Equal(WorkflowFailureReason.ValidationError, updateBadV3.FailureReason);
    }

    private static CreateWorkflowVersionRequest BuildValidVersionRequest(Guid approverRoleId, string notes) =>
        new(
            notes,
            60,
            [
                new CreateWorkflowStepRequest("start", "Start", "Entry", WorkflowStepType.Start, 1, null, null, false, false, null, 0, 0),
                new CreateWorkflowStepRequest("approve", "Manager Approval", "Approve step", WorkflowStepType.HumanApproval, 2, approverRoleId, 30, true, true, "{\"level\":1}", 200, 0),
                new CreateWorkflowStepRequest("end_ok", "Done", null, WorkflowStepType.End, 3, null, null, false, false, null, 400, 0),
                new CreateWorkflowStepRequest("end_rej", "Rejected", null, WorkflowStepType.End, 4, null, null, false, false, null, 400, 120)
            ],
            [
                new CreateWorkflowTransitionRequest("start", "approve", "Submit", TransitionTriggerType.Sequential, null, 1, true),
                new CreateWorkflowTransitionRequest("approve", "end_ok", "Approve", TransitionTriggerType.OnApproved, null, 1, false),
                new CreateWorkflowTransitionRequest("approve", "end_rej", "Reject", TransitionTriggerType.OnRejected, null, 2, false)
            ]);
}
