namespace Platform.Security;

/// <summary>
/// Каталог permissions платформи (формат "&lt;сервіс&gt;:&lt;дія&gt;"). Рядки збігаються зі scopes Resource Server-ів у Keycloak
/// (infra/keycloak) і з таблицями 3.3.1-3.3.3 завдання.
/// </summary>
public static class Permissions
{
    public static class Deals
    {
        public const string Read = "deals:read";
        public const string Create = "deals:create";
        public const string Update = "deals:update";
        public const string Delete = "deals:delete";
        public const string Approve = "deals:approve";
    }

    public static class Catalog
    {
        public const string Read = "catalog:read";
        public const string Create = "catalog:create";
        public const string Update = "catalog:update";
        public const string Delete = "catalog:delete";
        public const string Publish = "catalog:publish";
    }

    public static class Reviews
    {
        public const string Read = "reviews:read";
        public const string Create = "reviews:create";
        public const string Delete = "reviews:delete";
    }

    public static class Payments
    {
        public const string Read = "payments:read";
        public const string Process = "payments:process";
        public const string Refund = "payments:refund";
    }

    public static IReadOnlyList<string> All { get; } =
    [
        Deals.Read, Deals.Create, Deals.Update, Deals.Delete, Deals.Approve,
        Catalog.Read, Catalog.Create, Catalog.Update, Catalog.Delete, Catalog.Publish,
        Reviews.Read, Reviews.Create, Reviews.Delete,
        Payments.Read, Payments.Process, Payments.Refund,
    ];

    /// <summary>Частина "сервіс" з permission: "deals:read" -> "deals".</summary>
    public static string ServiceOf(string permission) => permission[..permission.IndexOf(':')];

    /// <summary>Частина "дія" з permission: "deals:read" -> "read".</summary>
    public static string ActionOf(string permission) => permission[(permission.IndexOf(':') + 1)..];
}
