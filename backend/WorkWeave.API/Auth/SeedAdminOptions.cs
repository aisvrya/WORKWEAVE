namespace WorkWeave.API.Auth;

public class SeedAdminOptions
{
    public const string SectionName = "SeedAdmin";

    public string Email { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string FullName { get; set; } = "WorkWeave Administrator";
    public string? Department { get; set; } = "Platform Administration";
}
