using Auth.Api.Data;
using Auth.Api.Models;
using Auth.Api.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Auth.Api.Services;

public sealed record RotationResult(bool Success, string? UserId, string? NewToken, string? Error);

public interface IRefreshTokenService
{
    Task<string> IssueAsync(string userId, string? ip, CancellationToken ct = default);
    Task<RotationResult> RotateAsync(string rawToken, string? ip, CancellationToken ct = default);
    Task<bool> RevokeAsync(string rawToken, string requesterId, bool requesterIsAdmin, string reason, CancellationToken ct = default);
    Task RevokeAllAsync(string userId, string reason, CancellationToken ct = default);
}

public sealed class RefreshTokenService(
    ApplicationDbContext db, IJwtTokenService jwt, IOptions<JwtSettings> options) : IRefreshTokenService
{
    private readonly JwtSettings _settings = options.Value;

    public async Task<string> IssueAsync(string userId, string? ip, CancellationToken ct = default)
    {
        var generated = jwt.GenerateRefreshToken();
        db.RefreshTokens.Add(NewEntity(userId, generated.TokenHash, ip));
        await db.SaveChangesAsync(ct);
        return generated.Token;
    }

    /// <summary>
    /// Ротація: старий токен відкликається і прив'язується до нового (ReplacedByTokenHash), створюється новий.
    /// Якщо надійшов ВЖЕ відкликаний токен - його, імовірно, вкрали й спробували використати двічі:
    /// відкликаємо всі активні токени користувача, щоб зловмисник і власник перелогінилися.
    /// </summary>
    public async Task<RotationResult> RotateAsync(string rawToken, string? ip, CancellationToken ct = default)
    {
        var hash = JwtTokenService.Hash(rawToken);
        var stored = await db.RefreshTokens.SingleOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (stored is null) return new(false, null, null, "Invalid refresh token");

        var now = DateTime.UtcNow;
        if (stored.IsRevoked)
        {
            await RevokeAllAsync(stored.UserId, "Reuse of a revoked refresh token detected", ct);
            return new(false, null, null, "Refresh token was already used");
        }
        if (stored.IsExpired(now)) return new(false, null, null, "Refresh token expired");

        var next = jwt.GenerateRefreshToken();
        stored.RevokedAt = now;
        stored.RevokedReason = "Rotated";
        stored.ReplacedByTokenHash = next.TokenHash;
        db.RefreshTokens.Add(NewEntity(stored.UserId, next.TokenHash, ip));
        await db.SaveChangesAsync(ct);

        return new(true, stored.UserId, next.Token, null);
    }

    public async Task<bool> RevokeAsync(string rawToken, string requesterId, bool requesterIsAdmin, string reason, CancellationToken ct = default)
    {
        var hash = JwtTokenService.Hash(rawToken);
        var stored = await db.RefreshTokens.SingleOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (stored is null || (stored.UserId != requesterId && !requesterIsAdmin)) return false;   // чужі токени не відкликаємо
        if (stored.IsRevoked) return true;

        stored.RevokedAt = DateTime.UtcNow;
        stored.RevokedReason = reason;
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task RevokeAllAsync(string userId, string reason, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var active = await db.RefreshTokens
            .Where(t => t.UserId == userId && t.RevokedAt == null && t.ExpiresAt > now)
            .ToListAsync(ct);

        foreach (var t in active)
        {
            t.RevokedAt = now;
            t.RevokedReason = reason;
        }
        await db.SaveChangesAsync(ct);
    }

    private RefreshToken NewEntity(string userId, string hash, string? ip)
    {
        var now = DateTime.UtcNow;
        return new RefreshToken
        {
            UserId = userId,
            TokenHash = hash,
            CreatedAt = now,
            ExpiresAt = now.AddDays(_settings.RefreshTokenDays),
            CreatedByIp = ip,
        };
    }
}
