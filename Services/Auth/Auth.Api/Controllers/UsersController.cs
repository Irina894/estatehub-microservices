using System.Security.Claims;
using Auth.Api.Contracts;
using Auth.Api.Data;
using Auth.Api.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Auth.Api.Controllers;

[ApiController]
[Route("users")]
[Authorize]
public class UsersController(
    UserManager<ApplicationUser> users, RoleManager<IdentityRole> roles, ApplicationDbContext db) : ControllerBase
{
    private string? CurrentUserId => User.FindFirstValue("sub");

    /// <summary>"Owner або Admin": userId з токена збігається з {id}, або користувач - Admin.</summary>
    private bool IsOwnerOrAdmin(string id) => User.IsInRole(Roles.Admin) || CurrentUserId == id;

    private static UserDto ToDto(ApplicationUser u) =>
        new(u.Id, u.UserName, u.Email, u.EmailConfirmed, u.PhoneNumber, u.CreatedAt);

    [HttpGet, Authorize(Roles = Roles.Admin)]
    public async Task<ActionResult<IReadOnlyList<UserDto>>> GetAll() =>
        Ok(await users.Users.OrderBy(u => u.UserName).Select(u => ToDto(u)).ToListAsync());

    [HttpGet("{id}")]
    public async Task<ActionResult<UserDto>> Get(string id)
    {
        if (!IsOwnerOrAdmin(id)) return Forbid();
        var user = await users.FindByIdAsync(id);
        return user is null ? NotFound() : Ok(ToDto(user));
    }

    [HttpPut("{id}")]
    public async Task<ActionResult<UserDto>> Update(string id, UpdateUserRequest request)
    {
        if (!IsOwnerOrAdmin(id)) return Forbid();
        var user = await users.FindByIdAsync(id);
        if (user is null) return NotFound();

        if (request.Email is not null && request.Email != user.Email)
        {
            var r = await users.SetEmailAsync(user, request.Email);   // скидає EmailConfirmed
            if (!r.Succeeded) return BadRequest(new { errors = r.Errors.Select(e => e.Description) });
        }
        if (request.PhoneNumber is not null)
        {
            var r = await users.SetPhoneNumberAsync(user, request.PhoneNumber);
            if (!r.Succeeded) return BadRequest(new { errors = r.Errors.Select(e => e.Description) });
        }
        return Ok(ToDto(user));
    }

    [HttpDelete("{id}"), Authorize(Roles = Roles.Admin)]
    public async Task<IActionResult> Delete(string id)
    {
        if (id == CurrentUserId) return BadRequest(new { error = "Не можна видалити власний акаунт" });
        var user = await users.FindByIdAsync(id);
        if (user is null) return NotFound();

        var result = await users.DeleteAsync(user);   // refresh tokens видаляються каскадом
        return result.Succeeded ? NoContent() : BadRequest(new { errors = result.Errors.Select(e => e.Description) });
    }

    /// <summary>Історія refresh tokens (без самих токенів і хешів).</summary>
    [HttpGet("{id}/refresh-tokens")]
    public async Task<ActionResult<IReadOnlyList<RefreshTokenDto>>> GetRefreshTokens(string id)
    {
        if (!IsOwnerOrAdmin(id)) return Forbid();
        if (await users.FindByIdAsync(id) is null) return NotFound();

        var now = DateTime.UtcNow;
        var list = await db.RefreshTokens
            .Where(t => t.UserId == id)
            .OrderByDescending(t => t.CreatedAt)
            .ToListAsync();

        return Ok(list.Select(t => new RefreshTokenDto(
            t.Id, t.CreatedAt, t.ExpiresAt, t.RevokedAt, t.RevokedReason, t.IsActive(now), t.CreatedByIp)).ToList());
    }

    [HttpGet("{id}/roles")]
    public async Task<ActionResult<IReadOnlyList<string>>> GetRoles(string id)
    {
        var user = await users.FindByIdAsync(id);
        return user is null ? NotFound() : Ok((await users.GetRolesAsync(user)).ToList());
    }

    [HttpPost("{id}/roles"), Authorize(Roles = Roles.Admin)]
    public async Task<IActionResult> AssignRole(string id, AssignRoleRequest request)
    {
        var user = await users.FindByIdAsync(id);
        if (user is null) return NotFound();
        if (!await roles.RoleExistsAsync(request.Role)) return BadRequest(new { error = $"Роль '{request.Role}' не існує" });

        var result = await users.AddToRoleAsync(user, request.Role);
        return result.Succeeded ? NoContent() : BadRequest(new { errors = result.Errors.Select(e => e.Description) });
    }

    [HttpDelete("{id}/roles/{role}"), Authorize(Roles = Roles.Admin)]
    public async Task<IActionResult> RemoveRole(string id, string role)
    {
        var user = await users.FindByIdAsync(id);
        if (user is null) return NotFound();

        var result = await users.RemoveFromRoleAsync(user, role);
        return result.Succeeded ? NoContent() : BadRequest(new { errors = result.Errors.Select(e => e.Description) });
    }
}
