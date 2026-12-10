using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using WorkWeave.API.Auth.Models;
using WorkWeave.API.Data;
using WorkWeave.API.Domain.Entities;

namespace WorkWeave.API.Auth.Services;

public class AuthService(
    WorkWeaveDbContext dbContext,
    IPasswordHasher<User> passwordHasher,
    IJwtTokenService jwtTokenService,
    ILogger<AuthService> logger) : IAuthService
{
    public async Task<AuthResult<LoginResponse>> LoginAsync(LoginRequest request, CancellationToken cancellationToken = default)
    {
        var normalizedEmail = request.Email.Trim().ToLowerInvariant();

        var user = await dbContext.Users
            .Include(u => u.Role)
            .FirstOrDefaultAsync(u => u.Email == normalizedEmail, cancellationToken);

        if (user is null)
        {
            logger.LogWarning("Authentication failed for unrecognized email.");
            return AuthResult<LoginResponse>.Fail(AuthFailureReason.InvalidCredentials, "Invalid email or password.");
        }

        var verification = passwordHasher.VerifyHashedPassword(user, user.PasswordHash, request.Password);
        if (verification == PasswordVerificationResult.Failed)
        {
            logger.LogWarning("Authentication failed for user {UserId}.", user.Id);
            return AuthResult<LoginResponse>.Fail(AuthFailureReason.InvalidCredentials, "Invalid email or password.");
        }

        if (!user.IsActive)
        {
            logger.LogWarning("Inactive user {UserId} attempted to sign in.", user.Id);
            return AuthResult<LoginResponse>.Fail(AuthFailureReason.InactiveAccount, "User account is inactive.");
        }

        var now = DateTimeOffset.UtcNow;
        if (verification == PasswordVerificationResult.SuccessRehashNeeded)
        {
            user.PasswordHash = passwordHasher.HashPassword(user, request.Password);
            user.UpdatedAtUtc = now;
        }

        user.LastLoginAtUtc = now;
        await dbContext.SaveChangesAsync(cancellationToken);

        var (token, expiresAtUtc) = jwtTokenService.GenerateAccessToken(user);

        logger.LogInformation("User {UserId} signed in with role {Role}.", user.Id, user.Role.Name);

        return AuthResult<LoginResponse>.Success(new LoginResponse(
            AccessToken: token,
            TokenType: "Bearer",
            ExpiresAtUtc: expiresAtUtc,
            User: MapToDto(user)));
    }

    public async Task<UserInfoDto?> GetUserByIdAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var user = await dbContext.Users
            .AsNoTracking()
            .Include(u => u.Role)
            .FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);

        return user is null ? null : MapToDto(user);
    }

    public async Task<IReadOnlyList<UserInfoDto>> GetUsersAsync(CancellationToken cancellationToken = default)
    {
        return await dbContext.Users
            .AsNoTracking()
            .Include(u => u.Role)
            .OrderBy(u => u.FullName)
            .Select(u => new UserInfoDto(
                u.Id,
                u.Email,
                u.FullName,
                u.Role.Name,
                u.Department,
                u.IsActive,
                u.LastLoginAtUtc))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<RoleDto>> GetRolesAsync(CancellationToken cancellationToken = default)
    {
        return await dbContext.Roles
            .AsNoTracking()
            .OrderBy(r => r.Name)
            .Select(r => new RoleDto(r.Id, r.Name, r.Description, r.IsSystemRole))
            .ToListAsync(cancellationToken);
    }

    public async Task<AuthResult<UserInfoDto>> CreateUserAsync(CreateUserRequest request, CancellationToken cancellationToken = default)
    {
        var normalizedEmail = request.Email.Trim().ToLowerInvariant();
        var roleName = request.Role.Trim();

        var existingUser = await dbContext.Users
            .AsNoTracking()
            .AnyAsync(u => u.Email == normalizedEmail, cancellationToken);

        if (existingUser)
        {
            return AuthResult<UserInfoDto>.Fail(AuthFailureReason.Conflict, "A user with this email already exists.");
        }

        var role = await dbContext.Roles
            .FirstOrDefaultAsync(r => r.Name == roleName, cancellationToken);

        if (role is null)
        {
            return AuthResult<UserInfoDto>.Fail(AuthFailureReason.ValidationError, $"Role '{roleName}' does not exist.");
        }

        var now = DateTimeOffset.UtcNow;
        var user = new User
        {
            RoleId = role.Id,
            Role = role,
            Email = normalizedEmail,
            FullName = request.FullName.Trim(),
            Department = string.IsNullOrWhiteSpace(request.Department) ? null : request.Department.Trim(),
            IsActive = true,
            CreatedAtUtc = now
        };

        user.PasswordHash = passwordHasher.HashPassword(user, request.Password);

        dbContext.Users.Add(user);
        await dbContext.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Created user {UserId} with role {Role}.", user.Id, role.Name);

        return AuthResult<UserInfoDto>.Success(MapToDto(user));
    }

    public async Task<AuthResult<UserInfoDto>> UpdateUserStatusAsync(
        Guid userId,
        bool isActive,
        Guid actorUserId,
        CancellationToken cancellationToken = default)
    {
        if (userId == actorUserId && !isActive)
        {
            return AuthResult<UserInfoDto>.Fail(
                AuthFailureReason.ValidationError,
                "Administrators cannot deactivate their own account.");
        }

        var user = await dbContext.Users
            .Include(u => u.Role)
            .FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);

        if (user is null)
        {
            return AuthResult<UserInfoDto>.Fail(AuthFailureReason.NotFound, "User not found.");
        }

        user.IsActive = isActive;
        user.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await dbContext.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Updated active status for user {UserId} to {IsActive}.", user.Id, isActive);

        return AuthResult<UserInfoDto>.Success(MapToDto(user));
    }

    private static UserInfoDto MapToDto(User user) => new(
        user.Id,
        user.Email,
        user.FullName,
        user.Role.Name,
        user.Department,
        user.IsActive,
        user.LastLoginAtUtc);
}
