using System.IO.Compression;
using System.Net;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using WorkWeave.API.Domain.Constants;
using WorkWeave.API.Domain.Entities;
using WorkWeave.API.Domain.Enums;
using WorkWeave.API.Workflows.Ai;
using WorkWeave.API.Workflows.Attachments;
using WorkWeave.API.Workflows.Engine;
using WorkWeave.API.Workflows.Models;
using WorkWeave.API.Workflows.Notifications;
using WorkWeave.API.Workflows.Sla;
using WorkWeave.API.Workflows.Validation;

namespace WorkWeave.API.Tests;

public class NotificationsAndAttachmentsTests
{
    [Fact]
    public void EmailTemplateRenderer_EncodesHtmlAndProducesTextAlternativeWithoutSensitivePayloads()
    {
        var renderer = new EmailTemplateRenderer();
        var (subject, html, text) = renderer.Render(
            "Approval Required: <script>alert(1)</script>",
            new EmailTemplateContext(
                "Approval Task",
                "Review <img src=x>",
                "Please review request.",
                "Expense <Approval>",
                "EXP_01",
                "CORR-1",
                "Manager Review",
                "Pending",
                new DateTimeOffset(2026, 12, 15, 10, 30, 0, TimeSpan.Zero),
                "Approved by & verified"));

        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", html);
        Assert.DoesNotContain("<script>alert(1)</script>", html);
        Assert.Contains("Expense &lt;Approval&gt;", html);
        Assert.Contains("2026-12-15 10:30 UTC", text);
        Assert.Contains("WORKWEAVE", text);
        Assert.Equal("Approval Required: <script>alert(1)</script>", subject);
    }

    [Fact]
    public async Task NotificationOutbox_DeduplicatesEventsHandlesTransientFailureAndBoundedRetries()
    {
        await using var testDb = await SqliteTestDatabase.CreateAsync();
        var approverRole = await testDb.DbContext.Roles.FirstAsync(r => r.Name == SystemRoles.Approver);
        var empRole = await testDb.DbContext.Roles.FirstAsync(r => r.Name == SystemRoles.Employee);

        var emp = new User { Id = Guid.NewGuid(), RoleId = empRole.Id, Email = "emp.n@workweave.local", FullName = "Emp N", PasswordHash = "H", IsActive = true, CreatedAtUtc = DateTimeOffset.UtcNow };
        var app1 = new User { Id = Guid.NewGuid(), RoleId = approverRole.Id, Email = "app1.n@workweave.local", FullName = "App 1", PasswordHash = "H", IsActive = true, CreatedAtUtc = DateTimeOffset.UtcNow };
        var app2 = new User { Id = Guid.NewGuid(), RoleId = approverRole.Id, Email = "app2.n@workweave.local", FullName = "App 2 (inactive)", PasswordHash = "H", IsActive = false, CreatedAtUtc = DateTimeOffset.UtcNow };
        testDb.DbContext.Users.AddRange(emp, app1, app2);

        var defId = Guid.NewGuid();
        var verId = Guid.NewGuid();
        var stepStartId = Guid.NewGuid();
        var stepApproveId = Guid.NewGuid();
        var stepNotifyId = Guid.NewGuid();
        var stepRevId = Guid.NewGuid();
        var stepEndId = Guid.NewGuid();

        var def = new WorkflowDefinition { Id = defId, Code = "NTF_WF", Name = "Notify Flow", CreatedByUserId = emp.Id, IsActive = true, CreatedAtUtc = DateTimeOffset.UtcNow };
        var ver = new WorkflowVersion
        {
            Id = verId,
            WorkflowDefinitionId = defId,
            VersionNumber = 1,
            Status = WorkflowVersionStatus.Published,
            CreatedByUserId = emp.Id,
            CreatedAtUtc = DateTimeOffset.UtcNow,
            Steps =
            [
                new WorkflowStep { Id = stepStartId, WorkflowVersionId = verId, StepKey = "start", Name = "Start", StepType = WorkflowStepType.Start, SequenceOrder = 1 },
                new WorkflowStep { Id = stepNotifyId, WorkflowVersionId = verId, StepKey = "notify", Name = "Notify Desk", StepType = WorkflowStepType.Notification, SequenceOrder = 2, ConfigurationJson = "{\"recipientEmails\":[\"desk@workweave.local\"],\"message\":\"Notice dispatched\"}" },
                new WorkflowStep { Id = stepApproveId, WorkflowVersionId = verId, StepKey = "approve", Name = "Manager Approval", StepType = WorkflowStepType.HumanApproval, SequenceOrder = 3, AssignedRoleId = approverRole.Id, SlaMinutes = 30, RequiresApproval = true, AllowRejection = true },
                new WorkflowStep { Id = stepRevId, WorkflowVersionId = verId, StepKey = "revise", Name = "Employee Revision", StepType = WorkflowStepType.EmployeeRevision, SequenceOrder = 4 },
                new WorkflowStep { Id = stepEndId, WorkflowVersionId = verId, StepKey = "done", Name = "End", StepType = WorkflowStepType.End, SequenceOrder = 5 }
            ]
        };
        var inst = new WorkflowInstance
        {
            Id = Guid.NewGuid(),
            WorkflowDefinitionId = defId,
            WorkflowVersionId = verId,
            CurrentStepId = stepApproveId,
            CorrelationKey = "NTF-001",
            Status = WorkflowInstanceStatus.WaitingForApproval,
            StartedByUserId = emp.Id,
            CreatedAtUtc = DateTimeOffset.UtcNow,
            LastUpdatedAtUtc = DateTimeOffset.UtcNow
        };
        var execNotify = new StepExecution { Id = Guid.NewGuid(), WorkflowInstanceId = inst.Id, WorkflowStepId = stepNotifyId, AttemptNumber = 1, Status = StepExecutionStatus.Completed, StartedAtUtc = DateTimeOffset.UtcNow };
        var execApprove = new StepExecution { Id = Guid.NewGuid(), WorkflowInstanceId = inst.Id, WorkflowStepId = stepApproveId, AttemptNumber = 1, Status = StepExecutionStatus.WaitingForHuman, StartedAtUtc = DateTimeOffset.UtcNow };
        var task = new HumanTask
        {
            Id = Guid.NewGuid(),
            WorkflowInstanceId = inst.Id,
            StepExecutionId = execApprove.Id,
            Title = "Manager Approval",
            Status = HumanTaskStatus.Pending,
            AssignedRoleId = approverRole.Id,
            CreatedAtUtc = DateTimeOffset.UtcNow,
            DueAtUtc = DateTimeOffset.UtcNow.AddMinutes(25)
        };

        testDb.DbContext.WorkflowDefinitions.Add(def);
        testDb.DbContext.WorkflowVersions.Add(ver);
        testDb.DbContext.WorkflowInstances.Add(inst);
        testDb.DbContext.StepExecutions.AddRange(execNotify, execApprove);
        testDb.DbContext.HumanTasks.Add(task);
        await testDb.DbContext.SaveChangesAsync();

        var notifOpts = Options.Create(new NotificationOptions
        {
            Enabled = true,
            SmtpHost = "localhost",
            SmtpPort = 1025,
            MaxRetries = 2,
            UpcomingSlaWarningMinutes = 60
        });
        var svc = new WorkflowNotificationService(testDb.DbContext, new EmailTemplateRenderer(), notifOpts, NullLogger<WorkflowNotificationService>.Instance);

        await svc.TryEnqueuePostExecutionNotificationsAsync(inst.Id);
        await svc.TryEnqueuePostExecutionNotificationsAsync(inst.Id); // duplicate call must not insert duplicates
        var upcomingCount = await svc.EnqueueUpcomingSlaWarningsAsync(DateTimeOffset.UtcNow);
        await svc.TryEnqueueSlaBreachedAsync(task.Id, timedOut: false);

        var outbox = await svc.GetOutboxAsync();
        Assert.Equal(1, upcomingCount);
        // Active approver task-assigned (1) + notify step (1) + upcoming SLA (1) + SLA breached approver/starter (2) = 5; inactive app2 excluded
        Assert.Equal(5, outbox.Count);
        Assert.DoesNotContain(outbox, m => m.RecipientEmail == app2.Email);

        // Mock email sender fails twice on first check -> transient retry then permanent failure after MaxRetries = 2
        var failingSender = new Mock<IEmailSender>();
        failingSender.Setup(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("SMTP down SecretShouldNotBeCredential"));

        var dispatcherFail = new NotificationOutboxDispatcher(testDb.DbContext, failingSender.Object, notifOpts, NullLogger<NotificationOutboxDispatcher>.Instance);
        var sentZero = await dispatcherFail.DispatchPendingAsync(DateTimeOffset.UtcNow.AddMinutes(1));
        Assert.Equal(0, sentZero);

        var afterFirstTry = await svc.GetOutboxAsync();
        Assert.All(afterFirstTry, m =>
        {
            Assert.Equal(NotificationDeliveryStatus.Pending, m.Status);
            Assert.Equal(1, m.RetryCount);
        });

        await dispatcherFail.DispatchPendingAsync(DateTimeOffset.UtcNow.AddHours(1));
        var afterMaxRetries = await svc.GetOutboxAsync();
        Assert.All(afterMaxRetries, m =>
        {
            Assert.Equal(NotificationDeliveryStatus.Failed, m.Status);
            Assert.Equal(2, m.RetryCount);
        });

        // Happy-path dispatch using a fresh completed instance notification
        inst.Status = WorkflowInstanceStatus.Completed;
        await testDb.DbContext.SaveChangesAsync();
        await svc.TryEnqueueInstanceCompletedAsync(inst.Id);

        var okSender = new Mock<IEmailSender>();
        okSender.Setup(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var dispatcherOk = new NotificationOutboxDispatcher(testDb.DbContext, okSender.Object, notifOpts, NullLogger<NotificationOutboxDispatcher>.Instance);
        var sentCount = await dispatcherOk.DispatchPendingAsync(DateTimeOffset.UtcNow.AddHours(2));
        Assert.Equal(1, sentCount);
        okSender.Verify(s => s.SendAsync(It.Is<EmailMessage>(e => e.RecipientEmail == emp.Email), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task AttachmentValidator_AcceptsValidSignaturesAndRejectsMaliciousOrOversizedFiles()
    {
        var opts = Options.Create(new AttachmentOptions { MaxFileSizeBytes = 1024, AllowedExtensions = [".pdf", ".png", ".jpg", ".jpeg", ".docx"] });
        var validator = new AttachmentValidator(opts);

        await using var pdf = CreatePdfStream();
        var okPdf = await validator.ValidateAsync("invoice.pdf", "application/pdf", pdf);
        Assert.True(okPdf.IsValid);
        Assert.Equal(".pdf", okPdf.Metadata!.Extension);

        await using var png = CreatePngStream();
        Assert.True((await validator.ValidateAsync("scan.png", "image/png", png)).IsValid);

        await using var jpg = new MemoryStream([0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10]);
        Assert.True((await validator.ValidateAsync("photo.jpeg", "image/jpeg", jpg)).IsValid);

        await using var docx = CreateValidDocxStream();
        Assert.True((await validator.ValidateAsync("contract.docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document", docx)).IsValid);

        await using var traversal = CreatePdfStream();
        Assert.False((await validator.ValidateAsync("../secret.pdf", "application/pdf", traversal)).IsValid);

        await using var fakeExeAsPdf = new MemoryStream("MZ\x90\x00notapdf"u8.ToArray());
        Assert.False((await validator.ValidateAsync("malware.pdf", "application/pdf", fakeExeAsPdf)).IsValid);

        await using var plainZipAsDocx = CreatePlainZipWithoutWordStream();
        Assert.False((await validator.ValidateAsync("fake.docx", "application/zip", plainZipAsDocx)).IsValid);

        await using var exe = new MemoryStream("MZ"u8.ToArray());
        Assert.False((await validator.ValidateAsync("run.exe", "application/octet-stream", exe)).IsValid);

        await using var empty = new MemoryStream();
        Assert.False((await validator.ValidateAsync("empty.pdf", "application/pdf", empty)).IsValid);

        await using var tooBig = new MemoryStream(new byte[2048]);
        Assert.False((await validator.ValidateAsync("big.pdf", "application/pdf", tooBig)).IsValid);
    }

    [Fact]
    public async Task AttachmentService_EnforcesRbacRevisionChangesFinalizedLocksAndTempCleanup()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"ww-attach-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);

        try
        {
            await using var testDb = await SqliteTestDatabase.CreateAsync();
            var empRole = await testDb.DbContext.Roles.FirstAsync(r => r.Name == SystemRoles.Employee);
            var appRole = await testDb.DbContext.Roles.FirstAsync(r => r.Name == SystemRoles.Approver);

            var emp1 = new User { Id = Guid.NewGuid(), RoleId = empRole.Id, Email = "e1@w.local", FullName = "E1", PasswordHash = "H", IsActive = true, CreatedAtUtc = DateTimeOffset.UtcNow };
            var emp2 = new User { Id = Guid.NewGuid(), RoleId = empRole.Id, Email = "e2@w.local", FullName = "E2", PasswordHash = "H", IsActive = true, CreatedAtUtc = DateTimeOffset.UtcNow };
            var app = new User { Id = Guid.NewGuid(), RoleId = appRole.Id, Email = "a1@w.local", FullName = "A1", PasswordHash = "H", IsActive = true, CreatedAtUtc = DateTimeOffset.UtcNow };
            testDb.DbContext.Users.AddRange(emp1, emp2, app);

            var defId = Guid.NewGuid();
            var verId = Guid.NewGuid();
            var revStepId = Guid.NewGuid();
            var def = new WorkflowDefinition { Id = defId, Code = "ATT_WF", Name = "Attach Flow", CreatedByUserId = emp1.Id, IsActive = true, CreatedAtUtc = DateTimeOffset.UtcNow };
            var ver = new WorkflowVersion
            {
                Id = verId,
                WorkflowDefinitionId = defId,
                VersionNumber = 1,
                Status = WorkflowVersionStatus.Published,
                CreatedByUserId = emp1.Id,
                CreatedAtUtc = DateTimeOffset.UtcNow,
                Steps = [new WorkflowStep { Id = revStepId, WorkflowVersionId = verId, StepKey = "rev", Name = "Revise", StepType = WorkflowStepType.EmployeeRevision, SequenceOrder = 1 }]
            };
            var inst = new WorkflowInstance
            {
                Id = Guid.NewGuid(),
                WorkflowDefinitionId = defId,
                WorkflowVersionId = verId,
                CurrentStepId = revStepId,
                Status = WorkflowInstanceStatus.WaitingForRevision,
                StartedByUserId = emp1.Id,
                CreatedAtUtc = DateTimeOffset.UtcNow,
                LastUpdatedAtUtc = DateTimeOffset.UtcNow
            };
            var revExec = new StepExecution { Id = Guid.NewGuid(), WorkflowInstanceId = inst.Id, WorkflowStepId = revStepId, AttemptNumber = 1, Status = StepExecutionStatus.WaitingForRevision, StartedAtUtc = DateTimeOffset.UtcNow };
            var task = new HumanTask { Id = Guid.NewGuid(), WorkflowInstanceId = inst.Id, StepExecutionId = revExec.Id, Title = "Review", Status = HumanTaskStatus.Approved, AssignedRoleId = appRole.Id, CompletedByUserId = app.Id, CreatedAtUtc = DateTimeOffset.UtcNow };

            testDb.DbContext.WorkflowDefinitions.Add(def);
            testDb.DbContext.WorkflowVersions.Add(ver);
            testDb.DbContext.WorkflowInstances.Add(inst);
            testDb.DbContext.StepExecutions.Add(revExec);
            testDb.DbContext.HumanTasks.Add(task);
            await testDb.DbContext.SaveChangesAsync();

            var opts = Options.Create(new AttachmentOptions { StorageRootPath = tempRoot, MaxFilesPerRequest = 2, MaxFileSizeBytes = 1024 * 1024 });
            var storage = new LocalFileStorageService(opts);
            var svc = new AttachmentService(testDb.DbContext, storage, new AttachmentValidator(opts), opts, NullLogger<AttachmentService>.Instance);

            // Upload temporary file and attach during submission simulation
            await using var pdf1 = CreatePdfStream();
            var tmpUpload = await svc.UploadAsync("receipt.pdf", "application/pdf", pdf1, null, "supportingDocs", emp1.Id, SystemRoles.Employee);
            Assert.True(tmpUpload.Succeeded);
            var bind = await svc.AttachTemporaryFilesAsync(inst.Id, [tmpUpload.Data!.Id], 1, emp1.Id);
            Assert.True(bind.Succeeded);

            // Upload directly during WaitingForRevision -> attempt 2
            await using var png2 = CreatePngStream();
            var revUpload = await svc.UploadAsync("revised.png", "image/png", png2, inst.Id, "supportingDocs", emp1.Id, SystemRoles.Employee);
            Assert.True(revUpload.Succeeded);
            Assert.Equal(2, revUpload.Data!.RevisionAttemptNumber);

            // 3rd active file hits MaxFilesPerRequest = 2
            await using var pdf3 = CreatePdfStream();
            var limitHit = await svc.UploadAsync("third.pdf", "application/pdf", pdf3, inst.Id, "supportingDocs", emp1.Id, SystemRoles.Employee);
            Assert.False(limitHit.Succeeded);
            Assert.Equal(EngineFailureReason.ValidationError, limitHit.FailureReason);

            // Unrelated employee cannot list or download
            var listDenied = await svc.ListByInstanceAsync(inst.Id, emp2.Id, SystemRoles.Employee);
            Assert.False(listDenied.Succeeded);
            Assert.Equal(EngineFailureReason.Forbidden, listDenied.FailureReason);
            var dlDenied = await svc.OpenDownloadAsync(revUpload.Data.Id, emp2.Id, SystemRoles.Employee);
            Assert.False(dlDenied.Succeeded);

            // Assigned approver CAN list and download
            var listApprover = await svc.ListByInstanceAsync(inst.Id, app.Id, SystemRoles.Approver);
            Assert.True(listApprover.Succeeded);
            Assert.Equal(2, listApprover.Data!.Count);

            var dlApprover = await svc.OpenDownloadAsync(revUpload.Data.Id, app.Id, SystemRoles.Approver);
            Assert.True(dlApprover.Succeeded);
            await dlApprover.Data!.Stream.DisposeAsync();

            // Supersede first attachment during revision -> preserves history as Superseded
            var superseded = await svc.RemoveAsync(tmpUpload.Data.Id, emp1.Id, SystemRoles.Employee);
            Assert.True(superseded.Succeeded);

            // Finalized instance blocks upload and removal
            inst.Status = WorkflowInstanceStatus.Completed;
            await testDb.DbContext.SaveChangesAsync();
            await using var pdf4 = CreatePdfStream();
            var lockedUpload = await svc.UploadAsync("late.pdf", "application/pdf", pdf4, inst.Id, "supportingDocs", emp1.Id, SystemRoles.Employee);
            Assert.Equal(EngineFailureReason.Conflict, lockedUpload.FailureReason);
            var lockedDel = await svc.RemoveAsync(revUpload.Data.Id, emp1.Id, SystemRoles.Employee);
            Assert.Equal(EngineFailureReason.Conflict, lockedDel.FailureReason);

            // Abandoned temp upload cleanup
            await using var orphanPdf = CreatePdfStream();
            var orphan = await svc.UploadAsync("abandoned.pdf", "application/pdf", orphanPdf, null, "supportingDocs", emp1.Id, SystemRoles.Employee);
            Assert.True(orphan.Succeeded);
            var trackedOrphan = await testDb.DbContext.WorkflowAttachments.FirstAsync(a => a.Id == orphan.Data!.Id);
            trackedOrphan.ExpiresAtUtc = DateTimeOffset.UtcNow.AddMinutes(-10);
            await testDb.DbContext.SaveChangesAsync();

            var cleaned = await svc.CleanupExpiredTemporaryAsync();
            Assert.Equal(1, cleaned);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public void FormPayloadValidator_ValidatesFileFieldConstraints()
    {
        var fields = new List<GeneratedFormFieldDto>
        {
            new("doc", "Supporting PDF", "file", new GeneratedFormValidationDto(Required: true), AllowMultiple: false, MaxFiles: 1)
        };

        Assert.NotEmpty(FormPayloadValidator.ValidatePayloadAgainstFormFields("{}", fields));
        Assert.NotEmpty(FormPayloadValidator.ValidatePayloadAgainstFormFields("{\"doc\":\"not-a-guid\"}", fields));
        Assert.NotEmpty(FormPayloadValidator.ValidatePayloadAgainstFormFields(
            $"{{\"doc\":[\"{Guid.NewGuid()}\",\"{Guid.NewGuid()}\"]}}", fields));
        Assert.Empty(FormPayloadValidator.ValidatePayloadAgainstFormFields(
            $"{{\"doc\":\"{Guid.NewGuid()}\"}}", fields));
    }

    private static MemoryStream CreatePdfStream() =>
        new(Encoding.ASCII.GetBytes("%PDF-1.7\n1 0 obj\n<<>>\nendobj\n%%EOF"));

    private static MemoryStream CreatePngStream() =>
        new([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00]);

    private static MemoryStream CreateValidDocxStream()
    {
        var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            var ct = archive.CreateEntry("[Content_Types].xml");
            using (var w = new StreamWriter(ct.Open())) w.Write("<Types></Types>");
            var doc = archive.CreateEntry("word/document.xml");
            using (var w = new StreamWriter(doc.Open())) w.Write("<w:document/>");
        }
        ms.Position = 0;
        return ms;
    }

    private static MemoryStream CreatePlainZipWithoutWordStream()
    {
        var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            var e = archive.CreateEntry("readme.txt");
            using var w = new StreamWriter(e.Open());
            w.Write("not docx");
        }
        ms.Position = 0;
        return ms;
    }

    [Fact]
    public void FormPayloadValidator_FileFieldWithoutValidationObject_ValidatesSafely()
    {
        var fields = new[]
        {
            new GeneratedFormFieldDto("receipt", "Receipt", "file", null!)
        };
        var attachmentId = Guid.NewGuid();
        var payloadJson = $"{{\"receipt\":[\"{attachmentId}\"]}}";

        var errors = FormPayloadValidator.ValidatePayloadAgainstFormFields(payloadJson, fields);

        Assert.Empty(errors);
    }

    [Fact]
    public async Task AttachmentService_SixSimultaneousRevisionUploads_EnforcesFiveFileLimitAtomicallyWithoutOrphans()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"ww-conc-attach-{Guid.NewGuid():N}");
        var dbPath = Path.Combine(Path.GetTempPath(), $"ww-conc-db-{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(tempRoot);

        try
        {
            var connStr = $"Data Source={dbPath};Pooling=False;Default Timeout=10";
            var dbOpts = new DbContextOptionsBuilder<WorkWeave.API.Data.WorkWeaveDbContext>()
                .UseSqlite(connStr)
                .Options;

            Guid empId;
            Guid instId;
            await using (var seedDb = new TestSqliteWorkWeaveDbContext(dbOpts))
            {
                await seedDb.Database.EnsureCreatedAsync();
                await seedDb.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL; PRAGMA busy_timeout=5000;");
                var empRole = new Role { Id = Guid.NewGuid(), Name = SystemRoles.Employee, Description = "Emp", IsSystemRole = true, CreatedAtUtc = DateTimeOffset.UtcNow };
                seedDb.Roles.Add(empRole);
                var emp = new User { Id = Guid.NewGuid(), RoleId = empRole.Id, Email = "conc.emp@w.local", FullName = "Conc Emp", PasswordHash = "H", IsActive = true, CreatedAtUtc = DateTimeOffset.UtcNow };
                seedDb.Users.Add(emp);
                empId = emp.Id;

                var defId = Guid.NewGuid();
                var verId = Guid.NewGuid();
                var revStepId = Guid.NewGuid();
                seedDb.WorkflowDefinitions.Add(new WorkflowDefinition { Id = defId, Code = "CONC_WF", Name = "Conc Flow", CreatedByUserId = empId, IsActive = true, CreatedAtUtc = DateTimeOffset.UtcNow });
                seedDb.WorkflowVersions.Add(new WorkflowVersion
                {
                    Id = verId,
                    WorkflowDefinitionId = defId,
                    VersionNumber = 1,
                    Status = WorkflowVersionStatus.Published,
                    CreatedByUserId = empId,
                    CreatedAtUtc = DateTimeOffset.UtcNow,
                    Steps = [new WorkflowStep { Id = revStepId, WorkflowVersionId = verId, StepKey = "rev", Name = "Revise", StepType = WorkflowStepType.EmployeeRevision, SequenceOrder = 1 }]
                });
                var inst = new WorkflowInstance
                {
                    Id = Guid.NewGuid(),
                    WorkflowDefinitionId = defId,
                    WorkflowVersionId = verId,
                    CurrentStepId = revStepId,
                    Status = WorkflowInstanceStatus.WaitingForRevision,
                    StartedByUserId = empId,
                    CreatedAtUtc = DateTimeOffset.UtcNow,
                    LastUpdatedAtUtc = DateTimeOffset.UtcNow
                };
                seedDb.WorkflowInstances.Add(inst);
                seedDb.StepExecutions.Add(new StepExecution
                {
                    Id = Guid.NewGuid(),
                    WorkflowInstanceId = inst.Id,
                    WorkflowStepId = revStepId,
                    AttemptNumber = 1,
                    Status = StepExecutionStatus.WaitingForRevision,
                    StartedAtUtc = DateTimeOffset.UtcNow
                });
                await seedDb.SaveChangesAsync();
                instId = inst.Id;
            }

            var attOpts = Options.Create(new AttachmentOptions { StorageRootPath = tempRoot, MaxFilesPerRequest = 5, MaxFileSizeBytes = 1024 * 1024 });
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            var tasks = Enumerable.Range(1, 6).Select(async idx =>
            {
                await gate.Task;
                await using var scopedDb = new TestSqliteWorkWeaveDbContext(dbOpts);
                var storage = new LocalFileStorageService(attOpts);
                var svc = new AttachmentService(scopedDb, storage, new AttachmentValidator(attOpts), attOpts, NullLogger<AttachmentService>.Instance);
                await using var pdf = CreatePdfStream();
                return await svc.UploadAsync($"parallel-{idx}.pdf", "application/pdf", pdf, instId, "receipts", empId, SystemRoles.Employee);
            }).ToArray();

            gate.SetResult();
            var results = await Task.WhenAll(tasks);

            Assert.Equal(5, results.Count(r => r.Succeeded));
            var failed = results.Single(r => !r.Succeeded);
            Assert.True(failed.FailureReason is EngineFailureReason.ValidationError or EngineFailureReason.Conflict);

            await using var verifyDb = new TestSqliteWorkWeaveDbContext(dbOpts);
            var activeCount = await verifyDb.WorkflowAttachments.CountAsync(a => a.WorkflowInstanceId == instId && a.Status == AttachmentStatus.Attached && !a.IsDeleted);
            var auditCount = await verifyDb.WorkflowEventLogs.CountAsync(e => e.WorkflowInstanceId == instId && e.EventType == WorkflowEventType.AttachmentAdded);
            Assert.Equal(5, activeCount);
            Assert.Equal(5, auditCount);

            var storedFiles = Directory.GetFiles(tempRoot, "*.bin", SearchOption.AllDirectories);
            Assert.Equal(5, storedFiles.Length);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
            if (File.Exists(dbPath)) File.Delete(dbPath);
        }
    }

    [Fact]
    public async Task WorkflowNotificationService_ReconcileRecentMissedNotificationsAsync_RecoversMissedOutboxWithoutDuplicates()
    {
        await using var testDb = await SqliteTestDatabase.CreateAsync();
        var empRole = await testDb.DbContext.Roles.FirstAsync(r => r.Name == SystemRoles.Employee);
        var appRole = await testDb.DbContext.Roles.FirstAsync(r => r.Name == SystemRoles.Approver);
        var emp = new User { Id = Guid.NewGuid(), RoleId = empRole.Id, Email = "rec.emp@w.local", FullName = "Rec Emp", PasswordHash = "H", IsActive = true, CreatedAtUtc = DateTimeOffset.UtcNow };
        var app = new User { Id = Guid.NewGuid(), RoleId = appRole.Id, Email = "rec.app@w.local", FullName = "Rec App", PasswordHash = "H", IsActive = true, CreatedAtUtc = DateTimeOffset.UtcNow };
        testDb.DbContext.Users.AddRange(emp, app);

        var defId = Guid.NewGuid();
        var verId = Guid.NewGuid();
        var endStepId = Guid.NewGuid();
        testDb.DbContext.WorkflowDefinitions.Add(new WorkflowDefinition { Id = defId, Code = "REC_WF", Name = "Recover Flow", CreatedByUserId = emp.Id, IsActive = true, CreatedAtUtc = DateTimeOffset.UtcNow });
        testDb.DbContext.WorkflowVersions.Add(new WorkflowVersion
        {
            Id = verId,
            WorkflowDefinitionId = defId,
            VersionNumber = 1,
            Status = WorkflowVersionStatus.Published,
            CreatedByUserId = emp.Id,
            CreatedAtUtc = DateTimeOffset.UtcNow,
            Steps = [new WorkflowStep { Id = endStepId, WorkflowVersionId = verId, StepKey = "end", Name = "Done", StepType = WorkflowStepType.End, SequenceOrder = 1 }]
        });

        var now = DateTimeOffset.UtcNow;
        var inst = new WorkflowInstance
        {
            Id = Guid.NewGuid(),
            WorkflowDefinitionId = defId,
            WorkflowVersionId = verId,
            CurrentStepId = endStepId,
            Status = WorkflowInstanceStatus.Completed,
            StartedByUserId = emp.Id,
            CreatedAtUtc = now.AddMinutes(-2),
            CompletedAtUtc = now.AddMinutes(-1),
            LastUpdatedAtUtc = now.AddMinutes(-1)
        };
        var exec = new StepExecution { Id = Guid.NewGuid(), WorkflowInstanceId = inst.Id, WorkflowStepId = endStepId, AttemptNumber = 1, Status = StepExecutionStatus.TimedOut, IsSlaBreached = true, StartedAtUtc = now.AddMinutes(-2) };
        var breachedTask = new HumanTask
        {
            Id = Guid.NewGuid(),
            WorkflowInstanceId = inst.Id,
            StepExecutionId = exec.Id,
            Title = "Breached Review",
            Status = HumanTaskStatus.Expired,
            AssignedRoleId = appRole.Id,
            DueAtUtc = now.AddMinutes(-2),
            CompletedAtUtc = now.AddMinutes(-1),
            CreatedAtUtc = now.AddMinutes(-5)
        };

        testDb.DbContext.WorkflowInstances.Add(inst);
        testDb.DbContext.StepExecutions.Add(exec);
        testDb.DbContext.HumanTasks.Add(breachedTask);
        await testDb.DbContext.SaveChangesAsync();

        var notifOpts = Options.Create(new NotificationOptions { Enabled = true, SmtpHost = "localhost", SmtpPort = 1025 });
        var svc = new WorkflowNotificationService(testDb.DbContext, new EmailTemplateRenderer(), notifOpts, NullLogger<WorkflowNotificationService>.Instance);

        var firstRecovered = await svc.ReconcileRecentMissedNotificationsAsync(TimeSpan.FromMinutes(15), now);
        var secondRecovered = await svc.ReconcileRecentMissedNotificationsAsync(TimeSpan.FromMinutes(15), now);

        Assert.True(firstRecovered >= 2);
        Assert.Equal(0, secondRecovered);
        var outbox = await svc.GetOutboxAsync();
        Assert.Contains(outbox, m => m.NotificationType == NotificationType.WorkflowCompleted && m.WorkflowInstanceId == inst.Id);
        Assert.Contains(outbox, m => m.NotificationType == NotificationType.SlaBreachedTimeout && m.HumanTaskId == breachedTask.Id);
    }

    [Fact]
    public async Task SupabaseFileStorageService_UploadsDownloadsDeletesAndProtectsSecrets()
    {
        var requests = new List<(HttpMethod Method, string Path, string? ApiKey, string? Auth)>();
        var nextStatus = HttpStatusCode.OK;
        var downloadBytes = "%PDF-1.4\nhello"u8.ToArray();

        var handler = new StubHttpHandler(req =>
        {
            var apiKey = req.Headers.TryGetValues("apikey", out var ak) ? ak.FirstOrDefault() : null;
            var auth = req.Headers.Authorization?.ToString();
            requests.Add((req.Method, req.RequestUri!.PathAndQuery, apiKey, auth));

            if (nextStatus != HttpStatusCode.OK)
            {
                return new HttpResponseMessage(nextStatus);
            }

            if (req.Method == HttpMethod.Get)
            {
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(downloadBytes) };
            }

            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        var clientFactory = new Mock<IHttpClientFactory>();
        clientFactory.Setup(f => f.CreateClient(SupabaseFileStorageService.HttpClientName))
            .Returns(() => new HttpClient(handler, disposeHandler: false));

        const string secretKey = "supabase-secret-key-must-never-appear-in-exceptions";
        var opts = Options.Create(new AttachmentOptions
        {
            Provider = "Supabase",
            SupabaseUrl = "https://demo-proj.supabase.co",
            SupabaseBucket = "workweave-attachments",
            SupabaseServiceKey = secretKey
        });

        var storage = new SupabaseFileStorageService(clientFactory.Object, opts);

        await using var uploadStream = CreatePdfStream();
        var key = await storage.SaveAsync(uploadStream);
        Assert.EndsWith(".bin", key);
        Assert.Contains("/storage/v1/object/workweave-attachments/", requests[0].Path);
        Assert.Equal(secretKey, requests[0].ApiKey);
        Assert.Equal($"Bearer {secretKey}", requests[0].Auth);

        await using var readStream = await storage.OpenReadAsync(key);
        Assert.NotNull(readStream);
        using var copy = new MemoryStream();
        await readStream!.CopyToAsync(copy);
        Assert.Equal(downloadBytes, copy.ToArray());

        Assert.True(await storage.DeleteIfExistsAsync(key));

        nextStatus = HttpStatusCode.NotFound;
        Assert.Null(await storage.OpenReadAsync(key));
        Assert.False(await storage.DeleteIfExistsAsync(key));

        await Assert.ThrowsAsync<InvalidOperationException>(() => storage.OpenReadAsync("../escape.bin"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => storage.DeleteIfExistsAsync("bad/key?foo=1"));

        nextStatus = HttpStatusCode.InternalServerError;
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => storage.SaveAsync(CreatePdfStream()));
        Assert.DoesNotContain(secretKey, ex.Message);
    }

    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}
