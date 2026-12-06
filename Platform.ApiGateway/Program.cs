using System.Diagnostics;
using Microsoft.Extensions.Hosting;
using Platform.Security;
using Platform.ServiceDefaults;
using Yarp.ReverseProxy.Transforms;
using Yarp.ReverseProxy.Model;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

// YARP: маршрути й кластери з appsettings.json; адреси http://deals-api тощо
// перетворює на реальні service discovery Aspire
builder.Services.AddReverseProxy()
    .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"))
    .AddServiceDiscoveryDestinationResolver()
    .AddTransforms(transforms => transforms.AddRequestTransform(ctx =>
    {
        // Лаб. 9: X-User-Id додає лише Gateway, з перевіреного токена. Значення від клієнта відкидаємо, щоб його не підробили.
        ctx.ProxyRequest.Headers.Remove("X-User-Id");
        var userId = ctx.HttpContext.User.FindFirst("sub")?.Value;
        if (!string.IsNullOrEmpty(userId))
            ctx.ProxyRequest.Headers.TryAddWithoutValidation("X-User-Id", userId);
        return ValueTask.CompletedTask;
    }));

// ---- Лаб. 9: Gateway валідує JWT ПЕРЕД проксіюванням (варіант А) і передає заголовок Authorization далі ----
// Токени трьох видів (Auth Service, IdentityServer, Keycloak); audience на Gateway не звіряється, її перевіряє кожен сервіс.
builder.AddPlatformAuthentication("gateway", validateAudience: false);
builder.Services.AddAuthorizationBuilder()
    .AddPolicy("authenticated", p => p.RequireAuthenticatedUser());   // політика маршрутів у ReverseProxy:Routes

var app = builder.Build();

// 1) CorrelationId: ДО MapReverseProxy, щоб ідентифікатор потрапив у проксований запит
app.UseMiddleware<CorrelationIdMiddleware>();

// 2) Логування рішень маршрутизації: метод, шлях, маршрут, статус, тривалість
app.Use(async (context, next) =>
{
    var sw = Stopwatch.StartNew();
    try
    {
        await next();
    }
    finally
    {
        sw.Stop();
        var routeId = context.Features.Get<IReverseProxyFeature>()?.Route.Config.RouteId ?? "none";
        var level = context.Response.StatusCode >= 500 ? LogLevel.Error : LogLevel.Information;
        app.Logger.Log(level,
            "{Method} {Path} -> route {Route}: {StatusCode} in {Elapsed} ms",
            context.Request.Method, context.Request.Path.Value, routeId,
            context.Response.StatusCode, sw.ElapsedMilliseconds);
    }
});

// 3) Автентифікація/авторизація маршрутів: запит без токена до захищеного маршруту -> 401 (до проксіювання)
app.UseAuthentication();
app.UseAuthorization();

app.MapReverseProxy();
app.MapDefaultEndpoints();

app.Run();
