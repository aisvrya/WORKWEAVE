using Microsoft.Extensions.Options;

namespace WorkWeave.API.Workflows.Sla;

public class SlaMonitorHostedService(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    IOptions<SlaMonitorOptions> options,
    ILogger<SlaMonitorHostedService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        if (!settings.Enabled)
        {
            logger.LogInformation("SLA monitoring background service is disabled.");
            return;
        }

        var intervalSeconds = settings.PollingIntervalSeconds > 0
            ? settings.PollingIntervalSeconds
            : 30;

        logger.LogInformation(
            "SLA monitoring background service started with {IntervalSeconds}s polling interval.",
            intervalSeconds);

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
                    var slaService = scope.ServiceProvider.GetRequiredService<ISlaMonitorService>();
                    var processed = await slaService.ProcessOverdueTasksAsync(cancellationToken: stoppingToken);
                    if (processed > 0)
                    {
                        logger.LogInformation("SLA monitor processed {Count} overdue task(s).", processed);
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Unhandled error during SLA monitoring polling cycle.");
            }

            try
            {
                if (!await timer.WaitForNextTickAsync(stoppingToken))
                {
                    break;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }
}
