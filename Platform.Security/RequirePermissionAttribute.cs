using Microsoft.AspNetCore.Authorization;

namespace Platform.Security;

/// <summary>
/// [RequirePermission("deals:update")] - endpoint (або gRPC-сервіс) доступний лише з цим permission.
/// Під капотом це [Authorize(Policy = "deals:update")]: політику на кожен permission реєструє AddPlatformPermissions().
/// 401 - немає/невалідний токен, 403 - токен валідний, але permission відсутній.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
public sealed class RequirePermissionAttribute : AuthorizeAttribute
{
    public RequirePermissionAttribute(string permission) : base(permission) => Permission = permission;

    public string Permission { get; }
}
