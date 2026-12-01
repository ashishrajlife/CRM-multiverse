using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MultiverseCRM.Data;
using MultiverseCRM.Services;
using MultiverseCRM.ViewModels;

namespace MultiverseCRM.Controllers;

[Authorize]
public class FollowUpsController : Controller
{
    private readonly AppDbContext _context;
    private readonly IActivityLogger _activity;
    private readonly INotificationService _notifications;

    public FollowUpsController(
        AppDbContext context,
        IActivityLogger activity,
        INotificationService notifications)
    {
        _context = context;
        _activity = activity;
        _notifications = notifications;
    }

    private string CurrentUserDisplay =>
        User.FindFirst("FullName")?.Value ?? User.Identity?.Name ?? "System";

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

    private const int OverdueAfterDays = 2;

    // Strongly-typed row used during filtering/sorting — no dynamic boxing.
    private sealed class LeadRow
    {
        public int Id { get; init; }
        public string? FullName { get; init; }
        public string? Phone { get; init; }
        public string? Email { get; init; }
        public string? Status { get; init; }
        public string? Priority { get; init; }
        public string? Staff { get; init; }
        public string? Project { get; init; }
        public string? City { get; init; }
        public string? LatestRemark { get; init; }
        public DateTime? RemarkDate { get; init; }
        public int ActualDiff { get; init; }
        public int DisplayDiff { get; init; }
        public bool IsClosed { get; init; }
    }

    public async Task<IActionResult> Index(
        string tab = "all",
        string? search = null,
        string? staff = null,
        string sortBy = "RemarkDate",
        string sortOrder = "asc",
        int page = 1,
        int pageSize = 10,
        CancellationToken ct = default)
    {
        tab = (tab ?? "all").ToLowerInvariant();
        if (tab != "today" && tab != "overdue" && tab != "upcoming"
            && tab != "all" && tab != "closed")
            tab = "all";

        pageSize = new[] { 10, 25, 50, 100 }.Contains(pageSize) ? pageSize : 10;
        page = Math.Max(1, page);

        var today = TodayIst();

        var raw = await _context.Leads
            .Where(l => l.RemarkDate != null
                    || l.Status == "Follow-up"
                    || l.Status == "Closed Lead")
            .AsNoTracking()
            .Select(l => new
            {
                l.Id, l.FullName, l.Phone, l.Email, l.Status, l.Priority,
                l.Staff, l.Project, l.City, l.LatestRemark, l.RemarkDate
            })
            .ToListAsync(ct);

        var enriched = new List<LeadRow>(raw.Count);
        foreach (var l in raw)
        {
            bool isClosed = string.Equals(l.Status, "Closed Lead", StringComparison.OrdinalIgnoreCase);
            var rd = l.RemarkDate?.Date ?? today;
            var actualDiff = (rd - today).Days;
            var displayDiff = actualDiff <= -OverdueAfterDays ? actualDiff : Math.Max(actualDiff, 0);

            enriched.Add(new LeadRow
            {
                Id = l.Id,
                FullName = l.FullName,
                Phone = l.Phone,
                Email = l.Email,
                Status = l.Status,
                Priority = l.Priority,
                Staff = l.Staff,
                Project = l.Project,
                City = l.City,
                LatestRemark = l.LatestRemark,
                RemarkDate = l.RemarkDate,
                ActualDiff = actualDiff,
                DisplayDiff = displayDiff,
                IsClosed = isClosed
            });
        }

        var closedRows   = enriched.Where(l => l.IsClosed).ToList();
        var overdueRows  = enriched.Where(l => !l.IsClosed && l.DisplayDiff < 0).ToList();
        var todayRows    = enriched.Where(l => !l.IsClosed && l.DisplayDiff == 0).ToList();
        var upcomingRows = enriched.Where(l => !l.IsClosed && l.DisplayDiff > 0).ToList();

        var staffOptions = enriched
            .Where(l => !string.IsNullOrWhiteSpace(l.Staff))
            .Select(l => l.Staff!)
            .Distinct()
            .OrderBy(s => s)
            .ToList();

        IEnumerable<LeadRow> sourceRows = tab switch
        {
            "overdue"  => overdueRows,
            "today"    => todayRows,
            "upcoming" => upcomingRows,
            "closed"   => closedRows,
            _          => enriched.Where(l => !l.IsClosed)
        };

        if (!string.IsNullOrWhiteSpace(search))
        {
            var q = search.Trim().ToLowerInvariant();
            sourceRows = sourceRows.Where(l =>
                (l.FullName?.ToLowerInvariant().Contains(q) == true) ||
                (l.Phone?.Contains(q) == true) ||
                (l.Email?.ToLowerInvariant().Contains(q) == true) ||
                (l.Status?.ToLowerInvariant().Contains(q) == true));
        }

        if (!string.IsNullOrWhiteSpace(staff))
        {
            sourceRows = sourceRows.Where(l =>
                string.Equals(l.Staff, staff, StringComparison.OrdinalIgnoreCase));
        }

        bool asc = string.Equals(sortOrder, "asc", StringComparison.OrdinalIgnoreCase);
        sourceRows = sortBy switch
        {
            "Name"     => asc ? sourceRows.OrderBy(l => l.FullName)
                              : sourceRows.OrderByDescending(l => l.FullName),
            "Status"   => asc ? sourceRows.OrderBy(l => l.Status)
                              : sourceRows.OrderByDescending(l => l.Status),
            "Priority" => asc ? sourceRows.OrderBy(l => l.Priority)
                              : sourceRows.OrderByDescending(l => l.Priority),
            _          => asc ? sourceRows.OrderBy(l => l.RemarkDate)
                              : sourceRows.OrderByDescending(l => l.RemarkDate)
        };

        var filteredList = sourceRows.ToList();
        int totalFiltered = filteredList.Count;
        int totalPages = Math.Max(1, (int)Math.Ceiling(totalFiltered / (double)pageSize));
        page = Math.Min(page, totalPages);

        var pageRows = filteredList
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToList();

        var vmRows = pageRows.Select(l =>
        {
            DateTime rd = l.RemarkDate ?? today;
            string bucket = l.IsClosed ? "closed"
                : l.DisplayDiff < 0 ? "overdue"
                : l.DisplayDiff == 0 ? "today"
                : "upcoming";

            return new FollowUpRow
            {
                LeadId = l.Id,
                FullName = l.FullName ?? "—",
                Phone = l.Phone,
                Email = l.Email,
                Status = l.Status ?? "—",
                Priority = l.Priority,
                Staff = l.Staff,
                Project = l.Project,
                City = l.City,
                LatestRemark = l.LatestRemark,
                RemarkDate = rd,
                DaysFromToday = l.DisplayDiff,
                Bucket = bucket,
                IsClosed = l.IsClosed
            };
        }).ToList();

        var vm = new FollowUpsViewModel
        {
            ActiveTab = tab,
            Search = search,
            SortBy = sortBy,
            SortOrder = sortOrder,
            StaffFilter = staff,
            StaffOptions = staffOptions,
            OverdueCount = overdueRows.Count,
            TodayCount = todayRows.Count,
            UpcomingCount = upcomingRows.Count,
            ClosedCount = closedRows.Count,
            AllCount = enriched.Count(l => !l.IsClosed),
            Page = page,
            PageSize = pageSize,
            TotalFiltered = totalFiltered,
            Rows = vmRows
        };

        return View(vm);
    }

    // ─── Mark Done ─────────────────────────────────────────
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MarkDone(int id, CancellationToken ct)
    {
        try
        {
            var lead = await _context.Leads.FindAsync(new object[] { id }, ct);
            if (lead == null)
                return Json(new { ok = false, error = "Lead not found" });

            var today = TodayIst();
            lead.RemarkDate = null;
            lead.Status = "Closed Lead";
            lead.LatestRemark = $"Follow-up completed on {today:dd MMM yyyy}";
            lead.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync(ct);

            await _activity.LogAsync(
                entity: "Lead", action: "FollowUpCompleted",
                title: lead.FullName,
                detail: $"Follow-up closed on {today:dd MMM yyyy}",
                url: Url.Action("Index", "FollowUps"),
                entityId: lead.Id);

            return Json(new { ok = true, closed = true });
        }
        catch (Exception ex)
        {
            return Json(new { ok = false, error = ex.Message });
        }
    }

    // ─── Reschedule ────────────────────────────────────────
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Reschedule(int id, DateTime? newDate, CancellationToken ct)
    {
        try
        {
            var lead = await _context.Leads.FindAsync(new object[] { id }, ct);
            if (lead == null)
                return Json(new { ok = false, error = "Lead not found" });

            var today = TodayIst();
            var target = (newDate ?? today).Date;
            if (target < today) target = today;

            lead.RemarkDate = target;
            lead.Status = "Follow-up";
            lead.LatestRemark = $"Follow-up rescheduled to {target:dd MMM yyyy}";
            lead.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync(ct);

            await _activity.LogAsync(
                entity: "Lead", action: "FollowUpRescheduled",
                title: lead.FullName,
                detail: $"New date: {target:dd MMM yyyy}",
                url: Url.Action("Index", "FollowUps"),
                entityId: lead.Id);

            return Json(new { ok = true, newDate = target });
        }
        catch (Exception ex)
        {
            return Json(new { ok = false, error = ex.Message });
        }
    }

    // ─── Bulk ──────────────────────────────────────────────
    public record BulkRequest(List<int> Ids, string Action, DateTime? NewDate);

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> BulkAction(
        [FromForm] List<int> ids,
        [FromForm(Name = "action")] string act,
        [FromForm] DateTime? newDate,
        CancellationToken ct)
    {
        var req = new BulkRequest(ids ?? new List<int>(), act, newDate);
        try
        {
            if (req.Ids.Count == 0)
                return Json(new { ok = false, error = "No leads selected" });

            var leads = await _context.Leads
                .Where(l => req.Ids.Contains(l.Id))
                .ToListAsync(ct);

            if (leads.Count == 0)
                return Json(new { ok = false, error = "Leads not found" });

            var today = TodayIst();
            int affectedCount = leads.Count;

            if (req.Action == "done")
            {
                var toClose = leads
                    .Where(l => !string.Equals(l.Status, "Closed Lead", StringComparison.OrdinalIgnoreCase))
                    .ToList();

                affectedCount = toClose.Count;

                foreach (var l in toClose)
                {
                    l.RemarkDate = null;
                    l.Status = "Closed Lead";
                    l.LatestRemark = $"Bulk follow-up completed on {today:dd MMM yyyy}";
                    l.UpdatedAt = DateTime.UtcNow;
                }
            }
            else if (req.Action == "reschedule")
            {
                affectedCount = leads.Count;
                var target = (req.NewDate ?? today).Date;
                if (target < today) target = today;
                foreach (var l in leads)
                {
                    l.RemarkDate = target;
                    l.Status = "Follow-up";
                    l.LatestRemark = $"Follow-up rescheduled to {target:dd MMM yyyy}";
                    l.UpdatedAt = DateTime.UtcNow;
                }
            }
            else
            {
                return Json(new { ok = false, error = "Unknown action" });
            }

            await _context.SaveChangesAsync(ct);

            await _activity.LogAsync(
                entity: "Lead",
                action: req.Action == "done" ? "FollowUpCompleted" : "FollowUpRescheduled",
                title: $"{leads.Count} follow-up(s) updated",
                detail: $"Bulk · {leads.Count} leads",
                url: Url.Action("Index", "FollowUps"));

            return Json(new { ok = true, count = affectedCount });
        }
        catch (Exception ex)
        {
            return Json(new { ok = false, error = ex.Message });
        }
    }
}