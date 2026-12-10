
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;
using MultiverseCRM.Services;

namespace MultiverseCRM.Middleware;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false)]
public sealed class RequireModuleAttribute : Attribute, IAsyncAuthorizationFilter
{
    private readonly string _moduleKey;
    private readonly int? _maxLevel;

    public RequireModuleAttribute(string moduleKey)
    {
        _moduleKey = moduleKey;
    }

    public RequireModuleAttribute(string moduleKey, int maxLevel)
    {
        _moduleKey = moduleKey;
        _maxLevel = maxLevel;
    }

    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        if (context.HttpContext.User.Identity?.IsAuthenticated != true)
        {
            context.Result = new RedirectToActionResult("Login", "Account", null);
            return;
        }

        var access = await context.HttpContext.RequestServices
            .GetRequiredService<IAccessService>()
            .GetAsync();

        var module = ModuleRegistry.Find(_moduleKey);

        var allowed = module != null && access.Can(module);

        // Optional attribute-level hierarchy override
        if (allowed && _maxLevel.HasValue && !access.IsSuperAdmin)
        {
            allowed = access.Level <= _maxLevel.Value;
        }

        if (allowed)
            return;

        if (context.HttpContext.Request.Headers["X-Requested-With"] == "XMLHttpRequest")
        {
            context.Result = new JsonResult(new
            {
                success = false,
                message = "Access denied."
            })
            {
                StatusCode = 403
            };

            return;
        }

        context.Result = new RedirectToActionResult(
            "AccessDenied", "Account", null);
    }
}
