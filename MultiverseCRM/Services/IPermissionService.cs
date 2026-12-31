using System.Security.Claims;
using MultiverseCRM.Data;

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
        if (user?.Identity?.IsAuthenticated != true) return false;
        if (user.FindFirst("IsSuperAdmin")?.Value == "true") return true;
        if (string.IsNullOrWhiteSpace(permission)) return false;

        // Direct + alias-equivalents check
        return PermissionRegistry.ExpandAliases(permission)
            .Any(key => user.HasClaim("permission", key));
    }

    public IEnumerable<string> GetPermissions(ClaimsPrincipal user)
    {
        if (user?.Identity?.IsAuthenticated != true)
            return Enumerable.Empty<string>();

        return user.FindAll("permission")
                   .Select(c => c.Value)
                   .Distinct(StringComparer.OrdinalIgnoreCase);
    }
}