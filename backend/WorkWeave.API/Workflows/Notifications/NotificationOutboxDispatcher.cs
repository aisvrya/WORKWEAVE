using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using WorkWeave.API.Data;
using WorkWeave.API.Domain.Enums;

namespace WorkWeave.API.Workflows.Notifications;

public interface INotificationOutboxDispatcher
{
    Task<int> DispatchPendingAsync(DateTimeOffset? asOfUtc = null, CancellationToken cancellationToken = default);
}

public sealed class NotificationOutboxDispatcher(
    WorkWeaveDbContext dbContext,
    IEmailSender emailSender,
    IOptions<NotificationOptions> options,
    ILogger<NotificationOutboxDispatcher> logger) : INotificationOutboxDispatcher
{
    public async Task<int> DispatchPendingAsync(
        DateTimeOffset? asOfUtc = null,
        CancellationToken cancellationToken = default)
    {
        var settings = options.Value;
        if (!settings.Enabled)
        {
            return 0;
        }

        var now = asOfUtc ?? DateTimeOffset.UtcNow;
        var batchSize = settings.BatchSize > 0 ? settings.BatchSize : 25;
        var maxRetries = settings.MaxRetries > 0 ? settings.MaxRetries : 3;

        var pending = await dbContext.NotificationOutboxMessages
            .Where(m => m.Status == NotificationDeliveryStatus.Pending
                        && m.NextAttemptAtUtc <= now
                        && m.RetryCount < maxRetries)
            .OrderBy(m => m.NextAttemptAtUtc)
            .ThenBy(m => m.CreatedAtUtc)
            .Take(batchSize)
            .ToListAsync(cancellationToken);

        var sentCount = 0;

        foreach (var item in pending)
        {
            if (cancellationToken.IsCancellationRequested) break;

            try
            {
                await emailSender.SendAsync(
                    new EmailMessage(item.RecipientEmail, item.Subject, item.HtmlBody, item.TextBody),
                    cancellationToken);

                var sentAt = DateTimeOffset.UtcNow;
                item.Status = NotificationDeliveryStatus.Sent;
                item.SentAtUtc = sentAt;
                item.LastError = null;
                item.UpdatedAtUtc = sentAt;
                sentCount++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                var failedAt = DateTimeOffset.UtcNow;
                item.RetryCount += 1;
                item.LastError = SanitizeError(ex);
                item.UpdatedAtUtc = failedAt;

                if (item.RetryCount >= maxRetries)
                {
                    item.Status = NotificationDeliveryStatus.Failed;
                    logger.LogWarning(
                        "Notification outbox message {OutboxId} failed permanently after {Retries} attempts.",
                        item.Id, item.RetryCount);
                }
                else
                {
                    var backoffSeconds = Math.Pow(2, item.RetryCount) * 30;
                    item.NextAttemptAtUtc = failedAt.AddSeconds(backoffSeconds);
                    logger.LogWarning(
                        "Notification outbox message {OutboxId} failed (attempt {Retries}/{MaxRetries}); retry scheduled.",
                        item.Id, item.RetryCount, maxRetries);
                }
            }

            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return sentCount;
    }

    private static string SanitizeError(Exception ex)
    {
        var msg = $"{ex.GetType().Name}: {ex.Message}".Trim();
        return msg.Length > 500 ? msg[..500] : msg;
    }
}

public sealed class NotificationOutboxHostedService(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    IOptions<NotificationOptions> options,
    ILogger<NotificationOutboxHostedService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        if (!settings.Enabled)
        {
            logger.LogInformation("Email notification outbox worker is disabled.");
            return;
        }

        var intervalSeconds = settings.WorkerIntervalSeconds > 0 ? settings.WorkerIntervalSeconds : 10;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(intervalSeconds));

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var hasConnectionString = !string.IsNullOrWhiteSpace(configuration.GetConnectionString("DefaultConnection"))
                    || !string.IsNullOrWhiteSpace(configuration["MSSQL_SA_PASSWORD"]);

                if (hasConnectionString)
                {
                    using var scope = scopeFactory.CreateScope();
                    var notifier = scope.ServiceProvider.GetService<IWorkflowNotificationService>();
                    if (notifier is not null)
                    {
                        await notifier.ReconcileRecentMissedNotificationsAsync(TimeSpan.FromMinutes(15), cancellationToken: stoppingToken);
                    }

                    var dispatcher = scope.ServiceProvider.GetRequiredService<INotificationOutboxDispatcher>();
                    await dispatcher.DispatchPendingAsync(cancellationToken: stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Unhandled error in notification outbox background cycle.");
            }

            try
            {
                if (!await timer.WaitForNextTickAsync(stoppingToken)) break;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }
}
