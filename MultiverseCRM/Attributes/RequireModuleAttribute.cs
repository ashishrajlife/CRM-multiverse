using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace MultiverseCRM.Attributes;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public class RequireModuleAttribute : Attribute, IAuthorizationFilter
{
    private readonly string? _perm;
    private readonly int _maxLevel;

    public RequireModuleAttribute(string? permission = null, int maxLevel = 3)
    {
        _perm = permission;
        _maxLevel = maxLevel;
    }

    public void OnAuthorization(AuthorizationFilterContext ctx)
    {
        var user = ctx.HttpContext.User;
        if (user.Identity?.IsAuthenticated != true)
        {
            ctx.Result = new ChallengeResult("MyCookieAuth");
            return;
        }

        if (user.FindFirst("IsSuperAdmin")?.Value == "true") return;

        var level = int.TryParse(user.FindFirst("HierarchyLevel")?.Value, out var l) ? l : 3;
        if (level > _maxLevel)
        {
            ctx.Result = new ForbidResult();
            return;
        }

        if (_perm != null && !user.FindAll("permission").Any(c => c.Value == _perm))
        {
            ctx.Result = new ForbidResult();
        }
    }
}