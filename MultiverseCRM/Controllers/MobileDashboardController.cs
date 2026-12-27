using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MultiverseCRM.Data;
using MultiverseCRM.Services;

namespace MultiverseCRM.Controllers;

[ApiController]
[Route("api/mobile/dashboard")]
[Authorize(AuthenticationSchemes = "MobileJwt")]
public class MobileDashboardController : ControllerBase
{
    private readonly AppDbContext _context;
    private readonly ILookupService _lookups;
    private readonly IPermissionService _permissions;

    public MobileDashboardController(AppDbContext context, ILookupService lookups, IPermissionService permissions)
    {
        _context = context;
        _lookups = lookups;
        _permissions = permissions;
    }

    // userId = 0 means "All users" (admin) or "My team" (manager)
    [HttpGet]
    public async Task<IActionResult> Get(int userId, CancellationToken ct)
    {
        var myId = int.Parse(User.FindFirst("UserId")!.Value);
        var tenantId = int.Parse(User.FindFirst("TenantId")!.Value);
        var all = string.Equals(User.FindFirst("DataScope")?.Value, "All", StringComparison.OrdinalIgnoreCase);

        var members = await _context.Users.AsNoTracking()
            .Where(u => u.TenantId == tenantId && u.IsActive && !u.IsSuperAdmin &&
                        (all || u.Id == myId || u.ReportsToUserId == myId))
            .OrderBy(u => u.FullName)
            .Select(u => new { u.Id, Name = u.FullName, u.Username })
            .ToListAsync(ct);

        var selected = members.FirstOrDefault(m => m.Id == userId);
        if (userId != 0 && selected == null) return Forbid("MobileJwt"); // not in your team
        if (!all && members.Count == 1) selected = members[0];

        var options = members.Select(m => new { m.Id, m.Name }).ToList();
        if (all || members.Count > 1)
            options.Insert(0, new { Id = 0, Name = (string?)(all ? "All users" : "My team") }!);

        var canLeads = _permissions.HasPermission(User, "leads.view");
        var everything = all && selected == null;
        var names = selected != null ? new List<string?> { selected.Name } : members.Select(m => (string?)m.Name).ToList();
        var logins = selected != null ? new List<string?> { selected.Username } : members.Select(m => (string?)m.Username).ToList();

        var leads = _context.Leads.AsNoTracking()
            .Where(l => canLeads && (everything || names.Contains(l.Staff)));

        var today = DateTime.UtcNow.AddMinutes(330).Date; // IST
        var weekAgo = today.AddDays(-7);

        var counts = await leads.GroupBy(l => l.Status)
            .Select(g => new { g.Key, C = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.C, ct);
        var total = counts.Values.Sum();

        var statuses = (await _lookups.GetAsync("Status")).ToList();
        string ColorOf(string? s) => statuses.FirstOrDefault(x => x.Value == s)?.Color ?? "#64748b";
        var closed = statuses.LastOrDefault();

        // same rule as web: up to 30 days late still counts as "today"
        var followUps = await leads.Where(l => l.RemarkDate != null)
            .OrderBy(l => l.RemarkDate)
            .Select(l => new { l.FullName, l.Phone, l.Status, l.Staff, l.RemarkDate, l.LatestRemark })
            .ToListAsync(ct);
        var diffs = followUps.Select(f => (f, days: (f.RemarkDate!.Value.Date - today).Days)).ToList();
        var due = diffs.Where(x => x.days <= 0 && x.days > -30).Select(x => x.f).ToList();

        var sourceRows = await leads.Where(l => l.Source != null && l.Source != "")
            .GroupBy(l => l.Source!)
            .Select(g => new { Name = g.Key, Count = g.Count() })
            .OrderByDescending(x => x.Count).Take(6).ToListAsync(ct);
        var sourceTotal = sourceRows.Sum(x => x.Count);
        var palette = new[] { "#EA580C", "#2F5BEA", "#14b8a6", "#f59e0b", "#ef4444", "#8b5cf6" };

        var recent = await leads.OrderByDescending(l => l.CreatedAt).Take(10).ToListAsync(ct);

        var activity = await _context.ActivityEvents.AsNoTracking()
            .Where(e => canLeads && (everything || logins.Contains(e.ActorUserName)))
            .OrderByDescending(e => e.Id).Take(8).ToListAsync(ct);

        return Ok(new
        {
            Users = options,
            CanLeads = canLeads,
            TotalLeads = total,
            NewThisWeek = await leads.CountAsync(l => l.CreatedAt >= weekAgo, ct),
            Unassigned = await leads.CountAsync(l => l.Staff == null || l.Staff == "", ct),
            ClosedLabel = closed?.Label ?? closed?.Value ?? "Closed",
            ClosedCount = closed == null ? 0 : counts.GetValueOrDefault(closed.Value),
            DueTodayCount = due.Count,
            OverdueCount = diffs.Count(x => x.days <= -30),
            UpcomingCount = diffs.Count(x => x.days > 0),
            DueToday = due.Take(20).Select(f => new
            {
                Title = f.FullName, Subtitle = f.LatestRemark ?? f.Phone,
                Tag = $"{f.Status} · {f.Staff}", Color = ColorOf(f.Status)
            }),
            Sources = sourceRows.Select((s, i) => new
            {
                s.Name, s.Count, Color = palette[i % palette.Length],
                Progress = (double)s.Count / sourceTotal
            }),
            Pipeline = statuses.Select(s => new
            {
                Name = s.Label ?? s.Value,
                Count = counts.GetValueOrDefault(s.Value),
                Color = s.Color ?? "#64748b",
                Progress = total == 0 ? 0 : (double)counts.GetValueOrDefault(s.Value) / total
            }),
            RecentLeads = recent.Select(l => new
            {
                Title = l.FullName, Subtitle = $"{l.Phone} · {l.CreatedAt:dd MMM}",
                Tag = $"{l.Status} · {l.Staff}", Color = ColorOf(l.Status)
            }),
            Activity = activity.Select(a => new
            {
                a.Title, Subtitle = $"{a.Action} · {a.Detail}",
                Tag = $"{a.ActorDisplayName ?? a.ActorUserName ?? "System"} · {a.CreatedUtc.AddMinutes(330):dd MMM, hh:mm tt}",
                Color = "#8A7A68"
            })
        });
    }
}