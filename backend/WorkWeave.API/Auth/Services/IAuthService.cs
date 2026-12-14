using WorkWeave.API.Auth.Models;

namespace WorkWeave.API.Auth.Services;

public enum AuthFailureReason
{
    None = 0,
    InvalidCredentials = 1,
    InactiveAccount = 2,
    ValidationError = 3,
    Conflict = 4,
    NotFound = 5
}

public sealed record AuthResult<T>(
    bool Succeeded,
    T? Data = default,
    AuthFailureReason FailureReason = AuthFailureReason.None,
    string? ErrorMessage = null)
{
    public static AuthResult<T> Success(T data) => new(true, data);
    public static AuthResult<T> Fail(AuthFailureReason reason, string message) => new(false, default, reason, message);
}

public interface IAuthService
{
    Task<AuthResult<LoginResponse>> LoginAsync(LoginRequest request, CancellationToken cancellationToken = default);
    Task<AuthResult<LoginResponse>> RefreshTokenAsync(RefreshTokenRequest request, CancellationToken cancellationToken = default);
    Task LogoutAsync(Guid userId, string? refreshToken = null, CancellationToken cancellationToken = default);
    Task<UserInfoDto?> GetUserByIdAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<UserInfoDto>> GetUsersAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<RoleDto>> GetRolesAsync(CancellationToken cancellationToken = default);
    Task<AuthResult<UserInfoDto>> CreateUserAsync(CreateUserRequest request, CancellationToken cancellationToken = default);
    Task<AuthResult<UserInfoDto>> UpdateUserStatusAsync(Guid userId, bool isActive, Guid actorUserId, CancellationToken cancellationToken = default);
}
