namespace WorkWeave.API.Workflows.Sla;

public class SlaMonitorOptions
{
    public const string SectionName = "SlaMonitor";

    public bool Enabled { get; set; } = true;
    public int PollingIntervalSeconds { get; set; } = 30;
}
