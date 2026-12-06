using Keycloak.Infra.Matrix;
using Pulumi;
using KcOpenId = Pulumi.Keycloak.OpenId;

namespace Keycloak.Infra.Extensions;

/// <summary>Фабрика clients і extension-методи для default scopes та audience mappers.</summary>
public static class ClientExtensions
{
    // ---- Factory: три види clients, що використовуються в платформі ----

    /// <summary>Authorization Code Flow для confidential client (Postman): користувач входить у браузері.</summary>
    public static KcOpenId.Client CreateAuthorizationCodeClient(
        string name, Input<string> realmId, string secret, string[] redirectUris, CustomResourceOptions opts) =>
        new(name, new KcOpenId.ClientArgs
        {
            RealmId = realmId,
            ClientId = name,
            Name = name,
            Enabled = true,
            AccessType = "CONFIDENTIAL",
            ClientSecret = secret,
            StandardFlowEnabled = true,
            DirectAccessGrantsEnabled = true,   // Resource Owner Password: швидко отримати токен кожної ролі в Postman
            ValidRedirectUris = redirectUris,
            FullScopeAllowed = true,            // realm_access і resource_access потрапляють у токен
        }, opts);

    /// <summary>Public client з PKCE (Swagger UI): немає де сховати секрет, тому PKCE S256 обов'язковий.</summary>
    public static KcOpenId.Client CreatePkceClient(
        string name, Input<string> realmId, string[] redirectUris, CustomResourceOptions opts) =>
        new(name, new KcOpenId.ClientArgs
        {
            RealmId = realmId,
            ClientId = name,
            Name = name,
            Enabled = true,
            AccessType = "PUBLIC",
            StandardFlowEnabled = true,
            PkceCodeChallengeMethod = "S256",
            ValidRedirectUris = redirectUris,
            WebOrigins = ["+"],
            FullScopeAllowed = true,
        }, opts);

    /// <summary>Client Credentials Flow (Aggregator): сервіс має service account і токен без користувача.</summary>
    public static KcOpenId.Client CreateServiceClient(
        string name, Input<string> realmId, string secret, CustomResourceOptions opts) =>
        new(name, new KcOpenId.ClientArgs
        {
            RealmId = realmId,
            ClientId = name,
            Name = name,
            Enabled = true,
            AccessType = "CONFIDENTIAL",
            ClientSecret = secret,
            ServiceAccountsEnabled = true,
            StandardFlowEnabled = false,
        }, opts);

    // ---- Extension methods ----

    /// <summary>Default scopes клієнта: "basic" дає claim sub, "roles" - realm_access/resource_access.</summary>
    public static KcOpenId.ClientDefaultScopes WithDefaultScopes(
        this KcOpenId.Client client, Input<string> realmId, CustomResourceOptions opts) =>
        new($"{client.GetResourceName()}-default-scopes", new KcOpenId.ClientDefaultScopesArgs
        {
            RealmId = realmId,
            ClientId = client.Id,
            DefaultScopes = ["basic", "profile", "email", "roles", "web-origins", "acr"],
        }, opts);

    /// <summary>
    /// Audience mappers: кладуть у claim aud імена всіх resource servers, і кожен мікросервіс перевіряє
    /// "токен виданий саме для мене" (AddJwtBearer: ValidAudience = "deals-api" тощо).
    /// </summary>
    public static IReadOnlyList<KcOpenId.AudienceProtocolMapper> WithAudienceMappers(
        this KcOpenId.Client client, Input<string> realmId, IEnumerable<ResourceServer> servers, CustomResourceOptions opts) =>
        servers.Select(server => new KcOpenId.AudienceProtocolMapper($"{client.GetResourceName()}-aud-{server.ClientId}",
            new KcOpenId.AudienceProtocolMapperArgs
            {
                RealmId = realmId,
                ClientId = client.Id,
                Name = $"audience-{server.ClientId}",
                IncludedClientAudience = server.ClientId,
                AddToAccessToken = true,
                AddToIdToken = false,
            }, opts)).ToList();
}
