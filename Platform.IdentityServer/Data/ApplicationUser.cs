using Microsoft.AspNetCore.Identity;

namespace Platform.IdentityServer.Data;

/// <summary>Користувач IdentityServer (власна БД IdentityServerDb, окрема від Auth Service з Ч.1).</summary>
public class ApplicationUser : IdentityUser
{
}
