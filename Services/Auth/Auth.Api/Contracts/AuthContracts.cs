using System.ComponentModel.DataAnnotations;

namespace Auth.Api.Contracts;

public sealed record RegisterRequest(
    [Required, StringLength(50, MinimumLength = 3)] string Username,
    [Required, EmailAddress] string Email,
    [Required] string Password);

public sealed record LoginRequest([Required] string UsernameOrEmail, [Required] string Password);

/// <summary>Тіло для refresh/revoke: токен можна передати й тут (зручно для Postman), основний шлях - HttpOnly cookie.</summary>
public sealed record TokenRequest(string? RefreshToken);

public sealed record VerifyEmailRequest([Required] string UserId, [Required] string Token);

public sealed record ResendVerificationRequest([Required, EmailAddress] string Email);

public sealed record ForgotPasswordRequest([Required, EmailAddress] string Email);

public sealed record ResetPasswordRequest([Required, EmailAddress] string Email, [Required] string Token, [Required] string NewPassword);

public sealed record ChangePasswordRequest([Required] string CurrentPassword, [Required] string NewPassword);

/// <summary>Відповідь login/refresh: access token у тілі, refresh token - лише в HttpOnly cookie.</summary>
public sealed record AuthResponse(string AccessToken, int ExpiresInSeconds, UserInfo User);

public sealed record UserInfo(string Id, string UserName, string? Email, IReadOnlyList<string> Roles);

public sealed record UpdateUserRequest(string? Email, string? PhoneNumber);

public sealed record AssignRoleRequest([Required] string Role);

public sealed record UserDto(string Id, string? UserName, string? Email, bool EmailConfirmed, string? PhoneNumber, DateTime CreatedAt);

public sealed record RefreshTokenDto(
    Guid Id, DateTime CreatedAt, DateTime ExpiresAt, DateTime? RevokedAt, string? RevokedReason, bool IsActive, string? CreatedByIp);
