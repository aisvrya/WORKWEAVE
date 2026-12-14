namespace WorkWeave.API.Workflows.Notifications;

public class NotificationOptions
{
    public const string SectionName = "Notifications";

    public bool Enabled { get; set; }
    public string SmtpHost { get; set; } = string.Empty;
    public int SmtpPort { get; set; } = 1025;
    public bool UseSsl { get; set; }
    public bool UseStartTls { get; set; }
    public string Username { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string SenderEmail { get; set; } = "no-reply@workweave.local";
    public string SenderName { get; set; } = "WORKWEAVE Workflow Platform";
    public int WorkerIntervalSeconds { get; set; } = 10;
    public int BatchSize { get; set; } = 25;
    public int MaxRetries { get; set; } = 3;
    public int UpcomingSlaWarningMinutes { get; set; } = 60;
}
