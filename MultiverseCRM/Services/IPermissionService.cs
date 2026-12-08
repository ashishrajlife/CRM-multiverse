using System.Security.Claims;

namespace MultiverseCRM.Services;

public interface IPermissionService
{
    bool HasPermission(ClaimsPrincipal user, string permission);
    IEnumerable<string> GetPermissions(ClaimsPrincipal user);
}

public class PermissionService : IPermissionService
{
    public bool HasPermission(ClaimsPrincipal user, string permission)
    {
        // 1. Not authenticated → no permission
        if (user?.Identity?.IsAuthenticated != true)
            return false;

        // 2. SuperAdmin bypass
        if (user.FindFirst("IsSuperAdmin")?.Value == "true")
            return true;

        // 3. Invalid permission string
        if (string.IsNullOrWhiteSpace(permission))
            return false;

        // 4. Direct claim check
        if (user.HasClaim("permission", permission))
            return true;

        // 5. Alias: quotations.* → financial.* (backward compat)
        if (permission.StartsWith("quotations.", StringComparison.OrdinalIgnoreCase))
        {
            var alias = "financial." + permission.Substring("quotations.".Length);
            if (user.HasClaim("permission", alias))
                return true;
        }

        // 6. Reverse alias: financial.* → quotations.* (future-proof)
        if (permission.StartsWith("financial.", StringComparison.OrdinalIgnoreCase))
        {
            var alias = "quotations." + permission.Substring("financial.".Length);
            if (user.HasClaim("permission", alias))
                return true;
        }

        return false;
    }

    public IEnumerable<string> GetPermissions(ClaimsPrincipal user)
    {
        if (user?.Identity?.IsAuthenticated != true)
            return Enumerable.Empty<string>();

        return user.FindAll("permission").Select(c => c.Value).Distinct();
    }
}