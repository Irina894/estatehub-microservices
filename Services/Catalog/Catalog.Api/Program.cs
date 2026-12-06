using Catalog.Api.ExceptionHandling;
using Catalog.Api.Grpc;
using Catalog.Api.HealthChecks;
using Catalog.Api.Metrics;
using Catalog.Bll;
using Catalog.Dal;
using Catalog.Dal.Repositories;
using Catalog.Dal.Seeding;
using Catalog.Api.IntegrationEvents;
using Microsoft.EntityFrameworkCore;
using Platform.EventBus;
using Platform.Security;
using Platform.ServiceDefaults;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

// Serilog, OpenTelemetry, health checks, service discovery - спільні для платформи (Лаб. 5).
// Власну конфігурацію Serilog з Лаб. 3 прибрано, бо її замінює ServiceDefaults.
builder.AddServiceDefaults();

// ---- Лаб. 9: автентифікація й авторизація ----
// JWT перевіряється локально (Auth Service / IdentityServer / Keycloak), доступ до endpoint-ів - за [RequirePermission]
builder.AddPlatformAuthentication("catalog");
builder.Services.AddPlatformPermissions();

// ---- DAL ----
var connectionString = builder.Configuration.GetConnectionString("CatalogDb")
    ?? throw new InvalidOperationException("Не задано ConnectionStrings:CatalogDb");

builder.Services.AddDbContext<CatalogDbContext>(o => o.UseSqlServer(connectionString));
builder.Services.AddScoped<IUnitOfWork, UnitOfWork>();

// ---- Кеш (Лаб. 6) ----
// L1: кеш у пам'яті з обмеженням розміру (кожен запис має Size = 1, тож максимум 10 000 записів)
builder.Services.AddMemoryCache(o => o.SizeLimit = 10_000);
// L2: Redis через Aspire (ім'я "redis" = ім'я ресурсу в AppHost; рядок підключення передає Aspire)
// DisableHealthChecks: стандартна перевірка Aspire дала б Unhealthy; ми реєструємо власну (Degraded) нижче
builder.AddRedisDistributedCache("redis", s => s.DisableHealthChecks = true);

// ---- RabbitMQ (Лаб. 8): IConnection + health check через Aspire, IEventPublisher, публікація подій Каталогу ----
builder.AddEventBus();
builder.Services.AddScoped<CatalogEventPublisher>();

// ---- BLL (сервіси з кеш-декораторами) ----
builder.Services.AddCatalogBll();

// ---- gRPC (контракт Protos/catalog.proto) + interceptor логування з ServiceDefaults ----
builder.Services.AddServiceGrpc();

// ---- Метрики та health checks (Лаб. 7) ----
builder.Services.AddSingleton<CatalogMetrics>();
builder.Services.AddHealthChecks().AddCatalogHealthChecks();
builder.Services.AddGrpcHealthChecks();                                  // стандартний gRPC Health Checking Protocol

// ---- API ----
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// ProblemDetails + глобальний обробник помилок
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

var app = builder.Build();

// ---- Pipeline (порядок важливий) ----
app.UseMiddleware<CorrelationIdMiddleware>();   // 1) спільний CorrelationId з ServiceDefaults - у всіх логах
app.UseSerilogRequestLogging();                  // 2) один структурований лог на запит
app.UseExceptionHandler();                       // 3) ловить винятки з контролерів -> ProblemDetails

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapGrpcService<CatalogGrpcService>();
app.MapGrpcHealthChecksService();                // grpc.health.v1.Health/Check
app.MapDefaultEndpoints();

// ---- Міграції та сідінг (вимкнено в Production) ----
if (!app.Environment.IsProduction())
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();

    if (app.Configuration.GetValue("Database:ApplyMigrations", true))
        await db.Database.MigrateAsync();

    if (app.Configuration.GetValue("Database:Seed", true))
        await DbInitializer.SeedAsync(db);
}

app.Run();

public partial class Program;
