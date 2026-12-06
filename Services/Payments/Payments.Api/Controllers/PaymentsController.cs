using Microsoft.AspNetCore.Mvc;
using Platform.Security;

namespace Payments.Api.Controllers;

/// <summary>
/// Заглушки платежів: бізнес-логіки немає, мета - показати локальну перевірку permissions.
/// До платежів має доступ ЛИШЕ admin (Keycloak: жодна інша роль не отримує payments:*).
/// </summary>
[ApiController]
[Route("api/[controller]")]
public class PaymentsController : ControllerBase
{
    [HttpGet]
    [RequirePermission(Permissions.Payments.Read)]
    public IActionResult GetAll() => Ok(new[]
    {
        new { id = Guid.Parse("11111111-1111-1111-1111-111111111111"), applicationId = Guid.Empty, amount = 1500m, status = "processed" },
        new { id = Guid.Parse("22222222-2222-2222-2222-222222222222"), applicationId = Guid.Empty, amount = 300m, status = "refunded" },
    });

    [HttpPost("process")]
    [RequirePermission(Permissions.Payments.Process)]
    public IActionResult Process([FromBody] PaymentRequest request) =>
        Ok(new { id = Guid.NewGuid(), request.ApplicationId, request.Amount, status = "processed" });

    [HttpPost("refund")]
    [RequirePermission(Permissions.Payments.Refund)]
    public IActionResult Refund([FromBody] PaymentRequest request) =>
        Ok(new { id = Guid.NewGuid(), request.ApplicationId, request.Amount, status = "refunded" });
}

public sealed record PaymentRequest(Guid ApplicationId, decimal Amount);
