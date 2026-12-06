namespace Auth.Api.Models;

/// <summary>
/// Refresh token у БД. Сам токен не зберігається, лише його SHA-256: витік БД не дає змоги ним скористатися.
/// Ротація: при оновленні старий отримує RevokedAt + ReplacedByTokenHash, створюється новий.
/// </summary>
public class RefreshToken
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string UserId { get; set; } = default!;
    public ApplicationUser? User { get; set; }

    public string TokenHash { get; set; } = default!;
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? RevokedAt { get; set; }
    public string? ReplacedByTokenHash { get; set; }
    public string? RevokedReason { get; set; }
    public string? CreatedByIp { get; set; }

    public bool IsRevoked => RevokedAt is not null;
    public bool IsExpired(DateTime utcNow) => utcNow >= ExpiresAt;
    public bool IsActive(DateTime utcNow) => !IsRevoked && !IsExpired(utcNow);
}
