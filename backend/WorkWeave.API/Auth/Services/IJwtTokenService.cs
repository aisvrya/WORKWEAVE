using WorkWeave.API.Domain.Entities;

namespace WorkWeave.API.Auth.Services;

public interface IJwtTokenService
{
    (string Token, DateTimeOffset ExpiresAtUtc) GenerateAccessToken(User user);
}
