using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using WorkWeave.API.Auth.Models;
using WorkWeave.API.Data;
using WorkWeave.API.Domain.Entities;

namespace WorkWeave.API.Auth.Services;

public class AuthService(
    WorkWeaveDbContext dbContext,
    IPasswordHasher<User> passwordHasher,
    IJwtTokenService jwtTokenService,
    ILogger<AuthService> logger,
    IOptions<JwtOptions>? jwtOptions = null) : IAuthService
{
    private readonly int _refreshTokenExpirationDays =
        jwtOptions?.Value.RefreshTokenExpirationDays > 0 ? jwtOptions.Value.RefreshTokenExpirationDays : 7;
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

        var (refreshToken, refreshExpiresAtUtc) = IssueRefreshTokenEntity(user.Id, now);

        await dbContext.SaveChangesAsync(cancellationToken);

        var (token, expiresAtUtc) = jwtTokenService.GenerateAccessToken(user);

        logger.LogInformation("User {UserId} signed in with role {Role}.", user.Id, user.Role.Name);

        return AuthResult<LoginResponse>.Success(new LoginResponse(
            AccessToken: token,
            TokenType: "Bearer",
            ExpiresAtUtc: expiresAtUtc,
            User: MapToDto(user),
            RefreshToken: refreshToken,
            RefreshTokenExpiresAtUtc: refreshExpiresAtUtc));
    }

    public async Task<AuthResult<LoginResponse>> RefreshTokenAsync(
        RefreshTokenRequest request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.RefreshToken))
        {
            return AuthResult<LoginResponse>.Fail(AuthFailureReason.InvalidCredentials, "Refresh token is invalid.");
        }

        var now = DateTimeOffset.UtcNow;
        var tokenHash = HashRefreshToken(request.RefreshToken.Trim());

        var storedToken = await dbContext.RefreshTokens
            .Include(t => t.User)
                .ThenInclude(u => u.Role)
            .FirstOrDefaultAsync(t => t.TokenHash == tokenHash, cancellationToken);

        if (storedToken is null)
        {
            logger.LogWarning("Rejected unrecognized refresh token.");
            return AuthResult<LoginResponse>.Fail(AuthFailureReason.InvalidCredentials, "Refresh token is invalid.");
        }

        var user = storedToken.User;
        if (!user.IsActive)
        {
            await RevokeAllActiveRefreshTokensAsync(user.Id, now, "Account inactive", cancellationToken);
            await dbContext.SaveChangesAsync(cancellationToken);
            logger.LogWarning("Rejected refresh token for inactive user {UserId}.", user.Id);
            return AuthResult<LoginResponse>.Fail(AuthFailureReason.InactiveAccount, "User account is inactive.");
        }

        if (storedToken.RevokedAtUtc.HasValue)
        {
            // Reuse of an already-rotated/revoked token triggers family revocation.
            await RevokeAllActiveRefreshTokensAsync(user.Id, now, "Refresh token reuse detected", cancellationToken);
            await dbContext.SaveChangesAsync(cancellationToken);
            logger.LogWarning("Detected refresh token reuse for user {UserId}; active sessions revoked.", user.Id);
            return AuthResult<LoginResponse>.Fail(AuthFailureReason.InvalidCredentials, "Refresh token has been revoked.");
        }

        if (storedToken.ExpiresAtUtc <= now)
        {
            storedToken.RevokedAtUtc = now;
            storedToken.RevocationReason = "Expired";
            await dbContext.SaveChangesAsync(cancellationToken);
            return AuthResult<LoginResponse>.Fail(AuthFailureReason.InvalidCredentials, "Refresh token has expired.");
        }

        var (newRefreshToken, newRefreshExpiresAtUtc, newTokenHash) = CreateRefreshTokenEntity(user.Id, now);
        storedToken.RevokedAtUtc = now;
        storedToken.ReplacedByTokenHash = newTokenHash;
        storedToken.RevocationReason = "Rotated";

        await dbContext.SaveChangesAsync(cancellationToken);

        var (accessToken, accessExpiresAtUtc) = jwtTokenService.GenerateAccessToken(user);
        logger.LogInformation("Rotated refresh token for user {UserId}.", user.Id);

        return AuthResult<LoginResponse>.Success(new LoginResponse(
            AccessToken: accessToken,
            TokenType: "Bearer",
            ExpiresAtUtc: accessExpiresAtUtc,
            User: MapToDto(user),
            RefreshToken: newRefreshToken,
            RefreshTokenExpiresAtUtc: newRefreshExpiresAtUtc));
    }

    public async Task LogoutAsync(Guid userId, string? refreshToken = null, CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;

        if (!string.IsNullOrWhiteSpace(refreshToken))
        {
            var tokenHash = HashRefreshToken(refreshToken.Trim());
            var token = await dbContext.RefreshTokens
                .FirstOrDefaultAsync(t => t.UserId == userId && t.TokenHash == tokenHash && t.RevokedAtUtc == null, cancellationToken);

            if (token is not null)
            {
                token.RevokedAtUtc = now;
                token.RevocationReason = "User logout";
                await dbContext.SaveChangesAsync(cancellationToken);
                logger.LogInformation("Revoked refresh token on logout for user {UserId}.", userId);
            }
            return;
        }

        var revokedCount = await RevokeAllActiveRefreshTokensAsync(userId, now, "User logout all sessions", cancellationToken);
        if (revokedCount > 0)
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            logger.LogInformation("Revoked {Count} active refresh tokens on logout for user {UserId}.", revokedCount, userId);
        }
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

        if (!isActive)
        {
            await RevokeAllActiveRefreshTokensAsync(user.Id, user.UpdatedAtUtc.Value, "Account deactivated", cancellationToken);
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Updated active status for user {UserId} to {IsActive}.", user.Id, isActive);

        return AuthResult<UserInfoDto>.Success(MapToDto(user));
    }

    private (string RawToken, DateTimeOffset ExpiresAtUtc) IssueRefreshTokenEntity(Guid userId, DateTimeOffset nowUtc)
    {
        var (raw, expires, _) = CreateRefreshTokenEntity(userId, nowUtc);
        return (raw, expires);
    }

    private (string RawToken, DateTimeOffset ExpiresAtUtc, string TokenHash) CreateRefreshTokenEntity(Guid userId, DateTimeOffset nowUtc)
    {
        var bytes = RandomNumberGenerator.GetBytes(64);
        var rawToken = Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var tokenHash = HashRefreshToken(rawToken);
        var expiresAtUtc = nowUtc.AddDays(_refreshTokenExpirationDays);

        dbContext.RefreshTokens.Add(new RefreshToken
        {
            UserId = userId,
            TokenHash = tokenHash,
            CreatedAtUtc = nowUtc,
            ExpiresAtUtc = expiresAtUtc
        });

        return (rawToken, expiresAtUtc, tokenHash);
    }

    private async Task<int> RevokeAllActiveRefreshTokensAsync(
        Guid userId,
        DateTimeOffset nowUtc,
        string reason,
        CancellationToken cancellationToken)
    {
        var activeTokens = await dbContext.RefreshTokens
            .Where(t => t.UserId == userId && t.RevokedAtUtc == null)
            .ToListAsync(cancellationToken);

        foreach (var token in activeTokens)
        {
            token.RevokedAtUtc = nowUtc;
            token.RevocationReason = reason;
        }

        return activeTokens.Count;
    }

    public static string HashRefreshToken(string rawToken)
    {
        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(rawToken));
        return Convert.ToHexStringLower(hashBytes);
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
