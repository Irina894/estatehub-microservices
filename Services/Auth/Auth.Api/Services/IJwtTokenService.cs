using System.Security.Claims;
using Auth.Api.Models;

namespace Auth.Api.Services;

/// <summary>Згенерований refresh token: <see cref="Token"/> віддаємо клієнту (cookie), у БД зберігаємо лише <see cref="TokenHash"/>.</summary>
public sealed record GeneratedRefreshToken(string Token, string TokenHash);

public interface IJwtTokenService
{
    string GenerateAccessToken(ApplicationUser user, IEnumerable<string> roles);
    GeneratedRefreshToken GenerateRefreshToken();
    ClaimsPrincipal? ValidateToken(string token);
}
