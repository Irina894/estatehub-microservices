using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;

namespace Platform.Security;

public sealed class PermissionRequirement(string permission) : IAuthorizationRequirement
{
    public string Permission { get; } = permission;
}

/// <summary>
/// Рішення "пропустити чи відхилити" приймає сам мікросервіс ЛОКАЛЬНО, лише за claims токена
/// (без звернення до Auth Service, IdentityServer чи Keycloak). Токен може прийти з трьох джерел:
///  1. Keycloak: claim "authorization" (RPT: permissions[].scopes) або "resource_access.&lt;сервіс&gt;-api.roles";
///  2. IdentityServer: claim "scope" (deals.read / deals.write ...) - M2M токени Aggregator і користувачів;
///  3. Auth Service (ASP.NET Identity): ролі Admin / User у claim "role".
/// </summary>
public sealed class PermissionAuthorizationHandler : AuthorizationHandler<PermissionRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        var user = context.User;
        var p = requirement.Permission;

        if (HasKeycloakPermission(user, p) || HasKeycloakClientRole(user, p) || HasScope(user, p) || HasPlatformRole(user, p))
            context.Succeed(requirement);

        return Task.CompletedTask;
    }

    // ---- 1. Keycloak ----

    /// <summary>{"permissions":[{"rsname":"deals-api","scopes":["deals:read", ...]}]} - формат з методички.</summary>
    private static bool HasKeycloakPermission(ClaimsPrincipal user, string permission)
    {
        var raw = user.FindFirst("authorization")?.Value;
        if (string.IsNullOrWhiteSpace(raw)) return false;

        try
        {
            using var doc = JsonDocument.Parse(raw);
            if (!doc.RootElement.TryGetProperty("permissions", out var permissions)) return false;

            return permissions.EnumerateArray()
                .Where(rs => rs.TryGetProperty("scopes", out _))
                .SelectMany(rs => rs.GetProperty("scopes").EnumerateArray())
                .Any(s => s.GetString() == permission);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>{"deals-api":{"roles":["deals:read", ...]}} - client roles, які Keycloak кладе в звичайний access token.</summary>
    private static bool HasKeycloakClientRole(ClaimsPrincipal user, string permission)
    {
        var raw = user.FindFirst("resource_access")?.Value;
        if (string.IsNullOrWhiteSpace(raw)) return false;

        try
        {
            using var doc = JsonDocument.Parse(raw);
            var client = $"{Permissions.ServiceOf(permission)}-api";
            if (!doc.RootElement.TryGetProperty(client, out var entry) ||
                !entry.TryGetProperty("roles", out var roles)) return false;

            return roles.EnumerateArray().Any(r => r.GetString() == permission);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    // ---- 2. IdentityServer ----

    /// <summary>
    /// read -> "&lt;сервіс&gt;.read", будь-яка інша дія -> "&lt;сервіс&gt;.write" (scopes ApiScope у Platform.IdentityServer).
    /// Токен Client Credentials Aggregator має лише *.read, тож створювати/змінювати/видаляти ним не можна.
    /// </summary>
    private static bool HasScope(ClaimsPrincipal user, string permission)
    {
        var service = Permissions.ServiceOf(permission);
        var action = Permissions.ActionOf(permission);
        var needed = $"{service}.{(action == "read" ? "read" : "write")}";

        return user.FindAll("scope")
            .SelectMany(c => c.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Any(s => s == needed);
    }

    // ---- 3. Auth Service (ASP.NET Identity): ролі Admin / User ----

    private static readonly HashSet<string> UserPermissions =
    [
        Permissions.Deals.Read, Permissions.Deals.Create,
        Permissions.Catalog.Read,
        Permissions.Reviews.Read, Permissions.Reviews.Create,
    ];

    private static bool HasPlatformRole(ClaimsPrincipal user, string permission)
    {
        var roles = user.FindAll("role").Concat(user.FindAll(ClaimTypes.Role)).Select(c => c.Value).ToHashSet();

        if (roles.Contains("Admin")) return true;                         // Admin: усе
        return roles.Contains("User") && UserPermissions.Contains(permission); // User: читання й створення, без платежів
    }
}
