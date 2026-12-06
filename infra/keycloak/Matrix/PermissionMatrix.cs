namespace Keycloak.Infra.Matrix;

/// <summary>Resource Server = мікросервіс; Scopes = permissions, які можна дозволити чи заборонити окремо (таблиця 6).</summary>
public sealed record ResourceServer(string ClientId, string DisplayName, string[] Scopes);

/// <summary>
/// Єдине джерело правди про доступ: звідси будуються scopes, client roles, composite realm roles і permission policies.
/// Рядки "deals:read" збігаються з Platform.Security/Permissions.cs, які перевіряють мікросервіси.
/// Deals = orders-api, Catalog = products-api з методички (назви замінено на домен EstateHub).
/// </summary>
public static class PermissionMatrix
{
    public static readonly ResourceServer[] ResourceServers =
    [
        new("deals-api", "Deals API", ["deals:read", "deals:create", "deals:update", "deals:delete", "deals:approve"]),
        new("catalog-api", "Catalog API", ["catalog:read", "catalog:create", "catalog:update", "catalog:delete", "catalog:publish"]),
        new("reviews-api", "Reviews API", ["reviews:read", "reviews:create", "reviews:delete"]),
        new("payments-api", "Payments API", ["payments:read", "payments:process", "payments:refund"]),
    ];

    private static readonly string[] All = ResourceServers.SelectMany(r => r.Scopes).ToArray();

    /// <summary>Таблиця 7: які scopes отримує роль. payments - лише admin (свідоме рішення: найчутливіший ресурс).</summary>
    public static readonly IReadOnlyDictionary<string, string[]> RolePermissions = new Dictionary<string, string[]>
    {
        ["admin"] = All,
        ["manager"] =
        [
            "deals:read", "deals:update", "deals:approve",
            "catalog:read", "catalog:update", "catalog:publish",
            "reviews:read", "reviews:delete",
        ],
        ["user"] =
        [
            "deals:read", "deals:create",
            "catalog:read",
            "reviews:read", "reviews:create",
        ],
        ["guest"] = ["catalog:read", "reviews:read"],
    };

    /// <summary>Тестові користувачі: по одному на роль.</summary>
    public static readonly (string Username, string Role, string FirstName, string LastName)[] TestUsers =
    [
        ("alice.admin", "admin", "Alice", "Admin"),
        ("john.manager", "manager", "John", "Manager"),
        ("bob.user", "user", "Bob", "User"),
        ("greta.guest", "guest", "Greta", "Guest"),
    ];

    public static string[] ScopesOf(string role, ResourceServer server) =>
        RolePermissions[role].Where(server.Scopes.Contains).ToArray();
}
