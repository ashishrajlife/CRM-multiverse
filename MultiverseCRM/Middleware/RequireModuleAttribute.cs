using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;
using MultiverseCRM.Data;
using MultiverseCRM.Services;

namespace MultiverseCRM.Middleware;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false)]
public sealed class RequireModuleAttribute : Attribute, IAsyncAuthorizationFilter
{
    private readonly string _moduleKey;

    public RequireModuleAttribute(string moduleKey) => _moduleKey = moduleKey;

    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var user = context.HttpContext.User;
        

        if (user.Identity?.IsAuthenticated != true)
        {
            context.Result = new RedirectToActionResult("Login", "Account", null);
            return;
        }

        var access = await context.HttpContext.RequestServices
            .GetRequiredService<IAccessService>()
            .GetAsync();

        var module = ModuleRegistry.Find(_moduleKey);
        var allowed = module != null && access.Can(module);

         // TEMP DEBUG
        Console.WriteLine($"[RequireModule] key='{_moduleKey}', found={module != null}, " +
            $"perm='{module?.Permission}', allowed={allowed}");


        if (allowed) return;

        if (context.HttpContext.Request.Headers["X-Requested-With"] == "XMLHttpRequest")
        {
            context.Result = new JsonResult(new { success = false, message = "Access denied Please confirm Permission for the Operation!" })
            {
                StatusCode = 403
            };
            return;
        }

        context.Result = new RedirectToActionResult("AccessDenied", "Account", null);
    }
}