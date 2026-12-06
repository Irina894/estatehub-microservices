using System.Security.Claims;
using Auth.Api.Contracts;
using Auth.Api.Models;
using Auth.Api.Options;
using Auth.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Auth.Api.Controllers;

[ApiController]
[Route("auth")]
public class AuthController(
    UserManager<ApplicationUser> users,
    SignInManager<ApplicationUser> signIn,
    IJwtTokenService jwt,
    IRefreshTokenService refreshTokens,
    IAuthEmailService email,
    IOptions<JwtSettings> options) : ControllerBase
{
    private const string RefreshCookie = "refreshToken";
    private readonly JwtSettings _settings = options.Value;

    private string? CurrentUserId => User.FindFirstValue("sub");
    private string? ClientIp => HttpContext.Connection.RemoteIpAddress?.ToString();

    /// <summary>Реєстрація: роль User автоматично, лист із токеном підтвердження email (mock - у лог).</summary>
    [HttpPost("register"), AllowAnonymous]
    public async Task<IActionResult> Register(RegisterRequest request)
    {
        var user = new ApplicationUser { UserName = request.Username, Email = request.Email };
        var created = await users.CreateAsync(user, request.Password);
        if (!created.Succeeded) return IdentityProblem(created);

        await users.AddToRoleAsync(user, Roles.User);

        var token = await users.GenerateEmailConfirmationTokenAsync(user);
        await email.SendEmailConfirmationAsync(user, token);

        return StatusCode(StatusCodes.Status201Created, new
        {
            user.Id,
            user.UserName,
            user.Email,
            message = "Користувача створено. Підтвердіть email за токеном із листа.",
        });
    }

    /// <summary>Login: access token у тілі, refresh token у HttpOnly cookie. Непідтверджений email - 403.</summary>
    [HttpPost("login"), AllowAnonymous]
    public async Task<IActionResult> Login(LoginRequest request)
    {
        var user = await users.FindByNameAsync(request.UsernameOrEmail)
                   ?? await users.FindByEmailAsync(request.UsernameOrEmail);
        if (user is null) return Problem("Невірний логін або пароль", statusCode: StatusCodes.Status401Unauthorized);

        // lockoutOnFailure: після 5 невдалих спроб акаунт блокується; RequireConfirmedEmail дає IsNotAllowed
        var result = await signIn.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true);
        if (result.IsLockedOut) return Problem("Акаунт тимчасово заблоковано через невдалі спроби входу", statusCode: StatusCodes.Status423Locked);
        if (result.IsNotAllowed) return Problem("Email не підтверджено", statusCode: StatusCodes.Status403Forbidden);
        if (!result.Succeeded) return Problem("Невірний логін або пароль", statusCode: StatusCodes.Status401Unauthorized);

        return await IssueTokensAsync(user, await refreshTokens.IssueAsync(user.Id, ClientIp));
    }

    /// <summary>Новий access token за refresh token (cookie або тіло) з ротацією: старий refresh відкликається.</summary>
    [HttpPost("refresh-token"), AllowAnonymous]
    public async Task<IActionResult> Refresh([FromBody] TokenRequest? body = null)
    {
        var raw = Request.Cookies[RefreshCookie] ?? body?.RefreshToken;
        if (string.IsNullOrWhiteSpace(raw)) return Problem("Refresh token відсутній", statusCode: StatusCodes.Status401Unauthorized);

        var rotation = await refreshTokens.RotateAsync(raw, ClientIp);
        if (!rotation.Success)
        {
            Response.Cookies.Delete(RefreshCookie, CookieOptions(expires: null));
            return Problem(rotation.Error, statusCode: StatusCodes.Status401Unauthorized);
        }

        var user = await users.FindByIdAsync(rotation.UserId!);
        if (user is null || await users.IsLockedOutAsync(user))
            return Problem("Користувача не знайдено або заблоковано", statusCode: StatusCodes.Status401Unauthorized);

        return await IssueTokensAsync(user, rotation.NewToken!);
    }

    /// <summary>Відкликання refresh token (свого; Admin - будь-якого).</summary>
    [HttpPost("revoke-token"), Authorize]
    public async Task<IActionResult> Revoke([FromBody] TokenRequest? body = null)
    {
        var raw = body?.RefreshToken ?? Request.Cookies[RefreshCookie];
        if (string.IsNullOrWhiteSpace(raw)) return BadRequest(new { error = "Не вказано refresh token" });

        var ok = await refreshTokens.RevokeAsync(raw, CurrentUserId!, User.IsInRole(Roles.Admin), "Revoked by user");
        return ok ? NoContent() : NotFound(new { error = "Токен не знайдено" });
    }

    [HttpPost("logout"), Authorize]
    public async Task<IActionResult> Logout()
    {
        if (Request.Cookies[RefreshCookie] is { Length: > 0 } raw)
            await refreshTokens.RevokeAsync(raw, CurrentUserId!, User.IsInRole(Roles.Admin), "Logout");

        Response.Cookies.Delete(RefreshCookie, CookieOptions(expires: null));
        return NoContent();
    }

    /// <summary>Підтвердження email. Токен одноразовий: після успіху змінюється SecurityStamp і повторно він не спрацює.</summary>
    [HttpPost("verify-email"), AllowAnonymous]
    public async Task<IActionResult> VerifyEmail(VerifyEmailRequest request)
    {
        var user = await users.FindByIdAsync(request.UserId);
        if (user is null) return BadRequest(new { error = "Невірний токен підтвердження" });

        var result = await users.ConfirmEmailAsync(user, request.Token);
        return result.Succeeded ? Ok(new { message = "Email підтверджено" }) : IdentityProblem(result);
    }

    /// <summary>Відповідь завжди однакова, щоб не розкривати, які email зареєстровані.</summary>
    [HttpPost("resend-verification"), AllowAnonymous]
    public async Task<IActionResult> ResendVerification(ResendVerificationRequest request)
    {
        var user = await users.FindByEmailAsync(request.Email);
        if (user is not null && !user.EmailConfirmed)
            await email.SendEmailConfirmationAsync(user, await users.GenerateEmailConfirmationTokenAsync(user));

        return Ok(new { message = "Якщо email зареєстровано й не підтверджено, лист надіслано" });
    }

    [HttpPost("forgot-password"), AllowAnonymous]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordRequest request)
    {
        var user = await users.FindByEmailAsync(request.Email);
        if (user is not null && user.EmailConfirmed)
            await email.SendPasswordResetAsync(user, await users.GeneratePasswordResetTokenAsync(user));

        return Ok(new { message = "Якщо email зареєстровано, лист для скидання пароля надіслано" });
    }

    /// <summary>Скидання пароля за одноразовим токеном; після успіху ВСІ refresh tokens користувача відкликаються.</summary>
    [HttpPost("reset-password"), AllowAnonymous]
    public async Task<IActionResult> ResetPassword(ResetPasswordRequest request)
    {
        var user = await users.FindByEmailAsync(request.Email);
        if (user is null) return BadRequest(new { error = "Невірний токен скидання пароля" });

        var result = await users.ResetPasswordAsync(user, request.Token, request.NewPassword);
        if (!result.Succeeded) return IdentityProblem(result);

        await refreshTokens.RevokeAllAsync(user.Id, "Password reset");
        return Ok(new { message = "Пароль змінено" });
    }

    [HttpPost("change-password"), Authorize]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest request)
    {
        var user = await users.FindByIdAsync(CurrentUserId!);
        if (user is null) return Unauthorized();

        var result = await users.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
        if (!result.Succeeded) return IdentityProblem(result);

        await refreshTokens.RevokeAllAsync(user.Id, "Password changed");
        return Ok(new { message = "Пароль змінено, увійдіть знову на інших пристроях" });
    }

    // ---- допоміжне ----

    private async Task<IActionResult> IssueTokensAsync(ApplicationUser user, string refreshToken)
    {
        var roles = (await users.GetRolesAsync(user)).ToList();
        var access = jwt.GenerateAccessToken(user, roles);

        // HttpOnly: JavaScript не бачить cookie, тож XSS не вкраде refresh token; SameSite=Strict - захист від CSRF
        Response.Cookies.Append(RefreshCookie, refreshToken, CookieOptions(DateTimeOffset.UtcNow.AddDays(_settings.RefreshTokenDays)));

        return Ok(new AuthResponse(access, _settings.AccessTokenMinutes * 60,
            new UserInfo(user.Id, user.UserName!, user.Email, roles)));
    }

    private CookieOptions CookieOptions(DateTimeOffset? expires) => new()
    {
        HttpOnly = true,
        Secure = Request.IsHttps,   // за HTTPS - Secure; у локальній розробці по HTTP cookie інакше не збереглась би
        SameSite = SameSiteMode.Strict,
        Path = "/auth",
        Expires = expires,
    };

    private ObjectResult IdentityProblem(IdentityResult result) =>
        new BadRequestObjectResult(new ValidationProblemDetails(
            result.Errors.GroupBy(e => e.Code).ToDictionary(g => g.Key, g => g.Select(e => e.Description).ToArray())));
}
