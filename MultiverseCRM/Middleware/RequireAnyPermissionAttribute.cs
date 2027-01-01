using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;
using MultiverseCRM.Services;

namespace MultiverseCRM.Middleware;

/// <summary>
/// Allows access if the user has ANY of the specified permissions.
/// Usage: [RequireAnyPermission("users.view", "users.manage")]
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false)]
public class RequireAnyPermissionAttribute : Attribute, IAuthorizationFilter
{
    private readonly string[] _permissions;

    public RequireAnyPermissionAttribute(params string[] permissions)
        => _permissions = permissions;

    public void OnAuthorization(AuthorizationFilterContext context)
    {
        var permService = context.HttpContext.RequestServices
            .GetRequiredService<IPermissionService>();

        if (!_permissions.Any(p => permService.HasPermission(context.HttpContext.User, p)))
        {
            // AJAX request → JSON 403
            if (context.HttpContext.Request.Headers["X-Requested-With"] == "XMLHttpRequest")
            {
                context.Result = new JsonResult(new { success = false, message = "Access denied Please confirm Permission for the Operation!" })
                {
                    StatusCode = 403
                };
                return;
            }

            // Normal request → AccessDenied page
            context.Result = new RedirectToActionResult("AccessDenied", "Account", null);
        }
    }
}