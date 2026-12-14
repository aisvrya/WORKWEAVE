namespace WorkWeave.API.Workflows.Attachments;

public class AttachmentOptions
{
    public const string SectionName = "Attachments";

    public string StorageRootPath { get; set; } = "./storage/attachments";
    public long MaxFileSizeBytes { get; set; } = 10 * 1024 * 1024;
    public int MaxFilesPerRequest { get; set; } = 5;
    public string[] AllowedExtensions { get; set; } = [".pdf", ".png", ".jpg", ".jpeg", ".docx"];
    public int TempUploadExpirationHours { get; set; } = 24;
    public int CleanupIntervalMinutes { get; set; } = 60;
}
