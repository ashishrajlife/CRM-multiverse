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
        // Super Admin — sab kuch
        if (user.FindFirst("IsSuperAdmin")?.Value == "true")
            return true;

        return user.FindAll("permission")
            .Any(c => c.Value == permission);
    }

    public IEnumerable<string> GetPermissions(ClaimsPrincipal user)
    {
        return user.FindAll("permission").Select(c => c.Value);
    }
}