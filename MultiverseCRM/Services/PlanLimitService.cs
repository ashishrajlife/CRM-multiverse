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

public record PlanSummary(string PlanName, decimal Price, int Users, int MaxUsers, int Leads, int MaxLeads, DateTime? ExpiresAt)
{
    public bool UsersReached => Users >= MaxUsers;
    public bool LeadsReached => Leads >= MaxLeads;
    public int? DaysLeft => ExpiresAt.HasValue
        ? (int)Math.Ceiling((ExpiresAt.Value - DateTime.UtcNow).TotalDays) : null;
    public bool Expired => DaysLeft is <= 0;
    public bool Expiring => DaysLeft is > 0 and <= 3;
    public bool NeedsAttention => UsersReached || LeadsReached || Expired || Expiring;
}

public interface IPlanLimitService
{
    Task<LimitResult> CheckUsersAsync();
    Task<LimitResult> CheckLeadsAsync();
    Task<PlanSummary> GetSummaryAsync();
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

    private async Task<int> GetPlanAsync(Func<MultiverseCRM.Models.Plan, int> pick)
    {
        var plan = await _db.Tenants.IgnoreQueryFilters()
            .Where(t => t.Id == _tenant.TenantId)
            .Select(t => t.Plan)
            .FirstOrDefaultAsync();
        return plan == null ? 0 : pick(plan);
    }

    public async Task<LimitResult> CheckUsersAsync() =>
        new("Users", await _db.Users.CountAsync(), await GetPlanAsync(p => p.MaxUsers));

    public async Task<LimitResult> CheckLeadsAsync() =>
        new("Leads", await _db.Leads.CountAsync(), await GetPlanAsync(p => p.MaxLeads));

    public async Task<PlanSummary> GetSummaryAsync()
    {
        var t = await _db.Tenants.IgnoreQueryFilters()
            .Where(x => x.Id == _tenant.TenantId)
            .Select(x => new { x.TrialEndsAt, x.Plan.Name, x.Plan.Price, x.Plan.MaxUsers, x.Plan.MaxLeads })
            .FirstOrDefaultAsync();

        var users = await _db.Users.CountAsync();
        var leads = await _db.Leads.CountAsync();

        return t == null
            ? new PlanSummary("-", 0, users, 0, leads, 0, null)
            : new PlanSummary(t.Name, t.Price, users, t.MaxUsers, leads, t.MaxLeads, t.TrialEndsAt);
    }
}