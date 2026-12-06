using Duende.IdentityServer;
using Duende.IdentityServer.Models;

namespace Platform.IdentityServer;

/// <summary>
/// Конфігурація IdentityServer: ресурси, scopes і clients. При старті ConfigurationSeeder переносить її в БД
/// (група таблиць "IdentityServer Configuration": Clients, ClientSecrets, ApiResources, ApiScopes, IdentityResources).
/// </summary>
public static class Config
{
    // Scopes - гранулярні дозволи: окремо читання й запис для кожного сервісу, а не "все або нічого".
    // Permission "deals:read" -> scope deals.read; будь-яка інша дія ("deals:create", ...) -> deals.write.
    public static IEnumerable<ApiScope> ApiScopes =>
    [
        new("deals.read", "Читання заявок і рієлторів"),
        new("deals.write", "Створення, зміна й видалення заявок"),
        new("catalog.read", "Читання каталогу об'єктів"),
        new("catalog.write", "Зміна каталогу об'єктів"),
        new("reviews.read", "Читання відгуків"),
        new("reviews.write", "Створення й видалення відгуків"),
        new("payments.read", "Читання платежів"),
        new("payments.write", "Проведення й повернення платежів"),
    ];

    // ApiResource = сам мікросервіс; його ім'я потрапляє в claim aud токена, а сервіс перевіряє Audience.
    public static IEnumerable<ApiResource> ApiResources =>
    [
        new("deals_api", "Deals API") { Scopes = { "deals.read", "deals.write" } },
        new("catalog_api", "Catalog API") { Scopes = { "catalog.read", "catalog.write" } },
        new("reviews_api", "Reviews API") { Scopes = { "reviews.read", "reviews.write" } },
        new("payments_api", "Payments API") { Scopes = { "payments.read", "payments.write" } },
    ];

    public static IEnumerable<IdentityResource> IdentityResources =>
    [
        new IdentityResources.OpenId(),
        new IdentityResources.Profile(),
    ];

    private static readonly string[] AllApiScopes =
        ["deals.read", "deals.write", "catalog.read", "catalog.write", "reviews.read", "reviews.write", "payments.read", "payments.write"];

    public static IEnumerable<Client> Clients =>
    [
        // Postman: Authorization Code (користувач входить у браузері на сторінці логіну IdentityServer)
        new Client
        {
            ClientId = "postman",
            ClientName = "Postman",
            AllowedGrantTypes = GrantTypes.Code,
            ClientSecrets = { new Secret("secret".Sha256()) },
            RedirectUris = { "https://oauth.pstmn.io/v1/callback" },
            RequireConsent = false,
            AllowOfflineAccess = true,
            AllowedScopes = [IdentityServerConstants.StandardScopes.OpenId, IdentityServerConstants.StandardScopes.Profile, .. AllApiScopes],
        },

        // Aggregator: Client Credentials (сервіс-до-сервісу). Токен БЕЗ sub користувача, лише читання.
        new Client
        {
            ClientId = "aggregator_service",
            ClientName = "Aggregator",
            AllowedGrantTypes = GrantTypes.ClientCredentials,
            ClientSecrets = { new Secret("aggregator_secret".Sha256()) },
            AllowedScopes = { "deals.read", "catalog.read", "reviews.read" },
        },

        // Swagger UI: public client (немає де сховати секрет) -> обов'язковий PKCE, без client secret.
        new Client
        {
            ClientId = "swagger",
            ClientName = "Swagger UI",
            AllowedGrantTypes = GrantTypes.Code,
            RequirePkce = true,
            RequireClientSecret = false,
            RequireConsent = false,
            RedirectUris =
            {
                "https://localhost:5001/swagger/oauth2-redirect.html",
                "http://localhost:5001/swagger/oauth2-redirect.html",
            },
            AllowedCorsOrigins = { "https://localhost:5001", "http://localhost:5001" },
            AllowedScopes = { IdentityServerConstants.StandardScopes.OpenId, IdentityServerConstants.StandardScopes.Profile, "deals.read", "catalog.read" },
        },
    ];
}
