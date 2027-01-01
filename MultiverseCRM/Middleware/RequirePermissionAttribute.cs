using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using MultiverseCRM.Services;

namespace MultiverseCRM.Middleware;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
public class RequirePermissionAttribute : Attribute, IAuthorizationFilter
{
    private readonly string _permission;

    public RequirePermissionAttribute(string permission) => _permission = permission;

    public void OnAuthorization(AuthorizationFilterContext context)
    {
        var permissionService = context.HttpContext.RequestServices
            .GetRequiredService<IPermissionService>();

            var has = permissionService.HasPermission(context.HttpContext.User, _permission);
            Console.WriteLine($"[RequirePermission] perm='{_permission}', has={has}, " +
        $"userPerms={string.Join(",", context.HttpContext.User.FindAll("permission").Select(c => c.Value))}");

        if (!permissionService.HasPermission(context.HttpContext.User, _permission))
        {
            // AJAX request? JSON error
            if (context.HttpContext.Request.Headers["X-Requested-With"] == "XMLHttpRequest")
            {
                context.Result = new JsonResult(new { success = false, message = "Access denied." })
                {
                    StatusCode = 403
                };
                return;
            }

            // Normal request — 403 page ya redirect
            context.Result = new RedirectToActionResult("AccessDenied", "Account", null);
        }
        
    }
}