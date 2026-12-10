namespace WorkWeave.API.Workflows.Engine;

public class WorkflowEngineOptions
{
    public const string SectionName = "WorkflowEngine";

    public int MaxStepsPerExecution { get; set; } = 50;
}
