using System.ComponentModel.DataAnnotations;

namespace WorkWeave.API.Auth.Models;

public record LoginRequest(
    [param: Required, EmailAddress, MaxLength(256)] string Email,
    [param: Required, MinLength(1), MaxLength(256)] string Password
);

public record LoginResponse(
    string AccessToken,
    string TokenType,
    DateTimeOffset ExpiresAtUtc,
    UserInfoDto User,
    string? RefreshToken = null,
    DateTimeOffset? RefreshTokenExpiresAtUtc = null
);

public record RefreshTokenRequest(
    [param: Required, MinLength(16), MaxLength(512)] string RefreshToken
);

public record LogoutRequest(
    [param: MaxLength(512)] string? RefreshToken = null
);

public record UserInfoDto(
    Guid Id,
    string Email,
    string FullName,
    string Role,
    string? Department,
    bool IsActive,
    DateTimeOffset? LastLoginAtUtc
);

public record CreateUserRequest(
    [param: Required, EmailAddress, MaxLength(256)] string Email,
    [param: Required, MaxLength(128)] string FullName,
    [param: Required, MinLength(8), MaxLength(128)] string Password,
    [param: Required, MaxLength(64)] string Role,
    [param: MaxLength(100)] string? Department
);

public record UpdateUserStatusRequest(
    bool IsActive
);

public record RoleDto(
    Guid Id,
    string Name,
    string? Description,
    bool IsSystemRole
);
