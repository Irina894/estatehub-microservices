using Microsoft.AspNetCore.Mvc;

namespace Platform.IdentityServer.Controllers;

public class HomeController : Controller
{
    public IActionResult Index() => View();
}
