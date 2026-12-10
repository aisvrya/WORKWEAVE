namespace WorkWeave.API.Domain.Constants;

public static class SystemRoles
{
    public const string Admin = "Admin";
    public const string Employee = "Employee";
    public const string Approver = "Approver";

    public static readonly IReadOnlyList<(string Name, string Description)> All =
    [
        (Admin, "System administrator with full access to users, workflow definitions, and governance."),
        (Employee, "Standard employee who can initiate workflows and track assigned requests."),
        (Approver, "Designated reviewer who can approve or reject workflow human tasks.")
    ];
}

public static class AuthorizationPolicies
{
    public const string AdminOnly = "AdminOnly";
    public const string EmployeeOnly = "EmployeeOnly";
    public const string ApproverOnly = "ApproverOnly";
    public const string ApproverOrAdmin = "ApproverOrAdmin";
    public const string AuthenticatedUser = "AuthenticatedUser";
}
