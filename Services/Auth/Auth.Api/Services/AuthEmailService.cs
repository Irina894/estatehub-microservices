using Auth.Api.Models;

namespace Auth.Api.Services;

public interface IAuthEmailService
{
    Task SendEmailConfirmationAsync(ApplicationUser user, string token);
    Task SendPasswordResetAsync(ApplicationUser user, string token);
}

/// <summary>
/// Mock email service для розробки: замість SMTP "надсилає" лист у лог (Aspire Dashboard -> auth-api -> Console).
/// У production замінюється реалізацією з реальним SMTP / SendGrid, інтерфейс лишається.
/// </summary>
public sealed class LoggingAuthEmailService(ILogger<LoggingAuthEmailService> logger) : IAuthEmailService
{
    public Task SendEmailConfirmationAsync(ApplicationUser user, string token)
    {
        logger.LogInformation(
            "[MOCK EMAIL] To: {Email}. Підтвердіть email: POST /auth/verify-email {{\"userId\":\"{UserId}\",\"token\":\"{Token}\"}}",
            user.Email, user.Id, token);
        return Task.CompletedTask;
    }

    public Task SendPasswordResetAsync(ApplicationUser user, string token)
    {
        logger.LogInformation(
            "[MOCK EMAIL] To: {Email}. Скидання пароля: POST /auth/reset-password {{\"email\":\"{Email}\",\"token\":\"{Token}\",\"newPassword\":\"...\"}}",
            user.Email, user.Email, token);
        return Task.CompletedTask;
    }
}
