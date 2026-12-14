using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;
using WorkWeave.API.Data;
using WorkWeave.API.Domain.Constants;
using WorkWeave.API.Domain.Entities;
using WorkWeave.API.Domain.Enums;
using WorkWeave.API.Workflows.Engine;

namespace WorkWeave.API.Workflows.Attachments;

public sealed record AttachmentDto(
    Guid Id,
    Guid? WorkflowInstanceId,
    string FieldKey,
    string OriginalFileName,
    string ContentType,
    string FileExtension,
    long SizeBytes,
    string Sha256Hash,
    Guid UploadedByUserId,
    string UploadedByEmail,
    int RevisionAttemptNumber,
    AttachmentStatus Status,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? AttachedAtUtc,
    DateTimeOffset? RemovedAtUtc
);

public sealed record AttachmentDownloadResult(
    Stream Stream,
    string ContentType,
    string FileName
);

public interface IAttachmentService
{
    Task<EngineServiceResult<AttachmentDto>> UploadAsync(
        string? rawFileName,
        string? contentType,
        Stream contentStream,
        Guid? workflowInstanceId,
        string? fieldKey,
        Guid actorUserId,
        string actorRole,
        CancellationToken cancellationToken = default);

    Task<EngineServiceResult<IReadOnlyList<AttachmentDto>>> ListByInstanceAsync(
        Guid instanceId,
        Guid actorUserId,
        string actorRole,
        CancellationToken cancellationToken = default);

    Task<EngineServiceResult<AttachmentDownloadResult>> OpenDownloadAsync(
        Guid attachmentId,
        Guid actorUserId,
        string actorRole,
        CancellationToken cancellationToken = default);

    Task<EngineServiceResult<bool>> RemoveAsync(
        Guid attachmentId,
        Guid actorUserId,
        string actorRole,
        CancellationToken cancellationToken = default);

    Task<EngineServiceResult<int>> AttachTemporaryFilesAsync(
        Guid instanceId,
        IReadOnlyList<Guid> attachmentIds,
        int revisionAttemptNumber,
        Guid actorUserId,
        CancellationToken cancellationToken = default);

    Task<int> CleanupExpiredTemporaryAsync(
        DateTimeOffset? asOfUtc = null,
        CancellationToken cancellationToken = default);
}

public sealed class AttachmentService(
    WorkWeaveDbContext dbContext,
    IFileStorageService storage,
    AttachmentValidator validator,
    IOptions<AttachmentOptions> options,
    ILogger<AttachmentService> logger) : IAttachmentService
{
    private static readonly ConcurrentDictionary<Guid, SemaphoreSlim> InstanceUploadLocks = new();

    public async Task<EngineServiceResult<AttachmentDto>> UploadAsync(
        string? rawFileName,
        string? contentType,
        Stream contentStream,
        Guid? workflowInstanceId,
        string? fieldKey,
        Guid actorUserId,
        string actorRole,
        CancellationToken cancellationToken = default)
    {
        var (isValid, meta, errorMessage) = await validator.ValidateAsync(rawFileName, contentType, contentStream, cancellationToken);
        if (!isValid || meta is null)
        {
            return EngineServiceResult<AttachmentDto>.Fail(EngineFailureReason.ValidationError, errorMessage!);
        }

        var normalizedFieldKey = string.IsNullOrWhiteSpace(fieldKey) ? "attachments" : fieldKey.Trim();
        if (normalizedFieldKey.Length > 100)
        {
            return EngineServiceResult<AttachmentDto>.Fail(EngineFailureReason.ValidationError, "FieldKey exceeds 100 characters.");
        }

        var maxFiles = options.Value.MaxFilesPerRequest > 0 ? options.Value.MaxFilesPerRequest : 5;
        if (workflowInstanceId.HasValue)
        {
            return await UploadToRevisionInstanceAsync(
                workflowInstanceId.Value,
                normalizedFieldKey,
                meta,
                contentStream,
                actorUserId,
                maxFiles,
                cancellationToken);
        }

        var storedKey = await storage.SaveAsync(contentStream, cancellationToken);
        var now = DateTimeOffset.UtcNow;
        var tempHours = options.Value.TempUploadExpirationHours > 0 ? options.Value.TempUploadExpirationHours : 24;

        var entity = new WorkflowAttachment
        {
            Id = Guid.NewGuid(),
            WorkflowInstanceId = null,
            FieldKey = normalizedFieldKey,
            OriginalFileName = meta.SafeOriginalFileName,
            StoredFileName = storedKey,
            ContentType = meta.CanonicalContentType,
            FileExtension = meta.Extension,
            SizeBytes = meta.SizeBytes,
            Sha256Hash = meta.Sha256Hash,
            UploadedByUserId = actorUserId,
            RevisionAttemptNumber = 1,
            Status = AttachmentStatus.Temporary,
            IsDeleted = false,
            CreatedAtUtc = now,
            AttachedAtUtc = null,
            ExpiresAtUtc = now.AddHours(tempHours)
        };

        try
        {
            dbContext.WorkflowAttachments.Add(entity);
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            await storage.DeleteIfExistsAsync(storedKey, CancellationToken.None);
            throw;
        }

        var uploaderEmail = await dbContext.Users
            .AsNoTracking()
            .Where(u => u.Id == actorUserId)
            .Select(u => u.Email)
            .FirstOrDefaultAsync(cancellationToken) ?? string.Empty;

        return EngineServiceResult<AttachmentDto>.Success(MapDto(entity, uploaderEmail));
    }

    private async Task<EngineServiceResult<AttachmentDto>> UploadToRevisionInstanceAsync(
        Guid workflowInstanceId,
        string normalizedFieldKey,
        ValidatedAttachmentFile meta,
        Stream contentStream,
        Guid actorUserId,
        int maxFiles,
        CancellationToken cancellationToken)
    {
        SemaphoreSlim? instanceLock = null;
        if (!dbContext.Database.IsSqlServer())
        {
            instanceLock = InstanceUploadLocks.GetOrAdd(workflowInstanceId, static _ => new SemaphoreSlim(1, 1));
            await instanceLock.WaitAsync(cancellationToken);
        }

        string? storedKey = null;
        var attempt = 0;
        try
        {
            var strategy = dbContext.Database.CreateExecutionStrategy();
            return await strategy.ExecuteAsync(async () =>
            {
                if (attempt++ > 0)
                {
                    if (!string.IsNullOrWhiteSpace(storedKey))
                    {
                        await storage.DeleteIfExistsAsync(storedKey, CancellationToken.None);
                        storedKey = null;
                    }

                    dbContext.ChangeTracker.Clear();
                }

                IDbContextTransaction? tx = null;
                if (dbContext.Database.IsRelational() && dbContext.Database.CurrentTransaction is null)
                {
                    tx = await dbContext.Database.BeginTransactionAsync(cancellationToken);
                }

                await using (tx)
                {
                    if (dbContext.Database.IsSqlServer())
                    {
                        await dbContext.Database.ExecuteSqlRawAsync(
                            "SELECT 1 FROM WorkflowInstances WITH (UPDLOCK, HOLDLOCK) WHERE Id = {0}",
                            [workflowInstanceId],
                            cancellationToken);
                    }

                    var revisionInstance = await dbContext.WorkflowInstances
                        .AsNoTracking()
                        .FirstOrDefaultAsync(i => i.Id == workflowInstanceId, cancellationToken);
                    if (revisionInstance is null)
                    {
                        return EngineServiceResult<AttachmentDto>.Fail(EngineFailureReason.NotFound, "Workflow instance not found.");
                    }

                    if (revisionInstance.StartedByUserId != actorUserId)
                    {
                        return EngineServiceResult<AttachmentDto>.Fail(
                            EngineFailureReason.Forbidden,
                            "Only the employee who submitted this workflow instance can upload attachments during revision.");
                    }

                    if (revisionInstance.Status != WorkflowInstanceStatus.WaitingForRevision)
                    {
                        return EngineServiceResult<AttachmentDto>.Fail(
                            EngineFailureReason.Conflict,
                            $"Attachments cannot be added while workflow instance status is '{revisionInstance.Status}'.");
                    }

                    var existingCount = await dbContext.WorkflowAttachments
                        .CountAsync(a => a.WorkflowInstanceId == workflowInstanceId && a.Status == AttachmentStatus.Attached && !a.IsDeleted, cancellationToken);
                    if (existingCount >= maxFiles)
                    {
                        return EngineServiceResult<AttachmentDto>.Fail(
                            EngineFailureReason.ValidationError,
                            $"Maximum of {maxFiles} active attachments per workflow request reached.");
                    }

                    var currentRevisionAttempt = await dbContext.StepExecutions
                        .Where(se => se.WorkflowInstanceId == workflowInstanceId && se.Status == StepExecutionStatus.WaitingForRevision)
                        .MaxAsync(se => (int?)se.AttemptNumber, cancellationToken);
                    var attemptNumber = (currentRevisionAttempt ?? 1) + 1;

                    if (contentStream.CanSeek)
                    {
                        contentStream.Position = 0;
                    }

                    storedKey = await storage.SaveAsync(contentStream, cancellationToken);
                    var now = DateTimeOffset.UtcNow;

                    var entity = new WorkflowAttachment
                    {
                        Id = Guid.NewGuid(),
                        WorkflowInstanceId = workflowInstanceId,
                        FieldKey = normalizedFieldKey,
                        OriginalFileName = meta.SafeOriginalFileName,
                        StoredFileName = storedKey,
                        ContentType = meta.CanonicalContentType,
                        FileExtension = meta.Extension,
                        SizeBytes = meta.SizeBytes,
                        Sha256Hash = meta.Sha256Hash,
                        UploadedByUserId = actorUserId,
                        RevisionAttemptNumber = attemptNumber,
                        Status = AttachmentStatus.Attached,
                        IsDeleted = false,
                        CreatedAtUtc = now,
                        AttachedAtUtc = now,
                        ExpiresAtUtc = null
                    };

                    dbContext.WorkflowAttachments.Add(entity);
                    dbContext.WorkflowEventLogs.Add(new WorkflowEventLog
                    {
                        Id = Guid.NewGuid(),
                        WorkflowInstanceId = revisionInstance.Id,
                        WorkflowDefinitionId = revisionInstance.WorkflowDefinitionId,
                        ActorUserId = actorUserId,
                        EventType = WorkflowEventType.AttachmentAdded,
                        Summary = $"Attachment '{entity.OriginalFileName}' added during revision (attempt {attemptNumber}).",
                        DetailsJson = JsonSerializer.Serialize(new
                        {
                            attachmentId = entity.Id,
                            fieldKey = entity.FieldKey,
                            fileExtension = entity.FileExtension,
                            sizeBytes = entity.SizeBytes,
                            revisionAttemptNumber = attemptNumber
                        }),
                        OccurredAtUtc = now,
                        RecordedAtUtc = now
                    });

                    await dbContext.SaveChangesAsync(cancellationToken);
                    if (tx is not null)
                    {
                        await tx.CommitAsync(cancellationToken);
                    }

                    var uploaderEmail = await dbContext.Users
                        .AsNoTracking()
                        .Where(u => u.Id == actorUserId)
                        .Select(u => u.Email)
                        .FirstOrDefaultAsync(cancellationToken) ?? string.Empty;

                    return EngineServiceResult<AttachmentDto>.Success(MapDto(entity, uploaderEmail));
                }
            });
        }
        catch (Exception ex) when (ConcurrencyConflictClassifier.IsWorkflowConcurrencyConflict(ex))
        {
            if (!string.IsNullOrWhiteSpace(storedKey))
            {
                await storage.DeleteIfExistsAsync(storedKey, CancellationToken.None);
            }

            logger.LogWarning(ex, "Concurrent attachment conflict on workflow instance {InstanceId}.", workflowInstanceId);
            return EngineServiceResult<AttachmentDto>.Fail(
                EngineFailureReason.Conflict,
                "Concurrent attachment update detected. Refresh and inspect current attachments.");
        }
        catch
        {
            if (!string.IsNullOrWhiteSpace(storedKey))
            {
                await storage.DeleteIfExistsAsync(storedKey, CancellationToken.None);
            }

            throw;
        }
        finally
        {
            instanceLock?.Release();
        }
    }

    public async Task<EngineServiceResult<IReadOnlyList<AttachmentDto>>> ListByInstanceAsync(
        Guid instanceId,
        Guid actorUserId,
        string actorRole,
        CancellationToken cancellationToken = default)
    {
        var access = await CanViewInstanceAsync(instanceId, actorUserId, actorRole, cancellationToken);
        if (access == AccessCheck.NotFound)
        {
            return EngineServiceResult<IReadOnlyList<AttachmentDto>>.Fail(EngineFailureReason.NotFound, "Workflow instance not found.");
        }

        if (access == AccessCheck.Forbidden)
        {
            return EngineServiceResult<IReadOnlyList<AttachmentDto>>.Fail(
                EngineFailureReason.Forbidden,
                "You do not have permission to view attachments for this workflow instance.");
        }

        var items = await dbContext.WorkflowAttachments
            .AsNoTracking()
            .Where(a => a.WorkflowInstanceId == instanceId && a.Status != AttachmentStatus.Deleted && !a.IsDeleted)
            .OrderByDescending(a => a.CreatedAtUtc)
            .Select(a => new AttachmentDto(
                a.Id,
                a.WorkflowInstanceId,
                a.FieldKey,
                a.OriginalFileName,
                a.ContentType,
                a.FileExtension,
                a.SizeBytes,
                a.Sha256Hash,
                a.UploadedByUserId,
                a.UploadedByUser.Email,
                a.RevisionAttemptNumber,
                a.Status,
                a.CreatedAtUtc,
                a.AttachedAtUtc,
                a.RemovedAtUtc))
            .ToListAsync(cancellationToken);

        return EngineServiceResult<IReadOnlyList<AttachmentDto>>.Success(items);
    }

    public async Task<EngineServiceResult<AttachmentDownloadResult>> OpenDownloadAsync(
        Guid attachmentId,
        Guid actorUserId,
        string actorRole,
        CancellationToken cancellationToken = default)
    {
        var attachment = await dbContext.WorkflowAttachments
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == attachmentId && !a.IsDeleted && a.Status != AttachmentStatus.Deleted, cancellationToken);
        if (attachment is null)
        {
            return EngineServiceResult<AttachmentDownloadResult>.Fail(EngineFailureReason.NotFound, "Attachment not found.");
        }

        if (attachment.WorkflowInstanceId.HasValue)
        {
            var access = await CanViewInstanceAsync(attachment.WorkflowInstanceId.Value, actorUserId, actorRole, cancellationToken);
            if (access != AccessCheck.Allowed)
            {
                return EngineServiceResult<AttachmentDownloadResult>.Fail(
                    EngineFailureReason.Forbidden,
                    "You do not have permission to download this attachment.");
            }
        }
        else if (attachment.UploadedByUserId != actorUserId && !string.Equals(actorRole, SystemRoles.Admin, StringComparison.OrdinalIgnoreCase))
        {
            return EngineServiceResult<AttachmentDownloadResult>.Fail(
                EngineFailureReason.Forbidden,
                "You do not have permission to download this temporary attachment.");
        }

        var stream = await storage.OpenReadAsync(attachment.StoredFileName, cancellationToken);
        if (stream is null)
        {
            return EngineServiceResult<AttachmentDownloadResult>.Fail(EngineFailureReason.NotFound, "Attachment file content could not be located.");
        }

        return EngineServiceResult<AttachmentDownloadResult>.Success(
            new AttachmentDownloadResult(stream, attachment.ContentType, attachment.OriginalFileName));
    }

    public async Task<EngineServiceResult<bool>> RemoveAsync(
        Guid attachmentId,
        Guid actorUserId,
        string actorRole,
        CancellationToken cancellationToken = default)
    {
        var attachment = await dbContext.WorkflowAttachments
            .FirstOrDefaultAsync(a => a.Id == attachmentId && !a.IsDeleted && a.Status != AttachmentStatus.Deleted, cancellationToken);
        if (attachment is null)
        {
            return EngineServiceResult<bool>.Fail(EngineFailureReason.NotFound, "Attachment not found.");
        }

        var now = DateTimeOffset.UtcNow;

        if (!attachment.WorkflowInstanceId.HasValue)
        {
            if (attachment.UploadedByUserId != actorUserId)
            {
                return EngineServiceResult<bool>.Fail(
                    EngineFailureReason.Forbidden,
                    "Only the uploader can remove an unsubmitted temporary attachment.");
            }

            attachment.Status = AttachmentStatus.Deleted;
            attachment.IsDeleted = true;
            attachment.RemovedAtUtc = now;
            await dbContext.SaveChangesAsync(cancellationToken);
            await storage.DeleteIfExistsAsync(attachment.StoredFileName, CancellationToken.None);
            return EngineServiceResult<bool>.Success(true);
        }

        var instance = await dbContext.WorkflowInstances
            .FirstOrDefaultAsync(i => i.Id == attachment.WorkflowInstanceId.Value, cancellationToken);
        if (instance is null)
        {
            return EngineServiceResult<bool>.Fail(EngineFailureReason.NotFound, "Associated workflow instance not found.");
        }

        if (instance.StartedByUserId != actorUserId)
        {
            return EngineServiceResult<bool>.Fail(
                EngineFailureReason.Forbidden,
                "Only the original request submitter can remove attachments during revision.");
        }

        if (instance.Status != WorkflowInstanceStatus.WaitingForRevision)
        {
            return EngineServiceResult<bool>.Fail(
                EngineFailureReason.Conflict,
                $"Attachments cannot be modified while workflow instance status is '{instance.Status}'.");
        }

        // Preserve file & metadata as Superseded rather than hard-deleting so audit history remains verifiable.
        attachment.Status = AttachmentStatus.Superseded;
        attachment.RemovedAtUtc = now;

        dbContext.WorkflowEventLogs.Add(new WorkflowEventLog
        {
            Id = Guid.NewGuid(),
            WorkflowInstanceId = instance.Id,
            WorkflowDefinitionId = instance.WorkflowDefinitionId,
            ActorUserId = actorUserId,
            EventType = WorkflowEventType.AttachmentRemoved,
            Summary = $"Attachment '{attachment.OriginalFileName}' marked superseded during revision.",
            DetailsJson = JsonSerializer.Serialize(new
            {
                attachmentId = attachment.Id,
                fieldKey = attachment.FieldKey,
                revisionAttemptNumber = attachment.RevisionAttemptNumber
            }),
            OccurredAtUtc = now,
            RecordedAtUtc = now
        });

        await dbContext.SaveChangesAsync(cancellationToken);
        return EngineServiceResult<bool>.Success(true);
    }

    public async Task<EngineServiceResult<int>> AttachTemporaryFilesAsync(
        Guid instanceId,
        IReadOnlyList<Guid> attachmentIds,
        int revisionAttemptNumber,
        Guid actorUserId,
        CancellationToken cancellationToken = default)
    {
        if (attachmentIds.Count == 0)
        {
            return EngineServiceResult<int>.Success(0);
        }

        var uniqueIds = attachmentIds.Distinct().ToList();
        var maxFiles = options.Value.MaxFilesPerRequest > 0 ? options.Value.MaxFilesPerRequest : 5;

        if (dbContext.Database.IsSqlServer() && dbContext.Database.CurrentTransaction is not null)
        {
            await dbContext.Database.ExecuteSqlRawAsync(
                "SELECT 1 FROM WorkflowInstances WITH (UPDLOCK, HOLDLOCK) WHERE Id = {0}",
                [instanceId],
                cancellationToken);
        }

        var instance = await dbContext.WorkflowInstances
            .AsNoTracking()
            .Where(i => i.Id == instanceId)
            .Select(i => new { i.Id, i.WorkflowDefinitionId })
            .FirstOrDefaultAsync(cancellationToken);
        if (instance is null)
        {
            return EngineServiceResult<int>.Fail(EngineFailureReason.NotFound, "Workflow instance not found.");
        }

        var existingAttachedCount = await dbContext.WorkflowAttachments
            .CountAsync(a => a.WorkflowInstanceId == instanceId && a.Status == AttachmentStatus.Attached && !a.IsDeleted, cancellationToken);

        var tempAttachments = await dbContext.WorkflowAttachments
            .Where(a => uniqueIds.Contains(a.Id) && !a.IsDeleted)
            .ToListAsync(cancellationToken);

        if (tempAttachments.Count != uniqueIds.Count)
        {
            return EngineServiceResult<int>.Fail(EngineFailureReason.ValidationError, "One or more specified attachments do not exist.");
        }

        var toAttach = new List<WorkflowAttachment>();
        foreach (var item in tempAttachments)
        {
            if (item.WorkflowInstanceId.HasValue && item.WorkflowInstanceId != instanceId)
            {
                return EngineServiceResult<int>.Fail(EngineFailureReason.Conflict, "Attachment already belongs to another workflow instance.");
            }

            if (item.UploadedByUserId != actorUserId)
            {
                return EngineServiceResult<int>.Fail(EngineFailureReason.Forbidden, "Cannot attach files uploaded by another user.");
            }

            if (item.Status == AttachmentStatus.Temporary)
            {
                toAttach.Add(item);
            }
        }

        if (existingAttachedCount + toAttach.Count > maxFiles)
        {
            return EngineServiceResult<int>.Fail(
                EngineFailureReason.ValidationError,
                $"Total active attachments ({existingAttachedCount + toAttach.Count}) exceeds limit of {maxFiles} files per request.");
        }

        var now = DateTimeOffset.UtcNow;
        foreach (var item in toAttach)
        {
            item.WorkflowInstanceId = instanceId;
            item.RevisionAttemptNumber = revisionAttemptNumber;
            item.Status = AttachmentStatus.Attached;
            item.AttachedAtUtc = now;
            item.ExpiresAtUtc = null;

            dbContext.WorkflowEventLogs.Add(new WorkflowEventLog
            {
                Id = Guid.NewGuid(),
                WorkflowInstanceId = instanceId,
                WorkflowDefinitionId = instance.WorkflowDefinitionId,
                ActorUserId = actorUserId,
                EventType = WorkflowEventType.AttachmentAdded,
                Summary = $"Attached '{item.OriginalFileName}' (attempt {revisionAttemptNumber}).",
                DetailsJson = JsonSerializer.Serialize(new
                {
                    attachmentId = item.Id,
                    fieldKey = item.FieldKey,
                    fileExtension = item.FileExtension,
                    sizeBytes = item.SizeBytes,
                    revisionAttemptNumber
                }),
                OccurredAtUtc = now,
                RecordedAtUtc = now
            });
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return EngineServiceResult<int>.Success(toAttach.Count);
    }

    public async Task<int> CleanupExpiredTemporaryAsync(
        DateTimeOffset? asOfUtc = null,
        CancellationToken cancellationToken = default)
    {
        var now = asOfUtc ?? DateTimeOffset.UtcNow;
        var expired = await dbContext.WorkflowAttachments
            .Where(a => a.Status == AttachmentStatus.Temporary
                        && a.WorkflowInstanceId == null
                        && !a.IsDeleted
                        && a.ExpiresAtUtc != null
                        && a.ExpiresAtUtc < now)
            .ToListAsync(cancellationToken);

        if (expired.Count == 0)
        {
            return 0;
        }

        foreach (var item in expired)
        {
            await storage.DeleteIfExistsAsync(item.StoredFileName, cancellationToken);
            item.Status = AttachmentStatus.Deleted;
            item.IsDeleted = true;
            item.RemovedAtUtc = now;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Cleaned up {Count} expired temporary upload(s).", expired.Count);
        return expired.Count;
    }

    private async Task<AccessCheck> CanViewInstanceAsync(Guid instanceId, Guid actorUserId, string actorRole, CancellationToken ct)
    {
        var info = await dbContext.WorkflowInstances
            .AsNoTracking()
            .Where(i => i.Id == instanceId)
            .Select(i => new
            {
                i.StartedByUserId,
                Tasks = i.HumanTasks.Select(t => new { t.AssignedToUserId, t.CompletedByUserId, t.AssignedRoleId }).ToList()
            })
            .FirstOrDefaultAsync(ct);

        if (info is null) return AccessCheck.NotFound;
        if (string.Equals(actorRole, SystemRoles.Admin, StringComparison.OrdinalIgnoreCase)) return AccessCheck.Allowed;
        if (info.StartedByUserId == actorUserId) return AccessCheck.Allowed;
        if (!string.Equals(actorRole, SystemRoles.Approver, StringComparison.OrdinalIgnoreCase)) return AccessCheck.Forbidden;

        var roleId = await dbContext.Users.AsNoTracking().Where(u => u.Id == actorUserId).Select(u => (Guid?)u.RoleId).FirstOrDefaultAsync(ct);
        var hasTaskAccess = info.Tasks.Any(t =>
            t.AssignedToUserId == actorUserId ||
            t.CompletedByUserId == actorUserId ||
            (t.AssignedToUserId is null && roleId.HasValue && t.AssignedRoleId == roleId.Value));

        return hasTaskAccess ? AccessCheck.Allowed : AccessCheck.Forbidden;
    }

    private static AttachmentDto MapDto(WorkflowAttachment a, string email) => new(
        a.Id,
        a.WorkflowInstanceId,
        a.FieldKey,
        a.OriginalFileName,
        a.ContentType,
        a.FileExtension,
        a.SizeBytes,
        a.Sha256Hash,
        a.UploadedByUserId,
        email,
        a.RevisionAttemptNumber,
        a.Status,
        a.CreatedAtUtc,
        a.AttachedAtUtc,
        a.RemovedAtUtc);

    private enum AccessCheck { NotFound, Forbidden, Allowed }
}

public sealed class AttachmentCleanupHostedService(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    IOptions<AttachmentOptions> options,
    ILogger<AttachmentCleanupHostedService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var intervalMinutes = options.Value.CleanupIntervalMinutes > 0 ? options.Value.CleanupIntervalMinutes : 60;
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(intervalMinutes));

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (!await timer.WaitForNextTickAsync(stoppingToken)) break;

                var hasConnectionString = !string.IsNullOrWhiteSpace(configuration.GetConnectionString("DefaultConnection"))
                    || !string.IsNullOrWhiteSpace(configuration["MSSQL_SA_PASSWORD"]);
                if (!hasConnectionString) continue;

                using var scope = scopeFactory.CreateScope();
                var service = scope.ServiceProvider.GetRequiredService<IAttachmentService>();
                await service.CleanupExpiredTemporaryAsync(cancellationToken: stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Unhandled error during temporary attachment cleanup cycle.");
            }
        }
    }
}
