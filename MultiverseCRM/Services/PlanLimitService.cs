using Microsoft.EntityFrameworkCore;
using MultiverseCRM.Data;
using static MultiverseCRM.Services.PlanLimitService;

namespace MultiverseCRM.Services;

public record LimitResult(string Resource, int Current, int Max, bool Expired = false)
{
    public bool Reached => Expired || Current >= Max;
    public string Message => Expired
        ? "Your plan has expired."
        : $"{Resource} limit reached ({Current}/{Max}).";
}

public record PlanSummary(string PlanName, decimal Price, int Users, int MaxUsers, int Leads, int MaxLeads, DateTime? ExpiresAt, DateTime? StartedAt = null)
{
    public bool UsersReached => Users >= MaxUsers;
    public bool LeadsReached => Leads >= MaxLeads;
    public int? DaysLeft => ExpiresAt.HasValue
        ? (int)Math.Ceiling((ExpiresAt.Value - DateTime.UtcNow).TotalDays) : null;
    public bool Expired => ExpiresAt.HasValue && ExpiresAt.Value <= DateTime.UtcNow;
    public bool Expiring => ExpiresAt.HasValue && !Expired && ExpiresAt.Value <= DateTime.UtcNow.AddDays(3);
    public bool NeedsAttention => UsersReached || LeadsReached || Expired || Expiring;
}

public interface IPlanLimitService
{
    Task<LimitResult> CheckUsersAsync();
    Task<LimitResult> CheckLeadsAsync();
    Task<PlanSummary> GetSummaryAsync();
    Task<bool> IsExpiryWarningAsync();
}

public class PlanLimitService : IPlanLimitService
{
    private readonly AppDbContext _db;
    private readonly ITenantProvider _tenant;

    public PlanLimitService(AppDbContext db, ITenantProvider tenant)
    {
        _db = db;
        _tenant = tenant;
    }

    private async Task<(int Max, bool Expired)> GetLimitAsync(Func<MultiverseCRM.Models.Plan, int> pick)
    {
        var t = await _db.Tenants.IgnoreQueryFilters()
            .Where(x => x.Id == _tenant.TenantId)
            .Select(x => new { x.TrialEndsAt, x.Plan })
            .FirstOrDefaultAsync();

        if (t == null) return (0, false);

        var expired = t.TrialEndsAt.HasValue && t.TrialEndsAt.Value <= DateTime.UtcNow;
        return (pick(t.Plan), expired);
    }

    public async Task<LimitResult> CheckUsersAsync()
    {
        var (max, expired) = await GetLimitAsync(p => p.MaxUsers);
        return new("Users", await _db.Users.CountAsync(), max, expired);
    }

    public async Task<LimitResult> CheckLeadsAsync()
    {
        var (max, expired) = await GetLimitAsync(p => p.MaxLeads);
        return new("Leads", await _db.Leads.CountAsync(), max, expired);
    }

    public async Task<PlanSummary> GetSummaryAsync()
    {
        var t = await _db.Tenants.IgnoreQueryFilters()
            .Where(x => x.Id == _tenant.TenantId)
           .Select(x => new { x.TrialEndsAt, x.PlanStartedAt, x.CreatedAt, x.Plan.Name, x.Plan.Price, x.Plan.MaxUsers, x.Plan.MaxLeads })
            .FirstOrDefaultAsync();

        var users = await _db.Users.CountAsync();
        var leads = await _db.Leads.CountAsync();

        return t == null
            ? new PlanSummary("-", 0, users, 0, leads, 0, null, null)
           : new PlanSummary(t.Name, t.Price, users, t.MaxUsers, leads, t.MaxLeads, t.TrialEndsAt, t.PlanStartedAt ?? t.CreatedAt);
    }

    public async Task<bool> IsExpiryWarningAsync()
    {
        var ends = await _db.Tenants.IgnoreQueryFilters()
            .Where(t => t.Id == _tenant.TenantId)
            .Select(t => t.TrialEndsAt)
            .FirstOrDefaultAsync();

        return ends.HasValue && ends.Value <= DateTime.UtcNow.AddDays(3);
    }
}