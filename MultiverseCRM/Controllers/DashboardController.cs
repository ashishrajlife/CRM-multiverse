using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MultiverseCRM.Data;
using MultiverseCRM.Middleware;
using MultiverseCRM.Models;
using MultiverseCRM.Services;
using MultiverseCRM.ViewModels;

namespace MultiverseCRM.Controllers;

[Authorize]
[RequirePermission("leads.view")] 
public class DashboardController : Controller
{
    private readonly AppDbContext _context;
    private readonly ILookupService _lookups;
    private readonly INotificationService _notifications;
    private readonly ITeamScopeService _teamScope;

    public DashboardController(
        AppDbContext context,
        ILookupService lookups,
        INotificationService notifications,
        ITeamScopeService teamScope)
    {
        _context = context;
        _lookups = lookups;
        _notifications = notifications;
        _teamScope = teamScope;
    }

    private bool IsAdminUser =>
    User.FindFirst("IsSuperAdmin")?.Value == "true"
    || string.Equals(User.FindFirst(ClaimTypes.Role)?.Value, "Admin", StringComparison.OrdinalIgnoreCase)
    || string.Equals(User.FindFirst(ClaimTypes.Role)?.Value, "TenantAdmin", StringComparison.OrdinalIgnoreCase);

    private bool IsManagerUser =>
        !IsAdminUser
        && string.Equals(User.FindFirst(ClaimTypes.Role)?.Value, "Manager", StringComparison.OrdinalIgnoreCase);

    private static TimeZoneInfo GetIstTz()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById("India Standard Time"); }
        catch
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata"); }
            catch { return TimeZoneInfo.Utc; }
        }
    }

    private static DateTime TodayIst() =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, GetIstTz()).Date;

    private const int OverdueToleranceDays = 30;

    public async Task<IActionResult> Index(CancellationToken ct, string range = "all", DateTime? from = null, DateTime? to = null, string? user = null)
    {

            if (User.FindFirst("IsSuperAdmin")?.Value == "true")
        return RedirectToAction("Index", "SuperAdmin");

        var userName = User.Identity?.Name ?? "unknown";
        var today = TodayIst();
        var weekAgo = today.AddDays(-7);

        // ─── Filters + role scope ───
        var isAdmin = IsAdminUser;
        var isManager = IsManagerUser;

        // ═══ Team scope — Manager ke liye ═══
        HashSet<string>? visibleUsernames = null;
        if (isManager)
        {
            visibleUsernames = await _teamScope.GetVisibleUsernamesAsync();
        }

        if (!isAdmin)
        {
            // Employee: sirf apna data
            // Manager: selected user ya apna data
            if (string.IsNullOrWhiteSpace(user))
                user = userName;   // default: current user

            // Manager ka selected user — team mein hona chahiye
            if (isManager && !string.IsNullOrWhiteSpace(user) && user != userName)
            {
                if (!visibleUsernames!.Contains(user))
                    user = userName;   // team mein nahi — fallback to self
            }
        }
        if (string.IsNullOrWhiteSpace(user)) user = null;

        int.TryParse(User.FindFirst("TenantId")?.Value, out var tenantId);
        var selected = user == null ? null
            : await _context.Users.AsNoTracking()
                .Where(u => u.Username == user)
                .Select(u => new { u.Id, u.FullName })
                .FirstOrDefaultAsync(ct);
        var uid = selected?.Id ?? 0;
        // Lead.Staff me username ya full name, dono match honge
        var names = new List<string> { user ?? "", selected?.FullName ?? user ?? "" };

        // ═══ Manager ke liye — team ke saare usernames + full names ═══
        if (isManager && user == userName && visibleUsernames != null)
        {
            // "All team" mode — sab team members ka data
            names = visibleUsernames.ToList();
            // Full names bhi add kar
            var teamUserFullNames = await _context.Users
                .AsNoTracking()
                .Where(u => visibleUsernames.Contains(u.Username))
                .Select(u => u.FullName)
                .ToListAsync(ct);
            names.AddRange(teamUserFullNames);
            names = names.Where(n => !string.IsNullOrWhiteSpace(n)).Distinct().ToList();
        }

        DateTime? start = null, end = null;
        if (range == "week") (start, end) = (today.AddDays(-6), today);
        else if (range == "month") (start, end) = (today.AddDays(-29), today);
        else if (range == "range" && from.HasValue && to.HasValue)
            (start, end) = from <= to ? (from.Value.Date, to.Value.Date) : (to.Value.Date, from.Value.Date);
        else range = "all";

        var staffLeads = _context.Leads.AsNoTracking();
        if (user != null) staffLeads = staffLeads.Where(l => names.Contains(l.Staff!));

        var leads = staffLeads;
        var events = _context.ActivityEvents.AsNoTracking();
        if (user != null) events = events.Where(e => names.Contains(e.ActorUserName!) || names.Contains(e.ActorDisplayName!));
        if (start.HasValue)
        {
            var s = start.Value;
            var e2 = end!.Value.AddDays(1);
            leads = leads.Where(l => l.CreatedAt >= s && l.CreatedAt < e2);
            var sUtc = TimeZoneInfo.ConvertTimeToUtc(s, GetIstTz());
            var eUtc = TimeZoneInfo.ConvertTimeToUtc(e2, GetIstTz());
            events = events.Where(e => e.CreatedUtc >= sUtc && e.CreatedUtc < eUtc);
        }

        // ═══════════════════════════════════════════════════════
        // QUERY 1 — Status counts (single grouped query)
        // ═══════════════════════════════════════════════════════
        var counts = await leads
            .GroupBy(l => l.Status)
            .Select(g => new { g.Key, C = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.C, ct);

        // ═══════════════════════════════════════════════════════
        // QUERY 2 — Global counters (single query)
        // ═══════════════════════════════════════════════════════
        var counters = await leads
            .GroupBy(_ => 1)
            .Select(g => new
            {
                NewThisWeek = g.Count(l => l.CreatedAt >= weekAgo),
                Unassigned  = g.Count(l => l.Staff == null || l.Staff == "")
            })
            .FirstOrDefaultAsync(ct);

        // ═══════════════════════════════════════════════════════
        // QUERY 3 — Source breakdown (grouped, top 6)
        // ═══════════════════════════════════════════════════════
        var sourceGroups = await leads
            .Where(l => l.Source != null && l.Source != "")
            .GroupBy(l => l.Source!)
            .Select(g => new { Source = g.Key, Count = g.Count() })
            .OrderByDescending(x => x.Count)
            .Take(6)
            .ToListAsync(ct);

        // ═══════════════════════════════════════════════════════
        // QUERY 4 — Follow-ups (only pending, with limits)
        // ═══════════════════════════════════════════════════════
        var followUpsRaw = await staffLeads
            .Where(l => l.RemarkDate != null)
            .OrderBy(l => l.RemarkDate)
            .Select(l => new
            {
                l.Id, l.FullName, l.Phone, l.Status, l.Staff,
                l.RemarkDate, l.LatestRemark
            })
            .ToListAsync(ct);

        // ═══════════════════════════════════════════════════════
        // QUERY 5 — Recent activity
        // ═══════════════════════════════════════════════════════
        var recentActivity = await events
            .OrderByDescending(e => e.Id)
            .Take(8)
            .Select(e => new ActivityItem(
                e.Id, e.Action, e.Entity, e.Title, e.Detail, e.Url,
                e.ActorDisplayName ?? e.ActorUserName ?? "System",
                e.CreatedUtc,
                MapIcon(e.Action),
                MapColorClass(e.Action)))
            .ToListAsync(ct);

        // Google sheet ki query
        var weekAgoForSources = today.AddDays(-7);
        var sourceWeekly = await _context.Leads
            .AsNoTracking()
            .Where(l => l.CreatedAt >= weekAgoForSources && l.Source != null)
            .GroupBy(l => l.Source!)
            .Select(g => new { Source = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Source, x => x.Count, ct);
  

        // ═══════════════════════════════════════════════════════
        // QUERY 6 — Recent leads
        // ═══════════════════════════════════════════════════════
        var recentLeads = await leads
            .OrderByDescending(l => l.CreatedAt)
            .Take(10)
            .ToListAsync(ct);

        // ═══════════════════════════════════════════════════════
        // QUERY 7 — Statuses lookup
        // ═══════════════════════════════════════════════════════
        var statuses = await _lookups.GetAsync("Status");

        // ═══════════════════════════════════════════════════════
        // QUERY 8 — Unread notifications
        // ═══════════════════════════════════════════════════════
        var unreadNotifs = await _notifications.GetUnreadCountAsync(userName, ct);

        // ─── Compute derived values (pure in-memory) ───────
        var last = statuses.FirstOrDefault(s => s.Value == "Closed") ?? statuses.LastOrDefault();
        int closedCount = last != null ? counts.GetValueOrDefault(last.Value) : 0;

        var sourceColors = new[] { "#4f46e5", "#0891b2", "#c026d3", "#d97706", "#059669", "#e11d48" };
        int sourceTotal = sourceGroups.Sum(x => x.Count);
        var sourceSlices = sourceGroups.Select((s, i) => new SourceSlice(
            s.Source, s.Count,
            sourceColors[i % sourceColors.Length],
            sourceTotal == 0 ? 0 : Math.Round(s.Count * 100.0 / sourceTotal, 1)
        )).ToList();

        // ── Follow-ups with tolerance ──────────────────────
        var enriched = followUpsRaw.Select(l =>
        {
            var rd = l.RemarkDate!.Value;
            var actualDiff = (rd.Date - today).Days;
            var displayDiff = (actualDiff < 0 && actualDiff > -OverdueToleranceDays) ? 0 : actualDiff;
            return new { l, rd, actualDiff, displayDiff };
        }).ToList();

        var followUpsToday = enriched
            .Where(x => x.displayDiff == 0)
            .OrderBy(x => x.rd)
            .Take(20)
            .Select(x => new FollowUpItem(
                x.l.Id, x.l.FullName ?? "—", x.l.Phone, x.l.Status ?? "—",
                x.l.Staff, x.rd, x.l.LatestRemark, false))
            .ToList();

        var followUpsOverdue = enriched
            .Where(x => x.displayDiff < 0)
            .OrderBy(x => x.rd)
            .Take(10)
            .Select(x => new FollowUpItem(
                x.l.Id, x.l.FullName ?? "—", x.l.Phone, x.l.Status ?? "—",
                x.l.Staff, x.rd, x.l.LatestRemark, true))
            .ToList();

        var overdueCount = enriched.Count(x => x.displayDiff < 0);

        // ─── Report data ───
        var trendEnd = end ?? today.AddDays(1);
        var trendStart = start ?? today.AddDays(-29);
        if ((trendEnd - trendStart).Days > 365) trendStart = trendEnd.AddDays(-365);
        var trendTo = trendEnd.AddDays(1);
        var daily = await staffLeads
            .Where(l => l.CreatedAt >= trendStart && l.CreatedAt < trendTo)
            .GroupBy(l => l.CreatedAt.Date)
            .Select(g => new { Day = g.Key, C = g.Count() })
            .ToDictionaryAsync(x => x.Day, x => x.C, ct);
        var days = Enumerable.Range(0, (trendEnd - trendStart).Days + 1).Select(i => trendStart.AddDays(i)).ToList();
        ViewBag.TrendLabels = days.Select(d => d.ToString("dd MMM")).ToArray();
        ViewBag.TrendValues = days.Select(d => daily.GetValueOrDefault(d)).ToArray();

            if (isAdmin || isManager)
            {
                var closedStatus = last?.Value;
                var team = await leads
                    .Where(l => l.Staff != null && l.Staff != "")
                    .GroupBy(l => l.Staff!)
                    .Select(g => new { Name = g.Key, Total = g.Count(), Closed = g.Count(l => l.Status == closedStatus) })
                    .OrderByDescending(x => x.Total)
                    .Take(15)
                    .ToListAsync(ct);
                ViewBag.TeamLabels = team.Select(x => x.Name).ToArray();
                ViewBag.TeamTotal = team.Select(x => x.Total).ToArray();
                ViewBag.TeamClosed = team.Select(x => x.Closed).ToArray();
            }

            // ═══ Dropdown users — Admin: sab; Manager: apni team ═══
            if (isAdmin)
            {
                ViewBag.Users = await _context.Users.AsNoTracking()
                    .Where(u => u.IsActive && !u.IsSuperAdmin)
                    .OrderBy(u => u.FullName)
                    .Select(u => new Microsoft.AspNetCore.Mvc.Rendering.SelectListItem(u.FullName, u.Username))
                    .ToListAsync(ct);
            }
            else if (isManager && visibleUsernames != null)
            {
                ViewBag.Users = await _context.Users.AsNoTracking()
                    .Where(u => u.IsActive && !u.IsSuperAdmin && visibleUsernames.Contains(u.Username))
                    .OrderBy(u => u.FullName)
                    .Select(u => new Microsoft.AspNetCore.Mvc.Rendering.SelectListItem(u.FullName, u.Username))
                    .ToListAsync(ct);
            }
            else
            {
                ViewBag.Users = new List<Microsoft.AspNetCore.Mvc.Rendering.SelectListItem>();
            }
                    

        // ─── All modules ───
        DateTime? fromUtc = start.HasValue ? TimeZoneInfo.ConvertTimeToUtc(start.Value, GetIstTz()) : null;
        DateTime? toUtc = end.HasValue ? TimeZoneInfo.ConvertTimeToUtc(end.Value.AddDays(1), GetIstTz()) : null;

        var deals = _context.Deals.AsNoTracking();
        if (user != null) deals = deals.Where(d => d.OwnerUserName == user);
        if (fromUtc != null) deals = deals.Where(d => d.CreatedAt >= fromUtc && d.CreatedAt < toUtc);

        var visits = _context.SiteVisits.AsNoTracking();
        if (user != null) visits = visits.Where(v => v.UserId == uid);
        if (fromUtc != null) visits = visits.Where(v => v.ScheduledAtUtc >= fromUtc && v.ScheduledAtUtc < toUtc);

        // CallLogs / LeaveRequests par tenant query filter nahi hai, isliye TenantId zaroori
        var calls = _context.CallLogs.AsNoTracking().Where(x => x.TenantId == tenantId);
        var uidText = uid.ToString();
        if (user != null) calls = calls.Where(x => x.UserId == uidText);
        if (fromUtc != null) calls = calls.Where(x => x.StartedAtUtc >= fromUtc && x.StartedAtUtc < toUtc);

        var dayStart = TimeZoneInfo.ConvertTimeToUtc(today, GetIstTz());
        var punches = _context.AttendancePunches.AsNoTracking()
            .Where(p => p.PunchType == "CheckIn" && p.PunchedAtUtc >= dayStart);
        if (user != null) punches = punches.Where(p => p.UserId == uid);

        var leaves = _context.LeaveRequests.AsNoTracking()
            .Where(l => l.TenantId == tenantId && l.Status == "Pending");
        if (user != null) leaves = leaves.Where(l => l.UserId == uid);

        var inr = System.Globalization.CultureInfo.GetCultureInfo("en-IN");
        var modules = new List<string[]>
        {
            new[] { "Deals", (await deals.CountAsync(ct)).ToString(), "bi-briefcase" },
            new[] { "Deal Value", (await deals.SumAsync(d => (decimal?)d.Value, ct) ?? 0).ToString("C0", inr), "bi-graph-up-arrow" },
            new[] { "Amount Received", (await deals.SumAsync(d => d.ReceivedAmount, ct) ?? 0).ToString("C0", inr), "bi-wallet2" },
            new[] { "Projects", (await _context.Projects.CountAsync(p => p.IsActive, ct)).ToString(), "bi-folder2" },
            new[] { "Properties", (await _context.Properties.CountAsync(p => p.IsActive, ct)).ToString(), "bi-house" },
            new[] { "Site Visits", (await visits.CountAsync(ct)).ToString(), "bi-geo-alt" },
            new[] { "Calls", (await calls.CountAsync(ct)).ToString(), "bi-telephone" },
            new[] { "Present Today", (await punches.Select(p => p.UserId).Distinct().CountAsync(ct)).ToString(), "bi-calendar-check" },
            new[] { "Pending Leaves", (await leaves.CountAsync(ct)).ToString(), "bi-hourglass-split" }
        };

        if (isAdmin && user == null)
        {
            var spend = _context.AdMetricLogs.AsNoTracking();
            var casts = _context.MarketingBroadcastJobs.AsNoTracking();
            if (start.HasValue)
            {
                var ms = start.Value; var me = end!.Value.AddDays(1);
                spend = spend.Where(a => a.MetricDate >= ms && a.MetricDate < me);
                casts = casts.Where(j => j.CreatedAtUtc >= fromUtc && j.CreatedAtUtc < toUtc);
            }
            modules.Add(new[] { "Active Campaigns", (await _context.MarketingCampaigns.CountAsync(m => m.Status == "Active", ct)).ToString(), "bi-megaphone" });
            modules.Add(new[] { "Ad Spend", (await spend.SumAsync(a => (decimal?)a.Spend, ct) ?? 0).ToString("C0", inr), "bi-cash-stack" });
            modules.Add(new[] { "Messages Sent", (await casts.SumAsync(j => (int?)j.SentCount, ct) ?? 0).ToString(), "bi-send" });
        }
        ViewBag.Modules = modules;

        var stages = await deals.GroupBy(d => d.Stage)
            .Select(g => new { g.Key, C = g.Count() }).ToListAsync(ct);
        ViewBag.StageLabels = stages.Select(x => x.Key).ToArray();
        ViewBag.StageValues = stages.Select(x => x.C).ToArray();
        var stock = await _context.Properties.AsNoTracking().Where(p => p.IsActive)
            .GroupBy(p => p.Status)
            .Select(g => new { g.Key, C = g.Count() }).ToListAsync(ct);
        ViewBag.StockLabels = stock.Select(x => x.Key).ToArray();
        ViewBag.StockValues = stock.Select(x => x.C).ToArray();

        ViewBag.IsAdmin = isAdmin;
        ViewBag.IsManager = isManager;
        ViewBag.Range = range;
        ViewBag.From = start?.ToString("yyyy-MM-dd");
        ViewBag.To = end?.ToString("yyyy-MM-dd");
        ViewBag.User = user;

        var vm = new DashboardViewModel
        {
            Statuses = statuses,
            StatusCounts = counts,
            TotalLeads = counts.Values.Sum(),
            NewThisWeek = counters?.NewThisWeek ?? 0,
            Unassigned = counters?.Unassigned ?? 0,
            ClosedCount = closedCount,
            SourceBreakdown = sourceSlices,
            FollowUpsToday = followUpsToday,
            FollowUpsOverdue = followUpsOverdue,
            RecentLeads = recentLeads,
            RecentActivity = recentActivity
        };

        ViewBag.UnreadNotifications = unreadNotifs;
        ViewBag.OverdueBadge = overdueCount;

        // Fire-and-forget notification seeding
        _ = Task.Run(async () =>
        {
            try { await SeedFollowUpNotificationsAsync(userName); }
            catch { }
        });

        return View(vm);
    }

    private async Task SeedFollowUpNotificationsAsync(string userName)
    {
        using var scope = HttpContext.RequestServices.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var notif = scope.ServiceProvider.GetRequiredService<INotificationService>();

        var today = TodayIst();
        var dueToday = await db.Leads
            .Where(l => l.RemarkDate != null && l.RemarkDate.Value.Date == today)
            .Take(50)
            .ToListAsync();

        foreach (var lead in dueToday)
        {
            var targetUser = !string.IsNullOrWhiteSpace(lead.Staff) ? lead.Staff : userName;
            await notif.PushAsync(new Notification
            {
                UserName = targetUser,
                Category = NotificationCategory.Reminder,
                Type = NotificationType.FollowUpDue,
                Title = $"Follow-up due: {lead.FullName}",
                Message = lead.LatestRemark ?? $"Phone: {lead.Phone}",
                Url = $"/Leads?search={Uri.EscapeDataString(lead.Phone ?? "")}",
                EntityId = lead.Id,
                EntityType = "Lead",
                Priority = 5,
                DedupeKey = $"followup-today-{lead.Id}-{today:yyyyMMdd}"
            });
        }
    }

    private static string MapIcon(string action) => action switch
    {
        "Created" => "bi-plus-lg",
        "Updated" => "bi-pencil",
        "Deleted" => "bi-trash",
        "BulkDeleted" => "bi-trash-fill",
        "Imported" => "bi-upload",
        "TagUpdated" => "bi-tags",
        "FollowUpCompleted" => "bi-check2-circle",
        "FollowUpRescheduled" => "bi-calendar-event",
        _ => "bi-dot"
    };

    private static string MapColorClass(string action) => action switch
    {
        "Created" => "success",
        "Deleted" or "BulkDeleted" => "danger",
        "Updated" or "Imported" => "info",
        "TagUpdated" => "warning",
        "FollowUpCompleted" => "success",
        "FollowUpRescheduled" => "warning",
        _ => "info"
    };
}