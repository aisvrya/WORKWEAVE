using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using WorkWeave.API.Domain.Constants;
using WorkWeave.API.Domain.Entities;
using WorkWeave.API.Domain.Enums;
using WorkWeave.API.Workflows.Analytics;
using WorkWeave.API.Workflows.Engine;

namespace WorkWeave.API.Tests;

public class SlaReportingTests
{
    [Fact]
    public async Task SlaReportingService_ComputesMetricsTrendsApproverStatsFiltersAndSafeCsv()
    {
        await using var testDb = await SqliteTestDatabase.CreateAsync();
        var empRole = await testDb.DbContext.Roles.FirstAsync(r => r.Name == SystemRoles.Employee);
        var appRole = await testDb.DbContext.Roles.FirstAsync(r => r.Name == SystemRoles.Approver);

        var emp1 = new User { Id = Guid.NewGuid(), RoleId = empRole.Id, Email = "emp1.sla@w.local", FullName = "Emp One", PasswordHash = "H", IsActive = true, CreatedAtUtc = DateTimeOffset.UtcNow };
        var emp2 = new User { Id = Guid.NewGuid(), RoleId = empRole.Id, Email = "emp2.sla@w.local", FullName = "Emp Two", PasswordHash = "H", IsActive = true, CreatedAtUtc = DateTimeOffset.UtcNow };
        var app1 = new User { Id = Guid.NewGuid(), RoleId = appRole.Id, Email = "app1.sla@w.local", FullName = "=ApproverOne", PasswordHash = "H", IsActive = true, CreatedAtUtc = DateTimeOffset.UtcNow };
        testDb.DbContext.Users.AddRange(emp1, emp2, app1);

        var now = new DateTimeOffset(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

        var defId = Guid.NewGuid();
        var verId = Guid.NewGuid();
        var approveStepId = Guid.NewGuid();
        var revStepId = Guid.NewGuid();

        testDb.DbContext.WorkflowDefinitions.Add(new WorkflowDefinition { Id = defId, Code = "SLA_WF", Name = "SLA Governance", CreatedByUserId = emp1.Id, IsActive = true, CreatedAtUtc = now.AddDays(-5) });
        testDb.DbContext.WorkflowVersions.Add(new WorkflowVersion
        {
            Id = verId,
            WorkflowDefinitionId = defId,
            VersionNumber = 1,
            Status = WorkflowVersionStatus.Published,
            CreatedByUserId = emp1.Id,
            CreatedAtUtc = now.AddDays(-5),
            Steps =
            [
                new WorkflowStep { Id = approveStepId, WorkflowVersionId = verId, StepKey = "mgr", Name = "Manager", StepType = WorkflowStepType.HumanApproval, SequenceOrder = 1, AssignedRoleId = appRole.Id, SlaMinutes = 60 },
                new WorkflowStep { Id = revStepId, WorkflowVersionId = verId, StepKey = "rev", Name = "Revise", StepType = WorkflowStepType.EmployeeRevision, SequenceOrder = 2 }
            ]
        });

        // 1. Instance with revision: Attempt 1 rejected within SLA, Attempt 2 completed within SLA -> 2 distinct finalized within-SLA tasks (no revision double counting)
        var inst1 = new WorkflowInstance { Id = Guid.NewGuid(), WorkflowDefinitionId = defId, WorkflowVersionId = verId, Status = WorkflowInstanceStatus.Completed, StartedByUserId = emp1.Id, CreatedAtUtc = now.AddHours(-10), LastUpdatedAtUtc = now };
        var se1a = new StepExecution { Id = Guid.NewGuid(), WorkflowInstanceId = inst1.Id, WorkflowStepId = approveStepId, AttemptNumber = 1, Status = StepExecutionStatus.Rejected, IsSlaBreached = false, StartedAtUtc = now.AddHours(-10), CompletedAtUtc = now.AddHours(-9) };
        var se1rev = new StepExecution { Id = Guid.NewGuid(), WorkflowInstanceId = inst1.Id, WorkflowStepId = revStepId, AttemptNumber = 1, Status = StepExecutionStatus.Completed, StartedAtUtc = now.AddHours(-9), CompletedAtUtc = now.AddHours(-8) };
        var se1b = new StepExecution { Id = Guid.NewGuid(), WorkflowInstanceId = inst1.Id, WorkflowStepId = approveStepId, AttemptNumber = 2, Status = StepExecutionStatus.Approved, IsSlaBreached = false, StartedAtUtc = now.AddHours(-8), CompletedAtUtc = now.AddHours(-7) };

        var taskWithin1 = new HumanTask { Id = Guid.NewGuid(), WorkflowInstanceId = inst1.Id, StepExecutionId = se1a.Id, Title = "=FormulaTask", Status = HumanTaskStatus.Rejected, AssignedRoleId = appRole.Id, AssignedToUserId = app1.Id, CompletedByUserId = app1.Id, CreatedAtUtc = now.AddHours(-10), DueAtUtc = now.AddHours(-8), CompletedAtUtc = now.AddHours(-9) };
        var taskWithin2 = new HumanTask { Id = Guid.NewGuid(), WorkflowInstanceId = inst1.Id, StepExecutionId = se1b.Id, Title = "Attempt 2 Approval", Status = HumanTaskStatus.Approved, AssignedRoleId = appRole.Id, AssignedToUserId = app1.Id, CompletedByUserId = app1.Id, CreatedAtUtc = now.AddHours(-8), DueAtUtc = now.AddHours(-6), CompletedAtUtc = now.AddHours(-7) };

        // 2. Breached & expired timeout task (emp1) -> 60 minutes overdue
        var inst2 = new WorkflowInstance { Id = Guid.NewGuid(), WorkflowDefinitionId = defId, WorkflowVersionId = verId, Status = WorkflowInstanceStatus.Rejected, StartedByUserId = emp1.Id, CreatedAtUtc = now.AddHours(-5), LastUpdatedAtUtc = now };
        var se2 = new StepExecution { Id = Guid.NewGuid(), WorkflowInstanceId = inst2.Id, WorkflowStepId = approveStepId, AttemptNumber = 1, Status = StepExecutionStatus.TimedOut, IsSlaBreached = true, StartedAtUtc = now.AddHours(-5), CompletedAtUtc = now.AddHours(-3) };
        var taskBreached = new HumanTask { Id = Guid.NewGuid(), WorkflowInstanceId = inst2.Id, StepExecutionId = se2.Id, Title = "Expired Task", Status = HumanTaskStatus.Expired, AssignedRoleId = appRole.Id, CreatedAtUtc = now.AddHours(-5), DueAtUtc = now.AddHours(-4), CompletedAtUtc = now.AddHours(-3) };

        // 3. Currently overdue open task (emp1) -> 30 minutes overdue
        var inst3 = new WorkflowInstance { Id = Guid.NewGuid(), WorkflowDefinitionId = defId, WorkflowVersionId = verId, Status = WorkflowInstanceStatus.WaitingForApproval, StartedByUserId = emp1.Id, CreatedAtUtc = now.AddHours(-2), LastUpdatedAtUtc = now };
        var se3 = new StepExecution { Id = Guid.NewGuid(), WorkflowInstanceId = inst3.Id, WorkflowStepId = approveStepId, AttemptNumber = 1, Status = StepExecutionStatus.WaitingForHuman, IsSlaBreached = false, StartedAtUtc = now.AddHours(-2) };
        var taskOverdue = new HumanTask { Id = Guid.NewGuid(), WorkflowInstanceId = inst3.Id, StepExecutionId = se3.Id, Title = "Overdue Open", Status = HumanTaskStatus.Claimed, AssignedRoleId = appRole.Id, AssignedToUserId = app1.Id, CreatedAtUtc = now.AddHours(-2), DueAtUtc = now.AddMinutes(-30) };

        // 4. At-risk open task due in 20 minutes (emp2)
        var inst4 = new WorkflowInstance { Id = Guid.NewGuid(), WorkflowDefinitionId = defId, WorkflowVersionId = verId, Status = WorkflowInstanceStatus.WaitingForApproval, StartedByUserId = emp2.Id, CreatedAtUtc = now.AddMinutes(-40), LastUpdatedAtUtc = now };
        var se4 = new StepExecution { Id = Guid.NewGuid(), WorkflowInstanceId = inst4.Id, WorkflowStepId = approveStepId, AttemptNumber = 1, Status = StepExecutionStatus.WaitingForHuman, IsSlaBreached = false, StartedAtUtc = now.AddMinutes(-40) };
        var taskAtRisk = new HumanTask { Id = Guid.NewGuid(), WorkflowInstanceId = inst4.Id, StepExecutionId = se4.Id, Title = "At-Risk Open", Status = HumanTaskStatus.Pending, AssignedRoleId = appRole.Id, CreatedAtUtc = now.AddMinutes(-40), DueAtUtc = now.AddMinutes(20) };

        testDb.DbContext.WorkflowInstances.AddRange(inst1, inst2, inst3, inst4);
        testDb.DbContext.StepExecutions.AddRange(se1a, se1rev, se1b, se2, se3, se4);
        testDb.DbContext.HumanTasks.AddRange(taskWithin1, taskWithin2, taskBreached, taskOverdue, taskAtRisk);
        await testDb.DbContext.SaveChangesAsync();

        var svc = new SlaReportingService(testDb.DbContext, Options.Create(new AnalyticsOptions { UpcomingSlaWarningMinutes = 60 }));

        // Admin report across all 5 tracked tasks
        var adminResult = await svc.GetSlaReportAsync(new SlaReportFilterRequest(), app1.Id, SystemRoles.Admin, now);
        Assert.True(adminResult.Succeeded);
        var rep = adminResult.Data!;
        Assert.Equal(5, rep.Summary.TotalTrackedTasks);
        Assert.Equal(3, rep.Summary.FinalizedTrackedTasks); // taskWithin1, taskWithin2, taskBreached
        Assert.Equal(2, rep.Summary.CompletedWithinSlaCount);
        Assert.Equal(2, rep.Summary.BreachedTasksCount); // taskBreached + taskOverdue
        Assert.Equal(1, rep.Summary.CurrentlyOverdueCount);
        Assert.Equal(1, rep.Summary.AtRiskTasksCount);
        Assert.Equal(66.67, rep.Summary.SlaCompliancePercentage);
        // Average overdue: (60m + 30m) / 2 = 45m = 2,700,000 ms
        Assert.Equal(2_700_000, rep.Summary.AverageOverdueDurationMs);
        Assert.Single(rep.WorkflowPerformance);
        Assert.Equal(2, rep.ApproverPerformance.Count); // app1 + Unassigned
        Assert.Equal("Overdue", rep.TaskDetails[0].SlaState);
        Assert.Equal("AtRisk", rep.TaskDetails[1].SlaState);

        // CSV formula injection protection check
        var csv = svc.GenerateCsv(rep);
        Assert.Contains("\"'=ApproverOne\"", csv);
        Assert.Contains("\"'=FormulaTask\"", csv);
        Assert.DoesNotContain("\"=FormulaTask\"", csv);

        // Employee isolation: emp2 sees only their 1 At-Risk task
        var emp2Result = await svc.GetSlaReportAsync(new SlaReportFilterRequest(), emp2.Id, SystemRoles.Employee, now);
        Assert.True(emp2Result.Succeeded);
        Assert.Equal(1, emp2Result.Data!.Summary.TotalTrackedTasks);
        Assert.Equal(0, emp2Result.Data.Summary.FinalizedTrackedTasks);
        Assert.Equal(0.0, emp2Result.Data.Summary.SlaCompliancePercentage);

        // Approver filter & Status filter
        var filtered = await svc.GetSlaReportAsync(
            new SlaReportFilterRequest(ApproverUserId: app1.Id, TaskStatus: HumanTaskStatus.Claimed),
            app1.Id,
            SystemRoles.Admin,
            now);
        Assert.True(filtered.Succeeded);
        Assert.Single(filtered.Data!.TaskDetails);
        Assert.Equal(taskOverdue.Id, filtered.Data.TaskDetails[0].TaskId);

        // Invalid date range returns ValidationError
        var invalidDates = await svc.GetSlaReportAsync(
            new SlaReportFilterRequest(FromUtc: now.AddDays(2), ToUtc: now),
            app1.Id,
            SystemRoles.Admin,
            now);
        Assert.Equal(EngineFailureReason.ValidationError, invalidDates.FailureReason);

        // Empty dataset check
        var emptyResult = await svc.GetSlaReportAsync(
            new SlaReportFilterRequest(FromUtc: now.AddDays(10), ToUtc: now.AddDays(11)),
            app1.Id,
            SystemRoles.Admin,
            now);
        Assert.True(emptyResult.Succeeded);
        Assert.Equal(0, emptyResult.Data!.Summary.TotalTrackedTasks);
        Assert.Null(emptyResult.Data.Summary.AverageOverdueDurationMs);
    }
}
