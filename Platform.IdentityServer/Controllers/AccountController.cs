using Duende.IdentityServer.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Platform.IdentityServer.Data;
using Platform.IdentityServer.Models;

namespace Platform.IdentityServer.Controllers;

/// <summary>Сторінки логіну й виходу для Authorization Code Flow (мінімальний аналог Quickstart UI).</summary>
public class AccountController(
    SignInManager<ApplicationUser> signInManager, IIdentityServerInteractionService interaction) : Controller
{
    [HttpGet]
    public IActionResult Login(string? returnUrl) => View(new LoginViewModel { ReturnUrl = returnUrl });

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginViewModel model)
    {
        if (!ModelState.IsValid) return View(model);

        var result = await signInManager.PasswordSignInAsync(model.Username, model.Password, isPersistent: false, lockoutOnFailure: true);
        if (result.Succeeded)
        {
            // returnUrl перевіряє IdentityServer: це захист від open redirect
            if (!string.IsNullOrEmpty(model.ReturnUrl) && interaction.IsValidReturnUrl(model.ReturnUrl))
                return Redirect(model.ReturnUrl);
            return Redirect("~/");
        }

        ModelState.AddModelError(string.Empty, result.IsLockedOut ? "Акаунт заблоковано" : "Невірний логін або пароль");
        return View(model);
    }

    [HttpGet]
    public async Task<IActionResult> Logout(string? logoutId)
    {
        var context = await interaction.GetLogoutContextAsync(logoutId, HttpContext.RequestAborted);
        await signInManager.SignOutAsync();
        return string.IsNullOrEmpty(context?.PostLogoutRedirectUri) ? Redirect("~/") : Redirect(context.PostLogoutRedirectUri);
    }
}
