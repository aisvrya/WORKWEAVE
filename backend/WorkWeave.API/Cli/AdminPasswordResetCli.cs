using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using WorkWeave.API.Data;
using WorkWeave.API.Domain.Constants;
using WorkWeave.API.Domain.Entities;

namespace WorkWeave.API.Cli;

public static class AdminPasswordResetCli
{
    private const string TargetAdminEmail = "admin@workweave.local";
    private const int MinPasswordLength = 8;
    private const int MaxPasswordLength = 128;

    public static async Task<int> RunAsync(IServiceProvider services, CancellationToken cancellationToken = default)
    {
        if (Console.IsInputRedirected)
        {
            Console.Error.WriteLine("Error: An interactive terminal is required to enter the password securely.");
            return 1;
        }

        using var scope = services.CreateScope();
        var configuration = scope.ServiceProvider.GetRequiredService<IConfiguration>();

        var hasConnectionString = !string.IsNullOrWhiteSpace(configuration.GetConnectionString("DefaultConnection"))
            || !string.IsNullOrWhiteSpace(configuration["MSSQL_SA_PASSWORD"]);

        if (!hasConnectionString)
        {
            Console.Error.WriteLine(
                "Error: SQL Server connection string is not configured. Set ConnectionStrings__DefaultConnection or MSSQL_SA_PASSWORD.");
            return 1;
        }

        var dbContext = scope.ServiceProvider.GetRequiredService<WorkWeaveDbContext>();
        var passwordHasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher<User>>();

        User? adminUser;
        try
        {
            adminUser = await dbContext.Users
                .Include(u => u.Role)
                .FirstOrDefaultAsync(u => u.Email == TargetAdminEmail, cancellationToken);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Error: Failed to connect to SQL Server ({ex.GetType().Name}): {ex.Message}");
            return 1;
        }

        if (adminUser is null)
        {
            Console.Error.WriteLine($"Error: Admin user '{TargetAdminEmail}' was not found in the database.");
            return 1;
        }

        if (!string.Equals(adminUser.Role.Name, SystemRoles.Admin, StringComparison.OrdinalIgnoreCase))
        {
            Console.Error.WriteLine($"Error: User '{TargetAdminEmail}' does not have the '{SystemRoles.Admin}' role.");
            return 1;
        }

        Console.Write($"Enter new password for {TargetAdminEmail}: ");
        var newPassword = ReadMaskedPassword();
        if (newPassword is null)
        {
            Console.Error.WriteLine("Operation cancelled.");
            return 1;
        }

        if (string.IsNullOrWhiteSpace(newPassword) || newPassword.Length < MinPasswordLength)
        {
            Console.Error.WriteLine($"Error: Password must be at least {MinPasswordLength} characters long.");
            return 1;
        }

        if (newPassword.Length > MaxPasswordLength)
        {
            Console.Error.WriteLine($"Error: Password must not exceed {MaxPasswordLength} characters.");
            return 1;
        }

        Console.Write("Confirm new password: ");
        var confirmPassword = ReadMaskedPassword();
        if (confirmPassword is null)
        {
            Console.Error.WriteLine("Operation cancelled.");
            return 1;
        }

        if (!string.Equals(newPassword, confirmPassword, StringComparison.Ordinal))
        {
            Console.Error.WriteLine("Error: Passwords do not match.");
            return 1;
        }

        try
        {
            adminUser.PasswordHash = passwordHasher.HashPassword(adminUser, newPassword);
            adminUser.UpdatedAtUtc = DateTimeOffset.UtcNow;
            await dbContext.SaveChangesAsync(cancellationToken);

            Console.WriteLine($"Password updated successfully for {TargetAdminEmail}.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Error: Failed to update password ({ex.GetType().Name}): {ex.Message}");
            return 1;
        }
    }

    private static string? ReadMaskedPassword()
    {
        var buffer = new StringBuilder();

        while (true)
        {
            var key = Console.ReadKey(intercept: true);

            if (key.Key == ConsoleKey.Enter)
            {
                Console.WriteLine();
                return buffer.ToString();
            }

            if (key.Key == ConsoleKey.Escape)
            {
                Console.WriteLine();
                return null;
            }

            if (key.Key == ConsoleKey.Backspace)
            {
                if (buffer.Length > 0)
                {
                    buffer.Remove(buffer.Length - 1, 1);
                }

                continue;
            }

            if (!char.IsControl(key.KeyChar))
            {
                buffer.Append(key.KeyChar);
            }
        }
    }
}
