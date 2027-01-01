using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using MultiverseCRM.Data;

namespace MultiverseCRM.Services;

public class TeamScopeService : ITeamScopeService
{
    private readonly AppDbContext _context;
    private readonly IHttpContextAccessor _http;
    private readonly ITenantProvider _tenant;

    private HashSet<int>? _cachedUserIds;
    private HashSet<string>? _cachedUsernames;

    public TeamScopeService(
        AppDbContext context,
        IHttpContextAccessor http,
        ITenantProvider tenant)
    {
        _context = context;
        _http = http;
        _tenant = tenant;
    }

    private ClaimsPrincipal User => _http.HttpContext?.User ?? new ClaimsPrincipal();

    public bool IsAdmin =>
        User.FindFirst("IsSuperAdmin")?.Value == "true"
        || string.Equals(User.FindFirst(ClaimTypes.Role)?.Value, "Admin", StringComparison.OrdinalIgnoreCase)
        || string.Equals(User.FindFirst(ClaimTypes.Role)?.Value, "TenantAdmin", StringComparison.OrdinalIgnoreCase);

    public bool IsManager =>
        !IsAdmin && string.Equals(User.FindFirst(ClaimTypes.Role)?.Value, "Manager", StringComparison.OrdinalIgnoreCase);

    public async Task<HashSet<int>> GetVisibleUserIdsAsync()
    {
        if (_cachedUserIds != null) return _cachedUserIds;

        if (!_tenant.HasTenant)
            return _cachedUserIds = new HashSet<int>();

        if (IsAdmin)
        {
            var allIds = await _context.Users
                .Where(u => u.TenantId == _tenant.TenantId)
                .Select(u => u.Id)
                .ToListAsync();
            return _cachedUserIds = allIds.ToHashSet();
        }

        var currentUserId = int.TryParse(User.FindFirst("UserId")?.Value, out var uid) ? uid : 0;
        if (currentUserId <= 0)
            return _cachedUserIds = new HashSet<int>();

        if (IsManager)
        {
            var map = await _context.Users
                .AsNoTracking()
                .Where(u => u.TenantId == _tenant.TenantId)
                .Select(u => new { u.Id, u.ReportsToUserId })
                .ToDictionaryAsync(u => u.Id, u => u.ReportsToUserId);

            var visible = new HashSet<int> { currentUserId };
            bool added;

            do
            {
                added = false;
                foreach (var u in map)
                {
                    if (u.Value.HasValue && visible.Contains(u.Value.Value) && visible.Add(u.Key))
                        added = true;
                }
            } while (added);

            return _cachedUserIds = visible;
        }

        return _cachedUserIds = new HashSet<int> { currentUserId };
    }

    public async Task<HashSet<string>> GetVisibleUsernamesAsync()
    {
        if (_cachedUsernames != null) return _cachedUsernames;

        var ids = await GetVisibleUserIdsAsync();
        if (ids.Count == 0)
            return _cachedUsernames = new HashSet<string>();

        var usernames = await _context.Users
            .Where(u => ids.Contains(u.Id))
            .Select(u => u.Username)
            .ToListAsync();

        return _cachedUsernames = usernames.ToHashSet(StringComparer.OrdinalIgnoreCase);
    }
}