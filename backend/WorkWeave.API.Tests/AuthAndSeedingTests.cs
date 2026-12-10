using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using WorkWeave.API.Auth;
using WorkWeave.API.Auth.Models;
using WorkWeave.API.Auth.Services;
using WorkWeave.API.Data;
using WorkWeave.API.Data.Seeding;
using WorkWeave.API.Domain.Constants;
using WorkWeave.API.Domain.Entities;

namespace WorkWeave.API.Tests;

public class AuthAndSeedingTests
{
    [Fact]
    public async Task AuthService_CreateUserLoginAndStatusUpdates_WorkEndToEnd()
    {
        await using var db = await SqliteTestDatabase.CreateAsync();
        var hasher = new PasswordHasher<User>();
        var jwtService = new JwtTokenService(Options.Create(new JwtOptions
        {
            Issuer = "WorkWeave.API",
            Audience = "WorkWeave.Client",
            SigningKey = "TestSigningKeyWithAtLeast32Characters!",
            AccessTokenExpirationMinutes = 45
        }));

        var authService = new AuthService(
            db.DbContext,
            hasher,
            jwtService,
            NullLogger<AuthService>.Instance);

        // 1. Roles query
        var roles = await authService.GetRolesAsync();
        Assert.Equal(3, roles.Count);

        // 2. Create Admin & Employee
        var createAdmin = await authService.CreateUserAsync(new CreateUserRequest(
            "Admin@WorkWeave.Local", "Root Admin", "StrongPass#123", SystemRoles.Admin, "Platform"));
        Assert.True(createAdmin.Succeeded);

        var createEmployee = await authService.CreateUserAsync(new CreateUserRequest(
            "emp@workweave.local", "Test Employee", "StrongPass#123", SystemRoles.Employee, "Ops"));
        Assert.True(createEmployee.Succeeded);

        // Duplicate email & unknown role errors
        var dupEmail = await authService.CreateUserAsync(new CreateUserRequest(
            "emp@workweave.local", "Dup", "StrongPass#123", SystemRoles.Employee, null));
        Assert.Equal(AuthFailureReason.Conflict, dupEmail.FailureReason);

        var badRole = await authService.CreateUserAsync(new CreateUserRequest(
            "other@workweave.local", "Other", "StrongPass#123", "SuperUser", null));
        Assert.Equal(AuthFailureReason.ValidationError, badRole.FailureReason);

        // 3. Login success + JWT claims verification
        var login = await authService.LoginAsync(new LoginRequest("EMP@workweave.local", "StrongPass#123"));
        Assert.True(login.Succeeded);
        Assert.Equal("Bearer", login.Data!.TokenType);

        var parsedJwt = new JwtSecurityTokenHandler().ReadJwtToken(login.Data.AccessToken);
        Assert.Equal("WorkWeave.API", parsedJwt.Issuer);
        Assert.Contains(parsedJwt.Claims, c => c.Type == ClaimTypes.Role && c.Value == SystemRoles.Employee);

        // 4. Invalid login attempts
        var wrongUser = await authService.LoginAsync(new LoginRequest("missing@workweave.local", "StrongPass#123"));
        Assert.Equal(AuthFailureReason.InvalidCredentials, wrongUser.FailureReason);

        var wrongPw = await authService.LoginAsync(new LoginRequest("emp@workweave.local", "WrongPassword!"));
        Assert.Equal(AuthFailureReason.InvalidCredentials, wrongPw.FailureReason);

        // 5. GetUsers & GetUserById
        var users = await authService.GetUsersAsync();
        Assert.Equal(2, users.Count);
        Assert.NotNull(await authService.GetUserByIdAsync(createEmployee.Data!.Id));
        Assert.Null(await authService.GetUserByIdAsync(Guid.NewGuid()));

        // 6. Status update & inactive login block
        var selfDisable = await authService.UpdateUserStatusAsync(createAdmin.Data!.Id, false, createAdmin.Data.Id);
        Assert.Equal(AuthFailureReason.ValidationError, selfDisable.FailureReason);

        var missingUser = await authService.UpdateUserStatusAsync(Guid.NewGuid(), false, createAdmin.Data.Id);
        Assert.Equal(AuthFailureReason.NotFound, missingUser.FailureReason);

        var disableEmp = await authService.UpdateUserStatusAsync(createEmployee.Data.Id, false, createAdmin.Data.Id);
        Assert.True(disableEmp.Succeeded);
        Assert.False(disableEmp.Data!.IsActive);

        var inactiveLogin = await authService.LoginAsync(new LoginRequest("emp@workweave.local", "StrongPass#123"));
        Assert.Equal(AuthFailureReason.InactiveAccount, inactiveLogin.FailureReason);
    }

    [Fact]
    public void JwtTokenService_ShortOrMissingSigningKey_ThrowsInvalidOperationException()
    {
        var jwtService = new JwtTokenService(Options.Create(new JwtOptions
        {
            SigningKey = "too-short"
        }));

        var user = new User
        {
            Id = Guid.NewGuid(),
            Email = "u@test.local",
            FullName = "Test",
            Role = new Role { Name = SystemRoles.Employee }
        };

        Assert.Throws<InvalidOperationException>(() => jwtService.GenerateAccessToken(user));
    }

    [Fact]
    public async Task DatabaseSeedHostedService_SeedsRolesAndAdminIdempotently()
    {
        await using var db = await SqliteTestDatabase.CreateAsync(seedRoles: false);

        var services = new ServiceCollection();
        services.AddScoped<WorkWeaveDbContext>(_ => db.CreateDbContext());
        services.AddSingleton<IPasswordHasher<User>, PasswordHasher<User>>();
        using var provider = services.BuildServiceProvider();

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = "DataSource=:memory:"
            })
            .Build();

        var seedOptions = Options.Create(new SeedAdminOptions
        {
            Email = "admin@workweave.local",
            Password = "SeededAdmin!Pass1",
            FullName = "Seeded Admin",
            Department = "Platform"
        });

        var seeder = new DatabaseSeedHostedService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            config,
            seedOptions,
            NullLogger<DatabaseSeedHostedService>.Instance);

        await seeder.StartAsync(CancellationToken.None);
        await seeder.StartAsync(CancellationToken.None); // idempotent second call
        await seeder.StopAsync(CancellationToken.None);

        Assert.Equal(3, await db.DbContext.Roles.CountAsync());
        var admin = await db.DbContext.Users.FirstOrDefaultAsync(u => u.Email == "admin@workweave.local");
        Assert.NotNull(admin);
    }

    [Fact]
    public async Task DatabaseSeedHostedService_SkipsWhenUnconfiguredOrShortPassword()
    {
        await using var db = await SqliteTestDatabase.CreateAsync(seedRoles: false);
        var services = new ServiceCollection();
        services.AddScoped<WorkWeaveDbContext>(_ => db.CreateDbContext());
        services.AddSingleton<IPasswordHasher<User>, PasswordHasher<User>>();
        using var provider = services.BuildServiceProvider();

        var emptyConfig = new ConfigurationBuilder().Build();
        var seederNoConn = new DatabaseSeedHostedService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            emptyConfig,
            Options.Create(new SeedAdminOptions()),
            NullLogger<DatabaseSeedHostedService>.Instance);
        await seederNoConn.StartAsync(CancellationToken.None);
        Assert.Equal(0, await db.DbContext.Roles.CountAsync());

        var connConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["MSSQL_SA_PASSWORD"] = "x" })
            .Build();
        var seederShortPw = new DatabaseSeedHostedService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            connConfig,
            Options.Create(new SeedAdminOptions { Email = "a@b.c", Password = "short" }),
            NullLogger<DatabaseSeedHostedService>.Instance);
        await seederShortPw.StartAsync(CancellationToken.None);
        Assert.Equal(3, await db.DbContext.Roles.CountAsync());
        Assert.Equal(0, await db.DbContext.Users.CountAsync());
    }
}
