using Keycloak.Infra.Extensions;
using Keycloak.Infra.Matrix;
using System.Collections.Immutable;
using Pulumi;
using Kc = Pulumi.Keycloak;
using KcOpenId = Pulumi.Keycloak.OpenId;

namespace Keycloak.Infra;

/// <summary>
/// Створює повну конфігурацію Keycloak для EstateHub:
/// realm → resource servers (scopes, resources, client roles) → realm roles (composite) →
/// role policies + scope permissions → clients → тестові користувачі.
/// </summary>
public sealed class KeycloakStack : Stack
{
    [Output] public Output<string> RealmUrl { get; set; }
    [Output] public Output<string> AdminConsoleUrl { get; set; }
    [Output] public Output<ImmutableDictionary<string, string>> ClientIds { get; set; }
    [Output] public Output<ImmutableDictionary<string, string>> TestUsers { get; set; }

    public KeycloakStack()
    {
        var cfg = new Config();
        var url = cfg.Get("keycloakUrl") ?? "http://localhost:8080";
        var adminUser = cfg.Get("adminUser") ?? "admin";
        var adminPassword = cfg.GetSecret("adminPassword") ?? Output.CreateSecret("admin123");
        var temporary = cfg.GetBoolean("temporaryPasswords") ?? false;

        // Явний provider: Pulumi ходить в Keycloak через admin-cli (password grant у master realm).
        var provider = new Kc.Provider("keycloak", new Kc.ProviderArgs
        {
            Url = url,
            ClientId = "admin-cli",
            Username = adminUser,
            Password = adminPassword,
            BasePath = "",
            InitialLogin = false, // щоб `pulumi preview` не падав, якщо Keycloak ще не піднятий
        });
        var opts = new CustomResourceOptions { Provider = provider };
        CustomResourceOptions Dep(params Resource[] deps) =>
            new() { Provider = provider, DependsOn = deps.ToList() };

        // 1. Realm
        var realm = new Kc.Realm("estatehub-realm", new Kc.RealmArgs
        {
            RealmName = "EstateHub",
            Enabled = true,
            DisplayName = "EstateHub",
            RegistrationAllowed = true,
            ResetPasswordAllowed = true,
            RememberMe = true,
            LoginWithEmailAllowed = true,
            AccessTokenLifespan = "15m",
        }, opts);
        var realmId = realm.Id;

        // 2. Resource servers (спершу вони: client roles потрібні для composite realm roles)
        var serverState = new Dictionary<string, (KcOpenId.Client Rs, Dictionary<string, KcOpenId.ClientAuthorizationScope> Scopes, KcOpenId.ClientAuthorizationResource Resource)>();
        var clientRolesByRole = PermissionMatrix.RolePermissions.Keys.ToDictionary(r => r, _ => new List<Output<string>>());

        foreach (var server in PermissionMatrix.ResourceServers)
        {
            var rs = new KcOpenId.Client(server.ClientId, new KcOpenId.ClientArgs
            {
                RealmId = realmId,
                ClientId = server.ClientId,
                Name = server.DisplayName,
                Enabled = true,
                AccessType = "CONFIDENTIAL",
                ServiceAccountsEnabled = true,   // потрібно для Authorization Services
                StandardFlowEnabled = false,
                Authorization = new KcOpenId.Inputs.ClientAuthorizationArgs
                {
                    PolicyEnforcementMode = "ENFORCING",
                    AllowRemoteResourceManagement = true,
                },
            }, Dep(realm));

            // 3a. Scopes + по одному resource на кожен scope-префікс
            var scopes = server.Scopes.ToDictionary(
                s => s,
                s => new KcOpenId.ClientAuthorizationScope($"{server.ClientId}-scope-{s}", new KcOpenId.ClientAuthorizationScopeArgs
                {
                    RealmId = realmId,
                    ResourceServerId = rs.Id,
                    Name = s,
                }, Dep(rs)));

            var resource = new KcOpenId.ClientAuthorizationResource($"{server.ClientId}-resource", new KcOpenId.ClientAuthorizationResourceArgs
            {
                RealmId = realmId,
                ResourceServerId = rs.Id,
                Name = $"{server.ClientId}-resource",
                DisplayName = server.DisplayName,
                Scopes = server.Scopes,
            }, Dep(scopes.Values.Cast<Resource>().Append(rs).ToArray()));

            // 3b. Client roles: по одній на permission (потрапляють у resource_access.<client>.roles)
            var clientRoles = server.Scopes.ToDictionary(
                s => s,
                s => new Kc.Role($"{server.ClientId}-role-{s}", new Kc.RoleArgs
                {
                    RealmId = realmId,
                    ClientId = rs.Id,
                    Name = s,
                }, Dep(rs)));

            foreach (var (role, _) in PermissionMatrix.RolePermissions)
                foreach (var s in PermissionMatrix.ScopesOf(role, server))
                    clientRolesByRole[role].Add(clientRoles[s].Id);

            serverState[server.ClientId] = (rs, scopes, resource);
        }

        // 3. Realm roles admin/manager/user/guest - composite: кожна містить свої client roles (таблиця 7)
        var realmRoles = PermissionMatrix.RolePermissions.Keys.ToDictionary(
            role => role,
            role => new Kc.Role($"realm-role-{role}", new Kc.RoleArgs
            {
                RealmId = realmId,
                Name = role,
                Description = $"Бізнес-роль {role}: композитна, містить client roles відповідних сервісів",
                CompositeRoles = Output.All(clientRolesByRole[role]),
            }, Dep(realm)));

        // 4. Role policy + scope-based permission: яка роль які scopes отримує на кожному resource server
        foreach (var server in PermissionMatrix.ResourceServers)
        {
            var (rs, scopes, resource) = serverState[server.ClientId];
            foreach (var (role, _) in PermissionMatrix.RolePermissions)
            {
                var allowed = PermissionMatrix.ScopesOf(role, server);
                if (allowed.Length == 0) continue;

                var policy = new KcOpenId.ClientRolePolicy($"{server.ClientId}-policy-{role}", new KcOpenId.ClientRolePolicyArgs
                {
                    RealmId = realmId,
                    ResourceServerId = rs.Id,
                    Name = $"{role}-policy",
                    DecisionStrategy = "UNANIMOUS",
                    Logic = "POSITIVE",
                    Type = "role",
                    Roles = new[]
                    {
                        new KcOpenId.Inputs.ClientRolePolicyRoleArgs { Id = realmRoles[role].Id, Required = false },
                    },
                }, Dep(rs, realmRoles[role]));

                _ = new KcOpenId.ClientAuthorizationPermission($"{server.ClientId}-perm-{role}", new KcOpenId.ClientAuthorizationPermissionArgs
                {
                    RealmId = realmId,
                    ResourceServerId = rs.Id,
                    Name = $"{role}-permission",
                    DecisionStrategy = "UNANIMOUS",
                    Policies = new[] { policy.Id },
                    Resources = new[] { resource.Id },
                    Scopes = allowed.Select(x => scopes[x].Id).ToArray(),
                    Type = "scope",
                }, Dep(policy, resource));
            }
        }

        // 5. Clients (через фабрику та extension-методи)
        var servers = PermissionMatrix.ResourceServers;
        // Audience mapper посилається на resource server за ім'ям, тож клієнти deals-api... мають існувати ДО нього.
        Resource[] serverClients = serverState.Values.Select(v => (Resource)v.Rs).ToArray();
        CustomResourceOptions DepWithServers(Resource client) => Dep(serverClients.Append(client).ToArray());

        var postman = ClientExtensions.CreateAuthorizationCodeClient(
            "estatehub.postman", realmId, "postman_secret",
            ["https://oauth.pstmn.io/v1/callback", "https://oauth.pstmn.io/v1/browser-callback"], Dep(realm));
        postman.WithDefaultScopes(realmId, Dep(postman));
        postman.WithAudienceMappers(realmId, servers, DepWithServers(postman));

        var swagger = ClientExtensions.CreatePkceClient(
            "estatehub.swagger", realmId,
            ["http://localhost:5063/swagger/oauth2-redirect.html", "http://localhost:*/swagger/oauth2-redirect.html"], Dep(realm));
        swagger.WithDefaultScopes(realmId, Dep(swagger));
        swagger.WithAudienceMappers(realmId, servers, DepWithServers(swagger));

        var aggregator = ClientExtensions.CreateServiceClient("aggregator_service", realmId, "aggregator_secret", Dep(realm));
        aggregator.WithAudienceMappers(realmId, servers, DepWithServers(aggregator));

        // 6. Тестові користувачі + призначення realm role
        var users = new Dictionary<string, string>();
        foreach (var (username, role, first, last) in PermissionMatrix.TestUsers)
        {
            var user = new Kc.User($"user-{username}", new Kc.UserArgs
            {
                RealmId = realmId,
                Username = username,
                Email = $"{username}@estatehub.local",
                EmailVerified = true,
                Enabled = true,
                FirstName = first,
                LastName = last,
                InitialPassword = new Kc.Inputs.UserInitialPasswordArgs { Value = "Pass123$", Temporary = temporary },
            }, Dep(realm));

            _ = new Kc.UserRoles($"user-roles-{username}", new Kc.UserRolesArgs
            {
                RealmId = realmId,
                UserId = user.Id,
                RoleIds = new[] { realmRoles[role].Id },
            }, Dep(user, realmRoles[role]));

            users[username] = $"{role} / Pass123$";
        }

        // Outputs
        RealmUrl = Output.Format($"{url}/realms/{realm.RealmName}");
        AdminConsoleUrl = Output.Create($"{url}/admin/master/console/#/EstateHub");
        ClientIds = Output.Create(ImmutableDictionary<string, string>.Empty
            .Add("postman", "estatehub.postman / postman_secret")
            .Add("swagger", "estatehub.swagger (public, PKCE S256)")
            .Add("aggregator", "aggregator_service / aggregator_secret"));
        TestUsers = Output.Create(users.ToImmutableDictionary());
    }
}
