using Aspire.Hosting.ApplicationModel;

// AppHost: лише оркестрація (без бізнес-логіки). Запускає контейнери БД і Redis, три мікросервіси,
// Aggregator і Gateway однією командою; рядки підключення й адреси сервісів передає Aspire.
var builder = DistributedApplication.CreateBuilder(args);

// ---- Інфраструктура: SQL Server, MongoDB і Redis у контейнерах з постійним сховищем ----
// Пароль SQL Server - секрет AppHost:
//   dotnet user-secrets set "Parameters:sql-password" "<ваш складний пароль>" --project Platform.AppHost
var sqlPassword = builder.AddParameter("sql-password", secret: true);

var sql = builder.AddSqlServer("sql", sqlPassword)
                 .WithDataVolume();
var dealsDb = sql.AddDatabase("DealsDb", "EstateHub_Transactions");   // Лаб. 2 (ADO.NET + Dapper)
var catalogDb = sql.AddDatabase("CatalogDb", "EstateHub_Catalog");    // Лаб. 3 (EF Core)

var mongo = builder.AddMongoDB("mongo")
                   .WithDataVolume();
var reviewsDb = mongo.AddDatabase("ReviewsDb");                       // Лаб. 4 (MongoDB)

// Лаб. 6: Redis - розподілений кеш (L2) для всіх сервісів. WithDataVolume зберігає кеш між перезапусками.
// Ім'я ресурсу "redis" = ім'я в builder.AddRedisDistributedCache("redis") у сервісах;
// рядок підключення Aspire передає як ConnectionStrings:redis.
var redis = builder.AddRedis("redis")
                   .WithDataVolume();

// Лаб. 8: RabbitMQ - брокер повідомлень. Облікові дані генерує Aspire; WithDataVolume зберігає черги й
// повідомлення між перезапусками; Management UI (порт 15672) - у Dashboard, посилання на ресурсі "messaging".
// Ім'я "messaging" = ім'я в builder.AddRabbitMQClient("messaging") у сервісах.
var rabbit = builder.AddRabbitMQ("messaging")
                    .WithDataVolume()
                    .WithManagementPlugin();

// ---- Лаб. 9: автентифікація й авторизація ----
// Спільні налаштування JWT для всіх сервісів. Секрет і URL - лише для розробки (у production: секрети середовища/Key Vault).
const string jwtSecret = "DEV-ONLY-change-me-0123456789-abcdefghijklmnopqrstuvwxyz";
const string identityServerUrl = "http://localhost:5100";                    // Ч.2: Duende IdentityServer
const string keycloakRealmUrl = "http://localhost:8080/realms/EstateHub";    // Ч.3: realm створює Pulumi (infra/keycloak)

// Ч.1: Auth Service - окрема база IdentityDb (на тому ж SQL Server, але окрема від бізнес-баз)
var identityDb = sql.AddDatabase("IdentityDb");

// Ч.2: IdentityServer потребує ОКРЕМОГО SQL Server і окремої БД IdentityServerDb (ізоляція безпеки)
var identityServerSql = builder.AddSqlServer("identityserver-sql", sqlPassword)
                               .WithDataVolume();
var identityServerDb = identityServerSql.AddDatabase("IdentityServerDb");

// Ч.3: Keycloak (траєкторія А: контейнер + PostgreSQL). Пароль PostgreSQL = той самий секрет sql-password.
// Admin Console: http://localhost:8080 (admin / admin123 - лише для розробки). Realm і clients створює `pulumi up`.
var keycloakPostgres = builder.AddPostgres("keycloak-postgres", password: sqlPassword)
                              .WithDataVolume();
var keycloakDb = keycloakPostgres.AddDatabase("keycloakdb");

builder.AddContainer("keycloak", "quay.io/keycloak/keycloak", "26.0")
    .WithEnvironment("KC_BOOTSTRAP_ADMIN_USERNAME", "admin")
    .WithEnvironment("KC_BOOTSTRAP_ADMIN_PASSWORD", "admin123")   // лише для розробки
    .WithEnvironment("KC_DB", "postgres")
    .WithEnvironment("KC_DB_URL", "jdbc:postgresql://keycloak-postgres:5432/keycloakdb")
    .WithEnvironment("KC_DB_USERNAME", "postgres")
    .WithEnvironment("KC_DB_PASSWORD", sqlPassword)
    .WithHttpEndpoint(port: 8080, targetPort: 8080, name: "http")
    .WithArgs("start-dev")
    .WaitFor(keycloakDb);

// Токени всіх трьох видів перевіряються однаково: Jwt (Auth Service), IdentityServer:Authority, Keycloak:Authority
IResourceBuilder<ProjectResource> WithPlatformAuth(IResourceBuilder<ProjectResource> project) => project
    .WithEnvironment("Jwt__Issuer", "estatehub-auth")
    .WithEnvironment("Jwt__Audience", "estatehub-api")
    .WithEnvironment("Jwt__SecretKey", jwtSecret)
    .WithEnvironment("IdentityServer__Authority", identityServerUrl)
    .WithEnvironment("Keycloak__Authority", keycloakRealmUrl);

var auth = builder.AddProject<Projects.Auth_Api>("auth-api")
    .WithReference(identityDb).WaitFor(identityDb)
    .WithHttpHealthCheck("/health/ready");
WithPlatformAuth(auth);

var identityServer = builder.AddProject<Projects.Platform_IdentityServer>("identityserver")
    .WithReference(identityServerDb).WaitFor(identityServerDb)
    .WithHttpEndpoint(port: 5100, name: "public")
    .WithHttpHealthCheck("/health/ready");

var payments = builder.AddProject<Projects.Payments_Api>("payments-api")
    .WithHttpHealthCheck("/health/ready");
WithPlatformAuth(payments);

// ---- Мікросервіси: ім'я ресурсу = логічне ім'я для service discovery ----
var deals = builder.AddProject<Projects.Deals_Api>("deals-api")
    .WithReference(dealsDb).WaitFor(dealsDb)
    .WithReference(redis).WaitFor(redis)
    .WithReference(rabbit).WaitFor(rabbit)      // Лаб. 8: споживає події Каталогу (deals.catalog-sync)
    .WithHttpHealthCheck("/health/ready");      // Лаб. 7: Dashboard показує Healthy/Unhealthy за readiness
WithPlatformAuth(deals);

var catalog = builder.AddProject<Projects.Catalog_Api>("catalog-api")
    .WithReference(catalogDb).WaitFor(catalogDb)
    .WithReference(redis).WaitFor(redis)
    .WithReference(rabbit).WaitFor(rabbit)      // Лаб. 8: публікує події (catalog-events)
    .WithHttpHealthCheck("/health/ready");
WithPlatformAuth(catalog);

var reviews = builder.AddProject<Projects.Reviews_WebApi>("reviews-api")
    .WithReference(reviewsDb).WaitFor(reviewsDb)
    .WithReference(redis).WaitFor(redis)
    .WithReference(rabbit).WaitFor(rabbit)      // Лаб. 8: споживає події Каталогу (reviews.catalog-sync)
    .WithHttpHealthCheck("/health/ready");
    // Для демонстрації retry/circuit breaker: .WithEnvironment("FaultInjection__FailureRate", "0.7")
WithPlatformAuth(reviews);

// ---- Aggregator: gRPC-клієнт сервісів (https://<ім'я>) + кеш агрегатів у Redis ----
var aggregator = builder.AddProject<Projects.Platform_Aggregator>("aggregator")
    .WithReference(deals).WithReference(catalog).WithReference(reviews)
    .WaitFor(deals).WaitFor(catalog).WaitFor(reviews)
    .WithReference(redis).WaitFor(redis)
    .WaitFor(identityServer)                    // Лаб. 9: M2M токен (Client Credentials) беремо в IdentityServer
    .WithHttpHealthCheck("/health/ready");
WithPlatformAuth(aggregator);

// ---- Gateway: єдина точка входу на фіксованому порту 5000 (REST назовні, gRPC лише всередині платформи) ----
var gateway = builder.AddProject<Projects.Platform_ApiGateway>("gateway")
    .WithHttpEndpoint(port: 5000, name: "public")
    .WithReference(deals).WithReference(catalog).WithReference(reviews)
    .WithReference(aggregator)
    .WithReference(auth).WithReference(payments)   // Лаб. 9: маршрути /auth/**, /users/**, /api/payments/**
    .WaitFor(aggregator)
    .WithHttpHealthCheck("/health/ready");
WithPlatformAuth(gateway);

builder.Build().Run();
