using System.Globalization;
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
[RequireModule("FollowUps")]
public class FollowUpsController : Controller
{
    private readonly AppDbContext _context;
    private readonly IActivityLogger _activity;
    private readonly INotificationService _notifications;
    private readonly IFollowUpImportExportService _followUpImportExport;

    private readonly ITeamScopeService _teamScope;

    public FollowUpsController(
        AppDbContext context,
        IActivityLogger activity,
        INotificationService notifications,
        IFollowUpImportExportService followUpImportExport,
        ITeamScopeService teamScope)
    {
        _context = context;
        _activity = activity;
        _notifications = notifications;
        _followUpImportExport = followUpImportExport;
        _teamScope = teamScope;
    }

    private bool IsAdminUser =>
    User.FindFirst("IsSuperAdmin")?.Value == "true"
    || string.Equals(User.FindFirst(ClaimTypes.Role)?.Value, "Admin", StringComparison.OrdinalIgnoreCase)
    || string.Equals(User.FindFirst(ClaimTypes.Role)?.Value, "TenantAdmin", StringComparison.OrdinalIgnoreCase);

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

    private static DateTime TodayIst() => IstTime.ToIst(DateTime.UtcNow).Date;
    private static DateTime NowIst() => IstTime.ToIst(DateTime.UtcNow);

    private static string DueText(DateTime due, DateTime now, bool closed)
    {
        if (closed) return "—";
        var span = due - now;
        var abs = span.Duration();
        var t = abs.TotalDays >= 1 ? $"{(int)abs.TotalDays}d {abs.Hours}h"
            : abs.TotalHours >= 1 ? $"{(int)abs.TotalHours}h {abs.Minutes}m"
            : $"{Math.Max(1, (int)abs.TotalMinutes)}m";
        return span < TimeSpan.Zero ? $"{t} overdue" : $"in {t}";
    }

    private static string Fmt(DateTime d) =>
        d.ToString("dd MMM yyyy, hh:mm tt", CultureInfo.InvariantCulture);

    private const int OverdueAfterDays = 2;
    private const bool CloseLeadStatusOnDone = true;

    private sealed class LeadRow
    {
        public int FollowUpId { get; init; }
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
        public bool IsOverdue { get; init; }
        public string DueText { get; init; } = "";
    }

    // ─── Index — view permission (class-level RequireModule se) ────────
    public async Task<IActionResult> Index(
        string tab = "all",
        string? search = null,
        string? staff = null,
        string? status = null,
        string sortBy = "RemarkDate",
        string sortOrder = "asc",
        int page = 1,
        int pageSize = 25,
        DateTime? dateFrom = null,
        DateTime? dateTo = null,
        CancellationToken ct = default)
    {
        tab = (tab ?? "all").ToLowerInvariant();
        if (tab != "today" && tab != "overdue" && tab != "upcoming"
            && tab != "all" && tab != "closed")
            tab = "all";

        pageSize = new[] { 10, 25, 50, 100 }.Contains(pageSize) ? pageSize : 25;
        page = Math.Max(1, page);

        var today = TodayIst();
        var now = NowIst();

        var rawQuery = _context.FollowUps
        .AsNoTracking()
        .Select(f => new
        {
            FollowUpId = f.Id,
            f.LeadId,
            f.Lead.FullName,
            f.Lead.Phone,
            f.Lead.Email,
            LeadStatus = f.Lead.Status,
            f.Lead.Priority,
            Staff = f.AssignedTo ?? f.Lead.Staff,
            f.Lead.Project,
            f.Lead.City,
            f.Remark,
            f.DueDate,
            FuStatus = f.Status
        });

    // ═══ Team scope filter — Manager sirf apni team ka data ═══
    if (!IsAdminUser)
    {
        var visibleUsernames = await _teamScope.GetVisibleUsernamesAsync();
        rawQuery = rawQuery.Where(f =>
            f.Staff != null && visibleUsernames.Contains(f.Staff));
    }

    var raw = await rawQuery.ToListAsync(ct);

        var enriched = new List<LeadRow>(raw.Count);
        foreach (var l in raw)
        {
            bool isClosed =
                l.FuStatus == FollowUpStatus.Done ||
                string.Equals(l.LeadStatus, "Closed", StringComparison.OrdinalIgnoreCase);
            var actualDiff = (l.DueDate.Date - today).Days;
            var displayDiff = actualDiff;
            bool isOverdue = !isClosed && l.DueDate.Date < today;

            enriched.Add(new LeadRow
            {
                FollowUpId = l.FollowUpId,
                Id = l.LeadId,
                FullName = l.FullName,
                Phone = l.Phone,
                Email = l.Email,
                Status = l.LeadStatus,
                Priority = l.Priority,
                Staff = l.Staff,
                Project = l.Project,
                City = l.City,
                LatestRemark = l.Remark,
                RemarkDate = l.DueDate,
                ActualDiff = actualDiff,
                DisplayDiff = displayDiff,
                IsClosed = isClosed,
                IsOverdue = isOverdue,
                DueText = DueText(l.DueDate, now, isClosed)
            });
        }

        var closedRows = enriched.Where(l => l.IsClosed).ToList();
        var overdueRows = enriched.Where(l => !l.IsClosed && l.IsOverdue).ToList();
       var todayRows = enriched.Where(l => !l.IsClosed && l.ActualDiff == 0).ToList();
        var upcomingRows = enriched.Where(l => !l.IsClosed && !l.IsOverdue && l.ActualDiff > 0).ToList();

        var staffOptions = await _context.Users
            .AsNoTracking()
            .Where(u => !string.IsNullOrWhiteSpace(u.FullName))
            .Select(u => u.FullName)
            .Distinct()
            .OrderBy(name => name)
            .ToListAsync(ct);

        IEnumerable<LeadRow> sourceRows = tab switch
        {
            "overdue" => overdueRows,
            "today" => todayRows,
            "upcoming" => upcomingRows,
            "closed" => closedRows,
            _ => enriched.Where(l => !l.IsClosed)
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
        if (!string.IsNullOrWhiteSpace(status))
        {
            sourceRows = sourceRows.Where(l =>
                string.Equals(l.Status, status, StringComparison.OrdinalIgnoreCase));
        }

        if (dateFrom.HasValue)
        {
            var start = dateFrom.Value.Date;
            sourceRows = sourceRows.Where(l => l.RemarkDate >= start);
        }
        if (dateTo.HasValue)
        {
            var end = dateTo.Value.Date.AddDays(1);
            sourceRows = sourceRows.Where(l => l.RemarkDate < end);
        }

        bool asc = string.Equals(sortOrder, "asc", StringComparison.OrdinalIgnoreCase);
        sourceRows = sortBy switch
        {
            "Name" => asc ? sourceRows.OrderBy(l => l.FullName) : sourceRows.OrderByDescending(l => l.FullName),
            "Status" => asc ? sourceRows.OrderBy(l => l.Status) : sourceRows.OrderByDescending(l => l.Status),
            "Priority" => asc ? sourceRows.OrderBy(l => l.Priority) : sourceRows.OrderByDescending(l => l.Priority),
            _ => asc ? sourceRows.OrderBy(l => l.RemarkDate) : sourceRows.OrderByDescending(l => l.RemarkDate)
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
                : l.IsOverdue ? "overdue"
                : l.ActualDiff == 0 ? "today"
                : "upcoming";

            return new FollowUpRow
            {
                FollowUpId = l.FollowUpId,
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
            StatusFilter = status,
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

    // ─── Mark Done — manage permission ─────────────────────
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequirePermission("followups.manage")]
    public async Task<IActionResult> MarkDone(int id, CancellationToken ct)
    {
        try
        {
            var fu = await _context.FollowUps
                .Include(f => f.Lead)
                .FirstOrDefaultAsync(f => f.Id == id, ct);
            if (fu == null)
                return Json(new { ok = false, error = "Follow-up not found" });

            var today = TodayIst();

            if (fu.Status != FollowUpStatus.Done)
            {
                fu.Status = FollowUpStatus.Done;
                fu.CompletedAt = DateTime.UtcNow;
                fu.UpdatedAt = DateTime.UtcNow;

                var lead = fu.Lead;
                lead.RemarkDate = null;
                lead.LatestRemark = $"Follow-up completed on {today:dd MMM yyyy, hh:mm tt}";
                lead.UpdatedAt = DateTime.UtcNow;
                if (CloseLeadStatusOnDone)
                {
                    lead.Status = "Closed";
                }

                await _context.SaveChangesAsync(ct);

                await _activity.LogAsync(
                    entity: "Lead", action: "FollowUpCompleted",
                    title: lead.FullName,
                    detail: $"Follow-up closed on {today:dd MMM yyyy, hh:mm tt}",
                    url: Url.Action("Index", "FollowUps"),
                    entityId: lead.Id);
            }

            return Json(new { ok = true, closed = true });
        }
        catch (Exception ex)
        {
            return Json(new { ok = false, error = ex.Message });
        }
    }

    // ─── Reschedule — manage permission ────────────────────
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequirePermission("followups.manage")]
    public async Task<IActionResult> Reschedule(int id, DateTime? newDate, string? remark, CancellationToken ct)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(remark))
                return Json(new { ok = false, error = "Remark is required." });

            var fu = await _context.FollowUps
                .Include(f => f.Lead)
                .FirstOrDefaultAsync(f => f.Id == id, ct);
            if (fu == null)
                return Json(new { ok = false, error = "Follow-up not found" });

            var today = TodayIst();
            var target = newDate ?? NowIst();
            if (target.Date < today) target = NowIst();

            var cleanRemark = remark.Trim();
            if (cleanRemark.Length > 1000) cleanRemark = cleanRemark[..1000];

            // ═══ Follow-up: Done → Pending (reschedule = re-open) ═══
            fu.Remark = cleanRemark;
            fu.DueDate = target;
            fu.Status = FollowUpStatus.Pending;
            fu.CompletedAt = null;
            fu.UpdatedAt = DateTime.UtcNow;

            // ═══ Lead: Closed → Contacted (agar Closed tha) ═══
            var lead = fu.Lead;
            lead.RemarkDate = target;
            lead.LatestRemark = cleanRemark;
            lead.UpdatedAt = DateTime.UtcNow;

            if (string.Equals(lead.Status, "Closed", StringComparison.OrdinalIgnoreCase))
            {
                lead.Status = "Contacted";
            }

            await _context.SaveChangesAsync(ct);

            await _activity.LogAsync(
                entity: "Lead", action: "FollowUpRescheduled",
                title: lead.FullName,
                detail: $"New date: {target:dd MMM yyyy, hh:mm tt}",
                url: Url.Action("Index", "FollowUps"),
                entityId: lead.Id);

            return Json(new { ok = true, newDate = target });
        }
        catch (Exception ex)
        {
            return Json(new { ok = false, error = ex.Message });
        }
    }
    // ─── Bulk Action — manage permission ───────────────────
    public record BulkRequest(List<int> Ids, string Action, DateTime? NewDate);

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequirePermission("followups.manage")]
    public async Task<IActionResult> BulkAction(
        [FromForm] List<int> ids,
        [FromForm(Name = "action")] string act,
        [FromForm] DateTime? newDate,
        [FromForm] string? remark,
        CancellationToken ct)
    {
        var req = new BulkRequest(ids ?? new List<int>(), act, newDate);
        try
        {
            if (req.Ids.Count == 0)
                return Json(new { ok = false, error = "No leads selected" });

            var followUps = await _context.FollowUps
                .Include(f => f.Lead)
                .Where(f => req.Ids.Contains(f.Id))
                .ToListAsync(ct);

            if (followUps.Count == 0)
                return Json(new { ok = false, error = "Leads not found" });

            var today = TodayIst();
            int affectedCount = followUps.Count;

            if (req.Action == "done")
            {
                var toClose = followUps
                    .Where(f => f.Status != FollowUpStatus.Done)
                    .ToList();

                affectedCount = toClose.Count;

                foreach (var f in toClose)
                {
                    f.Status = FollowUpStatus.Done;
                    f.CompletedAt = DateTime.UtcNow;
                    f.UpdatedAt = DateTime.UtcNow;

                    var l = f.Lead;
                    l.RemarkDate = null;
                    l.LatestRemark = $"Bulk follow-up completed on {today:dd MMM yyyy, hh:mm tt}";
                    l.UpdatedAt = DateTime.UtcNow;
                    if (CloseLeadStatusOnDone)
                    {
                        l.Status = "Closed";
                    }
                }
            }
            else if (req.Action == "reschedule")
            {
                if (string.IsNullOrWhiteSpace(remark))
                    return Json(new { ok = false, error = "Remark is required." });

                var target = req.NewDate ?? NowIst();
                if (target.Date < today) target = NowIst();

                affectedCount = followUps.Count;
                var cleanRemark = remark.Trim();
                if (cleanRemark.Length > 1000) cleanRemark = cleanRemark[..1000];

                foreach (var f in followUps)
                {
                    f.Remark = cleanRemark;
                    f.DueDate = target;
                    f.Status = FollowUpStatus.Pending;
                    f.CompletedAt = null;
                    f.UpdatedAt = DateTime.UtcNow;

                    var l = f.Lead;
                    l.RemarkDate = target;
                    l.LatestRemark = cleanRemark;
                    l.UpdatedAt = DateTime.UtcNow;

                    if (string.Equals(l.Status, "Closed", StringComparison.OrdinalIgnoreCase))
                    {
                        l.Status = "Contacted";
                    }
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
                title: $"{affectedCount} follow-up(s) updated",
                detail: $"Bulk · {affectedCount} leads",
                url: Url.Action("Index", "FollowUps"));

            return Json(new { ok = true, count = affectedCount });
        }
        catch (Exception ex)
        {
            return Json(new { ok = false, error = ex.Message });
        }
    }

    // ─── Details — view permission (class-level) ───────────
    [HttpGet]
    public async Task<IActionResult> Details(int id, CancellationToken ct)
    {
        var l = await _context.Leads
            .AsNoTracking()
            .Where(x => x.Id == id)
            .Select(x => new
            {
                x.Id, x.FullName, x.Phone, x.AltPhone, x.Email, x.City,
                x.Location, x.BirthDate, x.Status, x.Priority, x.Staff,
                x.SecondaryStaff, x.Source, x.PrimarySource, x.ChannelPartner,
                x.CustomerType, x.CustomerCategory, x.LookingFor, x.Project,
                x.BHK, x.Furnished, x.MinPrice, x.MaxPrice, x.Price,
                x.MinArea, x.MaxArea, x.AreaSqft, x.AreaUnit, x.LatestRemark,
                x.RemarkAssignedTo, x.RemarkDate, x.AdditionalRequirements,
                x.Tags, x.CreatedAt, x.UpdatedAt, x.AssignedAt
            })
            .FirstOrDefaultAsync(ct);

        if (l == null) return Json(new { ok = false, error = "Lead not found" });
        return Json(new { ok = true, lead = l });
    }

    // ─── Delete — manage permission ────────────────────────
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequirePermission("followups.manage")]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        try
        {
            var fu = await _context.FollowUps
                .Include(f => f.Lead)
                .FirstOrDefaultAsync(f => f.Id == id, ct);
            if (fu == null)
                return Json(new { ok = false, error = "Follow-up not found" });

            var name = fu.Lead.FullName;
            var leadId = fu.LeadId;

            _context.FollowUps.Remove(fu);
            var lead = fu.Lead;
                var hasOtherFollowUps = await _context.FollowUps
                    .AnyAsync(f => f.LeadId == lead.Id && f.Id != fu.Id && f.Status != FollowUpStatus.Done, ct);

                if (!hasOtherFollowUps)
                {
                    lead.RemarkDate = null;
                    lead.LatestRemark = null;
                    lead.UpdatedAt = DateTime.UtcNow;
                }
            await _context.SaveChangesAsync(ct);

            await _activity.LogAsync(
                entity: "Lead", action: "FollowUpDeleted",
                title: name,
                detail: "Closed follow-up deleted",
                url: Url.Action("Index", "FollowUps"),
                entityId: leadId);

            return Json(new { ok = true });
        }
        catch (Exception ex)
        {
            return Json(new { ok = false, error = ex.Message });
        }
    }

    // ─── Bulk Delete — manage permission ───────────────────
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequirePermission("followups.manage")]
    public async Task<IActionResult> BulkDelete([FromForm] List<int> ids, CancellationToken ct)
    {
        try
        {
            if (ids == null || ids.Count == 0)
                return Json(new { ok = false, error = "No follow-ups selected" });

            var rows = await _context.FollowUps
            .Where(f => ids.Contains(f.Id))
            .ToListAsync(ct);

            if (rows.Count == 0)
                return Json(new { ok = false, error = "Only closed follow-ups can be deleted here." });

            _context.FollowUps.RemoveRange(rows);
            
            await _context.SaveChangesAsync(ct);

            await _activity.LogAsync(
                entity: "Lead", action: "FollowUpDeleted",
                title: $"{rows.Count} follow-up(s) deleted",
                detail: $"Bulk · {rows.Count} closed follow-ups",
                url: Url.Action("Index", "FollowUps"));

            return Json(new { ok = true, count = rows.Count });
        }
        catch (Exception ex)
        {
            return Json(new { ok = false, error = ex.Message });
        }
    }

    // ─── Export — view permission (class-level) ────────────
    [HttpGet]
    public async Task<IActionResult> Export(
        string? tab = "all", string? search = null, string? staff = null, string? status = null,
        DateTime? dateFrom = null, DateTime? dateTo = null,
        CancellationToken ct = default)
    {
        var query = _context.FollowUps
            .AsNoTracking()
            .Include(f => f.Lead)
            .AsQueryable();

        if (string.Equals(tab, "closed", StringComparison.OrdinalIgnoreCase))
            query = query.Where(f => f.Status == FollowUpStatus.Done);
        else if (!string.IsNullOrWhiteSpace(tab) && tab != "all")
            query = query.Where(f => f.Status != FollowUpStatus.Done);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(f =>
                f.Lead.FullName.Contains(term) ||
                f.Lead.Phone.Contains(term) ||
                (f.Lead.Email != null && f.Lead.Email.Contains(term)));
        }

        if (!string.IsNullOrWhiteSpace(staff))
            query = query.Where(f => (f.AssignedTo ?? f.Lead.Staff) == staff);

        if (dateFrom.HasValue)
        {
            var start = dateFrom.Value.Date;
            query = query.Where(f => f.DueDate >= start);
        }
        if (dateTo.HasValue)
        {
            var end = dateTo.Value.Date.AddDays(1);
            query = query.Where(f => f.DueDate < end);
        }
        if (!IsAdminUser)
        {
            var visible = await _teamScope.GetVisibleUsernamesAsync();
            query = query.Where(f => visible.Contains(f.AssignedTo ?? f.Lead.Staff));
        }

        var rows = await query.OrderBy(f => f.DueDate).ToListAsync(ct);
        var bytes = _followUpImportExport.Export(rows);

        return File(bytes,
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            $"followups_{DateTime.UtcNow:yyyyMMdd_HHmmss}.xlsx");
    }

    [HttpGet]
    public IActionResult DownloadSample()
    {
        var bytes = _followUpImportExport.Export(Array.Empty<FollowUp>());
        return File(bytes,
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            "followups_import_sample.xlsx");
    }

    // ─── Import — manage permission ────────────────────────
    [HttpPost]
    [RequestSizeLimit(20_000_000)]
    [ValidateAntiForgeryToken]
    [RequirePermission("followups.manage")]
    public async Task<IActionResult> Import(IFormFile file, CancellationToken ct)
    {
        if (file == null || file.Length == 0)
            return BadRequest(new { ok = false, message = "Please choose an .xlsx or .csv file." });

        var extension = Path.GetExtension(file.FileName);
        if (!extension.Equals(".xlsx", StringComparison.OrdinalIgnoreCase) &&
            !extension.Equals(".csv", StringComparison.OrdinalIgnoreCase))
            return BadRequest(new { ok = false, message = "Only .xlsx and .csv files are supported." });

        await using var stream = file.OpenReadStream();
        var parsed = await _followUpImportExport.ParseAsync(stream, file.FileName, ct);

        if (parsed.FileErrors.Count > 0)
            return BadRequest(new { ok = false, message = string.Join(" | ", parsed.FileErrors) });

        var phones = parsed.Rows.Where(r => r.IsValid).Select(r => r.Phone).Distinct().ToList();
        var leads = await _context.Leads
            .Where(l => phones.Contains(l.Phone))
            .ToListAsync(ct);

        var leadsByPhone = leads
            .GroupBy(l => new string(l.Phone.Where(char.IsDigit).ToArray()))
            .ToDictionary(g => g.Key, g => g.First());

        var rowResults = new List<object>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var inserted = 0;
        var skipped = 0;
        var errors = 0;
        var today = TodayIst();
        
        var visible = IsAdminUser ? null : await _teamScope.GetVisibleUsernamesAsync();
        foreach (var row in parsed.Rows)
        {
            if (!row.IsValid)
            {
                errors++;
                rowResults.Add(new { rowNumber = row.RowNumber, phone = row.Phone, status = "Error", message = string.Join("; ", row.Errors) });
                continue;
            }

            if (!leadsByPhone.TryGetValue(row.Phone, out var lead))
            {
                skipped++;
                rowResults.Add(new { rowNumber = row.RowNumber, phone = row.Phone, status = "Skipped", message = "No existing lead found for this phone." });
                continue;
            }

            var dueDate = row.DueDate ?? NowIst().AddDays(2);
            if (dueDate.TimeOfDay == TimeSpan.Zero)
                dueDate = dueDate.Date + NowIst().TimeOfDay;
            var duplicateKey = $"{lead.Id}|{dueDate:yyyyMMddHHmm}|{row.Remark}|{row.AssignedTo}";
            if (!seen.Add(duplicateKey))
            {
                skipped++;
                rowResults.Add(new { rowNumber = row.RowNumber, phone = row.Phone, status = "Skipped", message = "Duplicate follow-up row in this file." });
                continue;
            }

            if (visible != null && !visible.Contains(lead.Staff!)
                && !visible.Contains(lead.RemarkAssignedTo!)
                && !visible.Contains(lead.SecondaryStaff!))
            {
                skipped++;
                rowResults.Add(new { rowNumber = row.RowNumber, phone = row.Phone, status = "Skipped", message = "Lead is not in your team." });
                continue;
            }

            foreach (var (prop, value) in row.LeadValues)
                typeof(Lead).GetProperty(prop)!.SetValue(lead, value);
            if (row.LeadValues.Count > 0) lead.UpdatedAt = DateTime.UtcNow;

            var followUp = new FollowUp
            {
                LeadId = lead.Id,
                DueDate = dueDate,
                Remark = row.Remark,
                AssignedTo = row.AssignedTo ?? lead.RemarkAssignedTo ?? lead.Staff,
                Status = row.Status.Equals(FollowUpStatus.Done, StringComparison.OrdinalIgnoreCase)
                    ? FollowUpStatus.Done : FollowUpStatus.Pending,
                CompletedAt = row.Status.Equals(FollowUpStatus.Done, StringComparison.OrdinalIgnoreCase)
                    ? DateTime.UtcNow : null,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = CurrentUserDisplay
            };

            _context.FollowUps.Add(followUp);

            if (followUp.Status == FollowUpStatus.Pending &&
                (!lead.RemarkDate.HasValue || dueDate <= lead.RemarkDate.Value))
            {
                lead.RemarkDate = dueDate;
                lead.LatestRemark = row.Remark ?? lead.LatestRemark;
                lead.RemarkAssignedTo = followUp.AssignedTo;
                lead.UpdatedAt = DateTime.UtcNow;
            }

            inserted++;
            rowResults.Add(new { rowNumber = row.RowNumber, phone = row.Phone, status = "Imported", message = "Follow-up imported." });
        }

        await _context.SaveChangesAsync(ct);

        if (inserted > 0)
        {
            await _activity.LogAsync(
                entity: "Lead", action: "FollowUpsImported",
                title: $"{inserted} follow-up(s) imported",
                detail: $"{skipped} skipped · {errors} errors",
                url: Url.Action("Index", "FollowUps"));
        }

        return Json(new
        {
            ok = true,
            totalRows = parsed.Rows.Count,
            insertedCount = inserted,
            skippedCount = skipped,
            errorCount = errors,
            rows = rowResults
        });
    }

        [HttpGet]
    [RequirePermission("followups.manage")]
    public async Task<IActionResult> SearchLeads(string q, CancellationToken ct)
    {
        q = (q ?? "").Trim();
        if (q.Length < 2) return Json(Array.Empty<object>());

        var query = _context.Leads.AsNoTracking()
            .Where(l => (l.FullName.Contains(q) || l.Phone.Contains(q))
                        && l.Status != LeadStatus.Converted);

        if (!IsAdminUser)
        {
            var visible = await _teamScope.GetVisibleUsernamesAsync();
            query = query.Where(l => visible.Contains(l.Staff!)
                || visible.Contains(l.RemarkAssignedTo!)
                || visible.Contains(l.SecondaryStaff!));
        }

        return Json(await query.OrderBy(l => l.FullName).Take(10)
            .Select(l => new { l.Id, l.FullName, l.Phone, l.Status })
            .ToListAsync(ct));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequirePermission("followups.manage")]
    public async Task<IActionResult> Create(int leadId, string? staff, DateTime? dueAt,
        string? remark, CancellationToken ct)
    {
        if (!dueAt.HasValue || string.IsNullOrWhiteSpace(remark))
            return Json(new { ok = false, error = "Date and remark are required." });

        var lead = await _context.Leads.FirstOrDefaultAsync(l => l.Id == leadId, ct);
        if (lead == null || lead.Status == LeadStatus.Converted)
            return Json(new { ok = false, error = "Lead not available." });

        if (!IsAdminUser)
        {
            var visible = await _teamScope.GetVisibleUsernamesAsync();
            if (!visible.Contains(lead.Staff!) && !visible.Contains(lead.RemarkAssignedTo!)
                && !visible.Contains(lead.SecondaryStaff!))
                return Json(new { ok = false, error = "Lead not available." });
        }

        var text = remark.Trim();
        if (text.Length > 1000) text = text[..1000];
        var assignee = string.IsNullOrWhiteSpace(staff) ? lead.Staff : staff.Trim();

        // Pending follow-up hai toh usi ko update karo, duplicate nahi banega
        var targets = await _context.FollowUps
            .Where(f => f.LeadId == leadId && f.Status != FollowUpStatus.Done)
            .ToListAsync(ct);

        if (targets.Count == 0)
        {
            var fresh = new FollowUp
            {
                LeadId = leadId,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = CurrentUserDisplay
            };
            _context.FollowUps.Add(fresh);
            targets.Add(fresh);
        }

        foreach (var fu in targets)
        {
            fu.DueDate = dueAt.Value;
            fu.Remark = text;
            fu.AssignedTo = assignee;
            fu.Status = FollowUpStatus.Pending;
            fu.UpdatedAt = DateTime.UtcNow;
        }

        if (lead.Status == "Closed") lead.Status = "Contacted";
        lead.RemarkDate = dueAt.Value;
        lead.LatestRemark = text;
        lead.RemarkAssignedTo = assignee;
        lead.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync(ct);

        await _activity.LogAsync(
            entity: "Lead", action: "FollowUpAdded", title: lead.FullName,
            detail: $"Due: {dueAt.Value:dd MMM yyyy, hh:mm tt}",
            url: Url.Action("Index", "FollowUps"), entityId: lead.Id);

        return Json(new { ok = true });
    }

  // ─── Edit — manage permission ──────────────────────────
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequirePermission("followups.manage")]
    public async Task<IActionResult> Edit(int id, string? status, string? staff,
        DateTime? dueAt, string? remark, CancellationToken ct)
    {
        try
        {
            var fu = await _context.FollowUps
                .Include(f => f.Lead)
                .FirstOrDefaultAsync(f => f.Id == id, ct);
            if (fu == null)
                return Json(new { ok = false, error = "Follow-up not found" });
            if (!dueAt.HasValue)
                return Json(new { ok = false, error = "Follow-up date & time is required." });

            var cleanStaff = string.IsNullOrWhiteSpace(staff) ? null : staff.Trim();
            if (cleanStaff?.Length > 50) cleanStaff = cleanStaff[..50];
            var cleanRemark = string.IsNullOrWhiteSpace(remark) ? null : remark.Trim();
            if (cleanRemark?.Length > 1000) cleanRemark = cleanRemark[..1000];

            var lead = fu.Lead;

            // ═══ Staff change → Lead.Staff bhi update kar ═══
            if (cleanStaff != null)
            {
                lead.Staff = cleanStaff;
            }

            // ═══ Status change → Lead.Status + Fu.Status dono sync ═══
            if (!string.IsNullOrWhiteSpace(status))
            {
                var cleanStatus = status.Trim();
                lead.Status = string.Equals(cleanStatus, LeadStatus.Converted, StringComparison.OrdinalIgnoreCase)
                    ? LeadStatus.Converted
                    : cleanStatus;

                if (string.Equals(cleanStatus, "Closed", StringComparison.OrdinalIgnoreCase))
                {
                    fu.Status = FollowUpStatus.Done;
                    fu.CompletedAt = DateTime.UtcNow;
                }
                else
                {
                    fu.Status = FollowUpStatus.Pending;
                    fu.CompletedAt = null;
                }
            }

            // ═══ Date + remark update ═══
            if (string.Equals(lead.Status, LeadStatus.Converted, StringComparison.OrdinalIgnoreCase))
            {
                var nowIst = NowIst();
                fu.Status = FollowUpStatus.Done;
                fu.CompletedAt = DateTime.UtcNow;
                fu.Remark = cleanRemark ?? fu.Remark;
                fu.AssignedTo = cleanStaff;
                fu.UpdatedAt = DateTime.UtcNow;

                lead.RemarkDate = null;
                lead.LatestRemark = cleanRemark ?? $"Converted on {nowIst:dd MMM yyyy, hh:mm tt}";
                lead.RemarkAssignedTo = cleanStaff;
                lead.UpdatedAt = DateTime.UtcNow;
            }
            else
            {
                fu.DueDate = dueAt.Value;
                fu.Remark = cleanRemark;
                fu.AssignedTo = cleanStaff;
                fu.UpdatedAt = DateTime.UtcNow;

                lead.RemarkDate = dueAt.Value;
                lead.LatestRemark = cleanRemark;
                lead.RemarkAssignedTo = cleanStaff;
                lead.UpdatedAt = DateTime.UtcNow;
            }

            await _context.SaveChangesAsync(ct);

            await _activity.LogAsync(
                entity: "Lead", action: "FollowUpUpdated",
                title: lead.FullName,
                detail: $"Due: {dueAt.Value:dd MMM yyyy, hh:mm tt} · Status: {lead.Status}" +
                        (cleanStaff != null ? $" · Staff: {cleanStaff}" : ""),
                url: Url.Action("Index", "FollowUps"),
                entityId: lead.Id);

            return Json(new { ok = true });
        }
        catch (Exception ex)
        {
            return Json(new { ok = false, error = ex.Message });
        }
    }
}