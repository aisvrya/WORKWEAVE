namespace WorkWeave.API.Workflows.Sla;

public interface ISlaMonitorService
{
    Task<int> ProcessOverdueTasksAsync(
        DateTimeOffset? asOfUtc = null,
        CancellationToken cancellationToken = default);
}
