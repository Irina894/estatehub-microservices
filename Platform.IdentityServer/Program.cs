using Duende.IdentityServer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Platform.IdentityServer;
using Platform.IdentityServer.Data;
using Platform.ServiceDefaults;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();   // Serilog, OpenTelemetry, health checks, service discovery

// Окрема БД IdentityServerDb: Aspire передає ConnectionStrings:IdentityServerDb (у appsettings - запасний варіант для dotnet ef)
var connectionString = builder.Configuration.GetConnectionString("IdentityServerDb")
    ?? throw new InvalidOperationException("Не задано ConnectionStrings:IdentityServerDb");
var migrationsAssembly = typeof(Program).Assembly.GetName().Name;

builder.Services.AddControllersWithViews();

// ---- ASP.NET Identity: користувачі в IdentityServerDb ----
builder.Services.AddDbContext<ApplicationDbContext>(o =>
    o.UseSqlServer(connectionString, sql => sql.MigrationsAssembly(migrationsAssembly).EnableRetryOnFailure()));

builder.Services.AddIdentity<ApplicationUser, IdentityRole>()
    .AddEntityFrameworkStores<ApplicationDbContext>()
    .AddDefaultTokenProviders();

// ---- IdentityServer з ASP.NET Identity та EF-сховищами (конфігурація + operational) ----
builder.Services.AddIdentityServer(options =>
    {
        // Фіксований issuer: однаковий claim iss у токенах незалежно від того, як сервіс звертається до сервера
        options.IssuerUri = builder.Configuration["IdentityServer:IssuerUri"];
        options.Events.RaiseErrorEvents = true;
        options.Events.RaiseFailureEvents = true;
        options.Events.RaiseSuccessEvents = true;
    })
    .AddAspNetIdentity<ApplicationUser>()
    .AddConfigurationStore(options =>
        options.ConfigureDbContext = b => b.UseSqlServer(connectionString,
            sql => sql.MigrationsAssembly(migrationsAssembly).EnableRetryOnFailure()))
    .AddOperationalStore(options =>
    {
        options.ConfigureDbContext = b => b.UseSqlServer(connectionString,
            sql => sql.MigrationsAssembly(migrationsAssembly).EnableRetryOnFailure());
        options.EnableTokenCleanup = true;   // PersistedGrants: прострочені коди й refresh tokens прибираються
    });

builder.Services.AddHostedService<ConfigurationSeeder>();   // міграції, clients/scopes/resources, тестові користувачі

var app = builder.Build();

app.UseStaticFiles();
app.UseRouting();
app.UseIdentityServer();   // /connect/authorize, /connect/token, /.well-known/openid-configuration, jwks
app.UseAuthorization();

app.MapDefaultControllerRoute();
app.MapDefaultEndpoints();   // /health/live, /health/ready

app.Run();
