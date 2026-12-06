using Duende.IdentityServer.EntityFramework.DbContexts;
using Duende.IdentityServer.EntityFramework.Mappers;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Platform.IdentityServer.Data;

namespace Platform.IdentityServer;

/// <summary>
/// При старті: застосовує міграції трьох контекстів, переносить Config у БД (лише відсутнє) і створює тестових користувачів.
/// Це IHostedService, а не код у Program.cs, щоб `dotnet ef` (який будує host) не торкався бази.
/// </summary>
public sealed class ConfigurationSeeder(IServiceProvider services, ILogger<ConfigurationSeeder> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken ct)
    {
        using var scope = services.CreateScope();
        var sp = scope.ServiceProvider;

        await MigrateAsync<PersistedGrantDbContext>(sp, ct);
        await MigrateAsync<ConfigurationDbContext>(sp, ct);
        await MigrateAsync<ApplicationDbContext>(sp, ct);

        await SeedConfigurationAsync(sp.GetRequiredService<ConfigurationDbContext>(), ct);
        await SeedUsersAsync(sp.GetRequiredService<UserManager<ApplicationUser>>());
    }

    private async Task MigrateAsync<TContext>(IServiceProvider sp, CancellationToken ct) where TContext : DbContext
    {
        var db = sp.GetRequiredService<TContext>();
        if (!db.Database.GetMigrations().Any())
            logger.LogError("Для {Context} немає міграцій: виконайте dotnet ef migrations add (див. README).", typeof(TContext).Name);
        await db.Database.MigrateAsync(ct);
    }

    private async Task SeedConfigurationAsync(ConfigurationDbContext db, CancellationToken ct)
    {
        var clients = await db.Clients.Select(c => c.ClientId).ToListAsync(ct);
        foreach (var c in Config.Clients.Where(c => !clients.Contains(c.ClientId))) db.Clients.Add(c.ToEntity());

        var scopes = await db.ApiScopes.Select(s => s.Name).ToListAsync(ct);
        foreach (var s in Config.ApiScopes.Where(s => !scopes.Contains(s.Name))) db.ApiScopes.Add(s.ToEntity());

        var resources = await db.ApiResources.Select(r => r.Name).ToListAsync(ct);
        foreach (var r in Config.ApiResources.Where(r => !resources.Contains(r.Name))) db.ApiResources.Add(r.ToEntity());

        var identity = await db.IdentityResources.Select(r => r.Name).ToListAsync(ct);
        foreach (var r in Config.IdentityResources.Where(r => !identity.Contains(r.Name))) db.IdentityResources.Add(r.ToEntity());

        await db.SaveChangesAsync(ct);
    }

    private async Task SeedUsersAsync(UserManager<ApplicationUser> users)
    {
        // Тестові користувачі для Authorization Code Flow (паролі лише для розробки)
        foreach (var (name, password) in new[] { ("alice", "Pass123$"), ("bob", "Pass123$") })
        {
            if (await users.FindByNameAsync(name) is not null) continue;

            var result = await users.CreateAsync(
                new ApplicationUser { UserName = name, Email = $"{name}@estatehub.local", EmailConfirmed = true }, password);
            if (!result.Succeeded)
                logger.LogError("Не вдалося створити {User}: {Errors}", name, string.Join("; ", result.Errors.Select(e => e.Description)));
        }
    }

    public Task StopAsync(CancellationToken ct) => Task.CompletedTask;
}
