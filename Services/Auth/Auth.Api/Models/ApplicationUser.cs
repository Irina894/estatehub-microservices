using Microsoft.AspNetCore.Identity;

namespace Auth.Api.Models;

/// <summary>Користувач платформи: стандартні поля IdentityUser + дата реєстрації.</summary>
public class ApplicationUser : IdentityUser
{
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
