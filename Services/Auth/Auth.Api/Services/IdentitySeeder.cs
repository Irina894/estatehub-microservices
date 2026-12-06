using Auth.Api.Data;
using Auth.Api.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Auth.Api.Services;

/// <summary>
/// При старті: застосовує міграції, створює ролі User і Admin та (для розробки) адміністратора з конфігурації Seed.
/// Це IHostedService, а не код у Program.cs, щоб `dotnet ef` (який будує host) не торкався бази.
/// </summary>
public sealed class IdentitySeeder(IServiceProvider services, IConfiguration config, ILogger<IdentitySeeder> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken ct)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        if (!db.Database.GetMigrations().Any())
            logger.LogError("У проєкті немає міграцій: виконайте `dotnet ef migrations add InitialIdentity` (див. README).");

        await db.Database.MigrateAsync(ct);

        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        foreach (var role in Roles.All)
        {
            if (!await roleManager.RoleExistsAsync(role))
                await roleManager.CreateAsync(new IdentityRole(role));
        }

        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var adminEmail = config["Seed:AdminEmail"];
        var adminPassword = config["Seed:AdminPassword"];
        if (string.IsNullOrWhiteSpace(adminEmail) || string.IsNullOrWhiteSpace(adminPassword)) return;

        if (await userManager.FindByEmailAsync(adminEmail) is null)
        {
            var admin = new ApplicationUser
            {
                UserName = config["Seed:AdminUserName"] ?? "admin",
                Email = adminEmail,
                EmailConfirmed = true,
            };
            var result = await userManager.CreateAsync(admin, adminPassword);
            if (result.Succeeded)
            {
                await userManager.AddToRolesAsync(admin, [Roles.User, Roles.Admin]);
                logger.LogInformation("Створено адміністратора {Email}", adminEmail);
            }
            else
            {
                logger.LogError("Не вдалося створити адміністратора: {Errors}", string.Join("; ", result.Errors.Select(e => e.Description)));
            }
        }
    }

    public Task StopAsync(CancellationToken ct) => Task.CompletedTask;
}
