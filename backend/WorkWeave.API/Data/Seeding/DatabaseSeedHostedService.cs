using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using WorkWeave.API.Auth;
using WorkWeave.API.Domain.Constants;
using WorkWeave.API.Domain.Entities;

namespace WorkWeave.API.Data.Seeding;

public class DatabaseSeedHostedService(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    IOptions<SeedAdminOptions> seedAdminOptions,
    ILogger<DatabaseSeedHostedService> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var hasConnectionString = !string.IsNullOrWhiteSpace(configuration.GetConnectionString("DefaultConnection"))
            || !string.IsNullOrWhiteSpace(configuration["MSSQL_SA_PASSWORD"]);

        if (!hasConnectionString)
        {
            logger.LogWarning("Database seeding skipped because SQL Server connection string is not configured.");
            return;
        }

        using var scope = scopeFactory.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<WorkWeaveDbContext>();
        var passwordHasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher<User>>();

        try
        {
            await SeedRolesAsync(dbContext, cancellationToken);
            await SeedInitialAdminAsync(dbContext, passwordHasher, cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Database role/admin seeding failed during startup.");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private async Task SeedRolesAsync(WorkWeaveDbContext dbContext, CancellationToken cancellationToken)
    {
        var existingRoleNames = await dbContext.Roles
            .Select(r => r.Name)
            .ToListAsync(cancellationToken);

        var existingSet = new HashSet<string>(existingRoleNames, StringComparer.OrdinalIgnoreCase);
        var added = 0;

        foreach (var (name, description) in SystemRoles.All)
        {
            if (existingSet.Contains(name))
            {
                continue;
            }

            dbContext.Roles.Add(new Role
            {
                Name = name,
                Description = description,
                IsSystemRole = true,
                CreatedAtUtc = DateTimeOffset.UtcNow
            });
            added++;
        }

        if (added > 0)
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            logger.LogInformation("Seeded {Count} system role(s).", added);
        }
    }

    private async Task SeedInitialAdminAsync(
        WorkWeaveDbContext dbContext,
        IPasswordHasher<User> passwordHasher,
        CancellationToken cancellationToken)
    {
        var options = seedAdminOptions.Value;

        if (string.IsNullOrWhiteSpace(options.Email) || string.IsNullOrWhiteSpace(options.Password))
        {
            logger.LogWarning(
                "Initial Admin seeding skipped because SeedAdmin__Email or SeedAdmin__Password is not configured.");
            return;
        }

        if (options.Password.Length < 8)
        {
            logger.LogWarning(
                "Initial Admin seeding skipped because SeedAdmin__Password must be at least 8 characters.");
            return;
        }

        var normalizedEmail = options.Email.Trim().ToLowerInvariant();
        var adminExists = await dbContext.Users
            .AnyAsync(u => u.Email == normalizedEmail, cancellationToken);

        if (adminExists)
        {
            return;
        }

        var adminRole = await dbContext.Roles
            .FirstOrDefaultAsync(r => r.Name == SystemRoles.Admin, cancellationToken);

        if (adminRole is null)
        {
            logger.LogError("Cannot seed initial Admin account because the Admin role was not found.");
            return;
        }

        var adminUser = new User
        {
            RoleId = adminRole.Id,
            Email = normalizedEmail,
            FullName = string.IsNullOrWhiteSpace(options.FullName)
                ? "WorkWeave Administrator"
                : options.FullName.Trim(),
            Department = string.IsNullOrWhiteSpace(options.Department)
                ? null
                : options.Department.Trim(),
            IsActive = true,
            CreatedAtUtc = DateTimeOffset.UtcNow
        };

        adminUser.PasswordHash = passwordHasher.HashPassword(adminUser, options.Password);

        dbContext.Users.Add(adminUser);
        await dbContext.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Seeded initial Admin account for {Email}.", normalizedEmail);
    }
}
