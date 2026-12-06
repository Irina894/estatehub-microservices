using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using System.Text;

namespace Platform.Security;

public static class PlatformAuthenticationExtensions
{
    public const string SmartScheme = "Smart";
    public const string PlatformScheme = "Platform";               // Ч.1: ASP.NET Identity + JWT (симетричний ключ)
    public const string IdentityServerScheme = "IdentityServer";   // Ч.2: Duende IdentityServer (Authority, JWKS)
    public const string KeycloakScheme = "Keycloak";               // Ч.3: Keycloak (Authority = realm)

    /// <summary>
    /// Підключає перевірку JWT усіх трьох підходів. Токен перевіряється ЛОКАЛЬНО (підпис, issuer, audience, термін):
    /// мікросервіс не звертається до Auth Service чи IdentityServer на кожен запит, лише раз завантажує ключі (JWKS).
    /// Схему для конкретного токена обирає policy scheme "Smart" за claim iss.
    /// Конфігурація: Jwt:Issuer/Audience/SecretKey, IdentityServer:Authority, Keycloak:Authority (передає AppHost).
    /// </summary>
    /// <param name="apiName">Ім'я сервісу: "deals" -> audience "deals_api" (IdentityServer) і "deals-api" (Keycloak).</param>
    /// <param name="validateAudience">Gateway і Aggregator приймають токени для будь-якого сервісу, тож audience не звіряють.</param>
    public static AuthenticationBuilder AddPlatformAuthentication(
        this WebApplicationBuilder builder, string apiName, bool validateAudience = true)
    {
        var config = builder.Configuration;
        var requireHttps = !builder.Environment.IsDevelopment();

        var jwtIssuer = config["Jwt:Issuer"] ?? "estatehub-auth";
        var jwtAudience = config["Jwt:Audience"] ?? "estatehub-api";
        var jwtKey = config["Jwt:SecretKey"] ?? throw new InvalidOperationException("Не задано Jwt:SecretKey");
        var identityServer = config["IdentityServer:Authority"];
        var keycloak = config["Keycloak:Authority"];

        var auth = builder.Services.AddAuthentication(SmartScheme)
            .AddPolicyScheme(SmartScheme, "Platform / IdentityServer / Keycloak", o =>
            {
                o.ForwardDefaultSelector = ctx => SelectScheme(ctx.Request.Headers.Authorization.ToString(), jwtIssuer, keycloak, identityServer);
            });

        // ---- Ч.1: власний токен Auth Service (HS256) ----
        auth.AddJwtBearer(PlatformScheme, o =>
        {
            o.MapInboundClaims = false;   // лишаємо "sub", "role" як у токені, без перейменування у довгі URI
            o.TokenValidationParameters = new TokenValidationParameters
            {
                ValidIssuer = jwtIssuer,
                ValidAudience = jwtAudience,
                ValidateAudience = validateAudience,
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
                NameClaimType = "unique_name",
                RoleClaimType = "role",
                ClockSkew = TimeSpan.FromSeconds(30),
            };
        });

        // ---- Ч.2: Duende IdentityServer: ключі підпису береться з /.well-known/openid-configuration ----
        if (!string.IsNullOrWhiteSpace(identityServer))
        {
            auth.AddJwtBearer(IdentityServerScheme, o =>
            {
                o.Authority = identityServer;
                o.RequireHttpsMetadata = requireHttps;
                o.MapInboundClaims = false;
                o.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateAudience = validateAudience,
                    ValidAudience = $"{apiName}_api",
                    NameClaimType = "name",
                    ClockSkew = TimeSpan.FromSeconds(30),
                };
            });
        }

        // ---- Ч.3: Keycloak: realm = Authority (http://localhost:8080/realms/EstateHub) ----
        if (!string.IsNullOrWhiteSpace(keycloak))
        {
            auth.AddJwtBearer(KeycloakScheme, o =>
            {
                o.Authority = keycloak;
                o.RequireHttpsMetadata = requireHttps;
                o.MapInboundClaims = false;
                o.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateAudience = validateAudience,
                    ValidAudience = $"{apiName}-api",
                    NameClaimType = "preferred_username",
                    ClockSkew = TimeSpan.FromSeconds(30),
                };
            });
        }

        return auth;
    }

    /// <summary>Політика на кожен permission з <see cref="Permissions.All"/> + обробник [RequirePermission].</summary>
    public static IServiceCollection AddPlatformPermissions(this IServiceCollection services)
    {
        services.AddAuthorization(options =>
        {
            foreach (var permission in Permissions.All)
                options.AddPolicy(permission, p => p.Requirements.Add(new PermissionRequirement(permission)));
        });
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IAuthorizationHandler, PermissionAuthorizationHandler>());
        return services;
    }

    private static string SelectScheme(string authorizationHeader, string jwtIssuer, string? keycloak, string? identityServer)
    {
        const string bearer = "Bearer ";
        if (!authorizationHeader.StartsWith(bearer, StringComparison.OrdinalIgnoreCase)) return PlatformScheme;

        var token = authorizationHeader[bearer.Length..].Trim();
        var handler = new JsonWebTokenHandler();
        if (!handler.CanReadToken(token)) return PlatformScheme;

        var issuer = handler.ReadJsonWebToken(token).Issuer;   // лише читаємо iss; підпис перевірить обрана схема

        if (issuer == jwtIssuer) return PlatformScheme;
        if (!string.IsNullOrWhiteSpace(keycloak) && issuer.TrimEnd('/') == keycloak.TrimEnd('/')) return KeycloakScheme;
        if (!string.IsNullOrWhiteSpace(identityServer)) return IdentityServerScheme;
        return PlatformScheme;
    }
}
