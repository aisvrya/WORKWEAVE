namespace WorkWeave.API.Workflows.Analytics;

public class AnalyticsOptions
{
    public const string SectionName = "Analytics";

    public int MaxInstancesForPathAnalysis { get; set; } = 500;
    public int MaxExecutionPathsReturned { get; set; } = 10;
    public int UpcomingSlaWarningMinutes { get; set; } = 60;
}
