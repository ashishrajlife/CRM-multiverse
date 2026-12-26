using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MultiverseCRM.Data;
using MultiverseCRM.Middleware;
using MultiverseCRM.Services;

namespace MultiverseCRM.Controllers;

[ApiController]
[Route("api/mobile/dashboard")]
[Authorize(AuthenticationSchemes = "MobileJwt")]
[RequirePermission("leads.view")]
public class MobileDashboardController : ControllerBase
{
    private readonly AppDbContext _context;
    private readonly ILookupService _lookups;

    public MobileDashboardController(AppDbContext context, ILookupService lookups)
    {
        _context = context;
        _lookups = lookups;
    }

    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        var today = DateTime.UtcNow.AddMinutes(330).Date; // IST
        var weekAgo = today.AddDays(-7);
        var leads = _context.Leads.AsNoTracking();

        var counts = await leads.GroupBy(l => l.Status)
            .Select(g => new { g.Key, C = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.C, ct);

        var total = counts.Values.Sum();
        var newThisWeek = await leads.CountAsync(l => l.CreatedAt >= weekAgo, ct);
        var unassigned = await leads.CountAsync(l => l.Staff == null || l.Staff == "", ct);

        var statuses = (await _lookups.GetAsync("Status")).ToList();
        var colors = statuses.ToDictionary(s => s.Value, s => s.Color ?? "#64748b");
        string ColorOf(string? s) => colors.GetValueOrDefault(s ?? "", "#64748b");

        var pipeline = statuses.Select(s =>
        {
            var n = counts.GetValueOrDefault(s.Value);
            return new { Name = s.Label ?? s.Value, Count = n, Color = ColorOf(s.Value),
                         Progress = total == 0 ? 0 : (double)n / total };
        }).ToList();

        var sourceRows = await leads.Where(l => l.Source != null && l.Source != "")
            .GroupBy(l => l.Source!)
            .Select(g => new { Name = g.Key, Count = g.Count() })
            .OrderByDescending(x => x.Count).Take(6).ToListAsync(ct);

        var sourceTotal = sourceRows.Sum(x => x.Count);
        var palette = new[] { "#2F5BEA", "#B08A4A", "#14b8a6", "#f59e0b", "#ef4444", "#8b5cf6" };
        var sources = sourceRows.Select((s, i) => new
        {
            s.Name, s.Count, Color = palette[i % palette.Length],
            Progress = (double)s.Count / sourceTotal
        });

        // Same 30-day tolerance rule as the web dashboard
        var followUps = await leads.Where(l => l.RemarkDate != null)
            .OrderBy(l => l.RemarkDate)
            .Select(l => new { l.FullName, l.Phone, l.Status, l.RemarkDate, l.LatestRemark })
            .ToListAsync(ct);

        var diffs = followUps.Select(f => (f, days: (f.RemarkDate!.Value.Date - today).Days)).ToList();
        var due = diffs.Where(x => x.days <= 0 && x.days > -30).Select(x => x.f).ToList();
        var overdueCount = diffs.Count(x => x.days <= -30);

        var recent = await leads.OrderByDescending(l => l.CreatedAt).Take(10).ToListAsync(ct);

        var activity = await _context.ActivityEvents.AsNoTracking()
            .OrderByDescending(e => e.Id).Take(8).ToListAsync(ct);

        var closed = statuses.LastOrDefault();

        return Ok(new
        {
            TotalLeads = total,
            NewThisWeek = newThisWeek,
            Unassigned = unassigned,
            ClosedLabel = closed?.Label ?? closed?.Value ?? "Closed",
            ClosedCount = closed == null ? 0 : counts.GetValueOrDefault(closed.Value),
            DueTodayCount = Math.Min(due.Count, 20),
            OverdueCount = overdueCount,
            TaskCount = Math.Min(due.Count, 20) + Math.Min(overdueCount, 10),
            DueToday = due.Take(20).Select(f => new
            {
                Title = f.FullName ?? "—", Subtitle = f.LatestRemark ?? f.Phone ?? "No details",
                Tag = f.Status, Color = ColorOf(f.Status)
            }),
            Sources = sources,
            Pipeline = pipeline,
            RecentLeads = recent.Select(l => new
            {
                Title = l.FullName, Subtitle = $"{l.Phone} · {l.CreatedAt:dd MMM}",
                Tag = l.Status, Color = ColorOf(l.Status)
            }),
            Activity = activity.Select(a => new
            {
                a.Title,
                Subtitle = $"{a.Action} · {a.Detail}".TrimEnd(' ', '·'),
                Tag = $"{a.ActorDisplayName ?? a.ActorUserName ?? "System"} · {a.CreatedUtc.AddMinutes(330):dd MMM, hh:mm tt}",
                Color = "#64748b"
            })
        });
    }
}