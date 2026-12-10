namespace WorkWeave.API.Workflows.Ai;

public static class WeaveAiProviders
{
    public const string Gemini = "Gemini";
    public const string Ollama = "Ollama";
    public const string LocalHeuristic = "LocalHeuristic";
}

public class WeaveAiOptions
{
    public const string SectionName = "WeaveAi";

    public string Provider { get; set; } = WeaveAiProviders.LocalHeuristic;

    public string? Endpoint { get; set; }

    public string? ApiKey { get; set; }

    public string? Model { get; set; }

    public int TimeoutSeconds { get; set; } = 30;

    public bool AllowLocalFallback { get; set; }
}
