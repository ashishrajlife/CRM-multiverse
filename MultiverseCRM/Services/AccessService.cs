using System.Security.Claims;
using MultiverseCRM.Data;

namespace MultiverseCRM.Services;

/// <summary>Resolved access info for the current user. Built once per request.</summary>
public sealed class AccessContext
{
    private readonly HashSet<string> _perms;
    private readonly Func<string, bool> _hasFeature;
    private readonly IPermissionService _permService;
    private readonly ClaimsPrincipal _user;

    public AccessContext(bool isSuperAdmin, int level, string dataScope,
                         HashSet<string> perms, Func<string, bool> hasFeature,
                         IPermissionService permService, ClaimsPrincipal user)
    {
        IsSuperAdmin = isSuperAdmin;
        Level = level;
        DataScope = dataScope;
        _perms = perms;
        _hasFeature = hasFeature;
        _permService = permService;
        _user = user;
    }

    public bool IsSuperAdmin { get; }
    public int Level { get; }
    public string DataScope { get; }

        public bool HasPermission(string? perm) =>
        perm == null || IsSuperAdmin || _permService.HasPermission(_user, perm);

    public bool HasFeature(string? feature) =>
        feature == null || _hasFeature(feature);

    /// <summary>The 3 gates: plan feature -> permission -> hierarchy level.</summary>
        /// <summary>
    /// 3 gates — but if a Permission is explicitly configured, the Level gate is
    /// bypassed. Rationale: when a role has been granted an explicit permission
    /// claim, the hierarchy-level restriction is redundant and blocks custom roles
    /// (whose default Level=3) from ever seeing Addon modules that declare MaxLevel=2.
    /// </summary>
    public bool Can(ModuleDef m)
    {
        if (IsSuperAdmin) return true;

        // Permission explicitly configured → feature + permission only, skip Level
        if (!string.IsNullOrWhiteSpace(m.Permission))
            return HasFeature(m.Feature) && HasPermission(m.Permission);

        // Legacy (permission == null) → 3-gate check
        return HasFeature(m.Feature) && Level <= m.MaxLevel;
    }

    public bool Can(string moduleKey)
    {
        var m = ModuleRegistry.Find(moduleKey);
        return m != null && Can(m);
    }

    public IEnumerable<ModuleDef> Visible(string group) =>
        ModuleRegistry.All.Where(m => m.Group == group && Can(m));
}

public interface IAccessService
{
    Task<AccessContext> GetAsync();
}

public class AccessService : IAccessService
{
    private readonly IHttpContextAccessor _http;
    private readonly IPlanFeatureService _features;
    private AccessContext? _cached;

    public AccessService(IHttpContextAccessor http, IPlanFeatureService features)
    {
        _http = http;
        _features = features;
    }

   public async Task<AccessContext> GetAsync()
    {
        if (_cached != null) return _cached;

        var user = _http.HttpContext?.User ?? new ClaimsPrincipal();
        var isSuper = user.FindFirst("IsSuperAdmin")?.Value == "true";
        var role = user.FindFirst(ClaimTypes.Role)?.Value ?? "";

        var level = int.TryParse(user.FindFirst("HierarchyLevel")?.Value, out var l) && l > 0
            ? l
            : RoleTemplates.GetLevel(role);

        var scope = user.FindFirst("DataScope")?.Value ?? "Own";
        var perms = user.FindAll("permission").Select(c => c.Value).ToHashSet();

        Func<string, bool> hasFeature = _ => false;
        if (user.Identity?.IsAuthenticated == true && !isSuper)
        {
            var f = await _features.GetFeaturesAsync();
            var ci = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in f) ci[kv.Key] = kv.Value;

            // Empty dictionary = SuperPlan = all features enabled
            hasFeature = key => string.IsNullOrWhiteSpace(key)
                                || ci.Count == 0
                                || (ci.TryGetValue(key, out var enabled) && enabled);
        }

        var permSvc = _http.HttpContext?.RequestServices.GetRequiredService<IPermissionService>()
                    ?? new PermissionService();

        var ctx = new AccessContext(isSuper, level, scope, perms, hasFeature, permSvc, user);
        return _cached = ctx;
    }

        private static async Task<IEnumerable<string>> DebugFeatureKeys(IPlanFeatureService f)
    {
        var d = await f.GetFeaturesAsync();
        return d.Where(kv => kv.Value).Select(kv => kv.Key);
    }
}