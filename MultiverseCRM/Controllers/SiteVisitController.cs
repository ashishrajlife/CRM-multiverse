using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MultiverseCRM.Data;
using MultiverseCRM.Models;
using MultiverseCRM.Services;
using System.Globalization;
using System.Security.Claims;
using System.Text;

namespace MultiverseCRM.Controllers;

[Authorize]
public class SiteVisitController : Controller
{
    private const int DefaultPageSize = 12;

    private readonly AppDbContext _context;
    private readonly IAccessService _accessService;
    private readonly IPunchLocationResolver _locationResolver;

    public SiteVisitController(
        AppDbContext context,
        IAccessService accessService,
        IPunchLocationResolver locationResolver)
    {
        _context = context;
        _accessService = accessService;
        _locationResolver = locationResolver;
    }

    public class SiteVisitRowVm
    {
        public int Id { get; set; }
        public int UserId { get; set; }
        public string ExecutiveName { get; set; } = "";
        public string RoleName { get; set; } = "Employee";
        public string VisitorName { get; set; } = "—";
        public string VisitorPhone { get; set; } = "—";
        public string ProjectName { get; set; } = "—";
        public int? LeadId { get; set; }
        public string Status { get; set; } = SiteVisitStatus.Scheduled;
        public string ScheduledAtIst { get; set; } = "—";
        public string CheckInAtIst { get; set; } = "—";
        public string CheckOutAtIst { get; set; } = "—";
        public string PlaceName { get; set; } = "Location unavailable";
        public string? SelfieUrl { get; set; }
        public string? FeedbackNotes { get; set; }
    }

    public class SiteVisitDashboardVm
    {
        public string TenantName { get; set; } = "";
        public string ViewerName { get; set; } = "";
        public string ViewerRole { get; set; } = "";
        public string AccessScope { get; set; } = "Own";
        public bool CanFilterEmployees { get; set; }
        public string FromDate { get; set; } = "";
        public string ToDate { get; set; } = "";
        public int? SelectedUserId { get; set; }
        public string? StatusFilter { get; set; }
        public string? SearchQuery { get; set; }
        public int TotalVisits { get; set; }
        public int TodayScheduled { get; set; }
        public int TodayCompleted { get; set; }
        public int PageNumber { get; set; } = 1;
        public int TotalPages { get; set; } = 1;
        public List<EmployeeOptionVm> Employees { get; set; } = new();
        public List<ProjectOptionVm> Projects { get; set; } = new();
        public List<LeadOptionVm> Leads { get; set; } = new();
        public List<SiteVisitRowVm> Rows { get; set; } = new();
    }

    public record EmployeeOptionVm(int Id, string Label);
    public record ProjectOptionVm(int Id, string Name);
    public record LeadOptionVm(int Id, string Label);

    private sealed record ViewerScopeContext(
        int TenantId,
        string TenantName,
        User CurrentUser,
        List<User> AllowedUsers,
        HashSet<int> AllowedUserIds,
        string ScopeLabel,
        bool CanFilterEmployees);

    private async Task<ViewerScopeContext?> BuildViewerScopeAsync()
    {
        var access = await _accessService.GetAsync();
        if (access.IsSuperAdmin || !access.HasFeature("SiteVisits"))
            return null;

        var tenantIdClaim = User.FindFirstValue("TenantId");
        if (!int.TryParse(tenantIdClaim, out int tenantId) || tenantId <= 0)
            return null;

        var tenantName = User.FindFirstValue("TenantName") ?? "Workspace";

        var tenantUsers = await _context.Users
            .IgnoreQueryFilters()
            .Include(u => u.Role)
            .Where(u => u.TenantId == tenantId && u.IsActive)
            .ToListAsync();

        var currentUser = ResolveCurrentUser(tenantUsers, User);
        if (currentUser == null || currentUser.TenantId != tenantId)
            return null;

        var (allowedUsers, scopeLabel, canFilter) = GetAllowedUsersForViewer(currentUser, tenantUsers, tenantId);
        if (allowedUsers.Count == 0)
            return null;

        return new ViewerScopeContext(
            tenantId,
            tenantName,
            currentUser,
            allowedUsers,
            allowedUsers.Select(u => u.Id).ToHashSet(),
            scopeLabel,
            canFilter);
    }

    [HttpGet]
    public async Task<IActionResult> Index(
        string? fromDate = null,
        string? toDate = null,
        int? employeeId = null,
        string? status = null,
        string? q = null,
        int page = 1)
    {
        var ctx = await BuildViewerScopeAsync();
        if (ctx == null)
            return Forbid();

        int? effectiveUserId = ctx.CanFilterEmployees && employeeId.HasValue && ctx.AllowedUserIds.Contains(employeeId.Value)
            ? employeeId.Value
            : (!ctx.CanFilterEmployees ? ctx.CurrentUser.Id : null);

        var scopedUserIds = effectiveUserId.HasValue
            ? new HashSet<int> { effectiveUserId.Value }
            : ctx.AllowedUserIds;

        var nowIst = IstTime.ToIst(DateTime.UtcNow);
        var (parsedFromIst, parsedToIst) = NormalizeDateRange(fromDate, toDate, nowIst.Date.AddDays(-6), nowIst.Date);

        var rangeStartUtc = IstTime.IstToUtc(parsedFromIst);
        var rangeEndExclusiveUtc = IstTime.IstToUtc(parsedToIst.AddDays(1));
        var todayStartUtc = IstTime.IstToUtc(nowIst.Date);
        var todayEndExclusiveUtc = IstTime.IstToUtc(nowIst.Date.AddDays(1));

        var visits = await _context.SiteVisits
            .IgnoreQueryFilters()
            .Include(v => v.User).ThenInclude(u => u!.Role)
            .Include(v => v.Project)
            .Include(v => v.Lead)
            .Where(v => v.TenantId == ctx.TenantId &&
                        scopedUserIds.Contains(v.UserId) &&
                        v.ScheduledAtUtc >= rangeStartUtc &&
                        v.ScheduledAtUtc < rangeEndExclusiveUtc)
            .OrderByDescending(v => v.ScheduledAtUtc)
            .ToListAsync();

        if (!string.IsNullOrWhiteSpace(status) && !string.Equals(status, "All", StringComparison.OrdinalIgnoreCase))
        {
            visits = visits.Where(v => string.Equals(v.Status, status.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
        }

        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim();
            visits = visits.Where(v =>
                (v.VisitorName ?? "").Contains(term, StringComparison.OrdinalIgnoreCase) ||
                (v.VisitorPhone ?? "").Contains(term, StringComparison.OrdinalIgnoreCase) ||
                (v.Project?.Name ?? "").Contains(term, StringComparison.OrdinalIgnoreCase) ||
                (v.LocationAddress ?? "").Contains(term, StringComparison.OrdinalIgnoreCase) ||
                (v.User?.FullName ?? v.User?.Username ?? "").Contains(term, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        var totalVisits = visits.Count;
        var totalPages = Math.Max(1, (int)Math.Ceiling(totalVisits / (double)DefaultPageSize));
        var safePage = Math.Clamp(page, 1, totalPages);

        var pagedVisits = visits
            .Skip((safePage - 1) * DefaultPageSize)
            .Take(DefaultPageSize)
            .ToList();

        var todayVisits = await _context.SiteVisits
            .IgnoreQueryFilters()
            .Where(v => v.TenantId == ctx.TenantId &&
                        ctx.AllowedUserIds.Contains(v.UserId) &&
                        v.ScheduledAtUtc >= todayStartUtc &&
                        v.ScheduledAtUtc < todayEndExclusiveUtc)
            .Select(v => v.Status)
            .ToListAsync();

        var projects = await _context.Projects
            .IgnoreQueryFilters()
            .Where(p => p.TenantId == ctx.TenantId && p.IsActive)
            .OrderBy(p => p.Name)
            .Select(p => new ProjectOptionVm(p.Id, p.Name))
            .ToListAsync();

        var leads = await _context.Leads
            .IgnoreQueryFilters()
            .Where(l => l.TenantId == ctx.TenantId)
            .OrderByDescending(l => l.Id)
            .Take(200)
            .Select(l => new LeadOptionVm(l.Id, string.IsNullOrWhiteSpace(l.Phone) ? l.FullName : $"{l.FullName} ({l.Phone})"))
            .ToListAsync();

        var vm = new SiteVisitDashboardVm
        {
            TenantName = ctx.TenantName,
            ViewerName = string.IsNullOrWhiteSpace(ctx.CurrentUser.FullName) ? ctx.CurrentUser.Username : ctx.CurrentUser.FullName,
            ViewerRole = ctx.CurrentUser.Role?.Name ?? "Member",
            AccessScope = ctx.ScopeLabel,
            CanFilterEmployees = ctx.CanFilterEmployees,
            FromDate = parsedFromIst.ToString("yyyy-MM-dd"),
            ToDate = parsedToIst.ToString("yyyy-MM-dd"),
            SelectedUserId = effectiveUserId,
            StatusFilter = status?.Trim(),
            SearchQuery = q?.Trim(),
            TotalVisits = totalVisits,
            TodayScheduled = todayVisits.Count,
            TodayCompleted = todayVisits.Count(s => string.Equals(s, SiteVisitStatus.Completed, StringComparison.OrdinalIgnoreCase)),
            PageNumber = safePage,
            TotalPages = totalPages,
            Employees = ctx.AllowedUsers
                .OrderBy(u => u.FullName)
                .Select(u => new EmployeeOptionVm(
                    u.Id,
                    string.IsNullOrWhiteSpace(u.FullName) ? u.Username : $"{u.FullName} (@{u.Username})"))
                .ToList(),
            Projects = projects,
            Leads = leads,
            Rows = pagedVisits.Select(v => new SiteVisitRowVm
            {
                Id = v.Id,
                UserId = v.UserId,
                ExecutiveName = string.IsNullOrWhiteSpace(v.User?.FullName) ? (v.User?.Username ?? "User") : v.User!.FullName,
                RoleName = v.User?.Role?.Name ?? "Employee",
                VisitorName = string.IsNullOrWhiteSpace(v.VisitorName) ? (v.Lead?.FullName ?? "—") : v.VisitorName!,
                VisitorPhone = string.IsNullOrWhiteSpace(v.VisitorPhone) ? (v.Lead?.Phone ?? "—") : v.VisitorPhone!,
                ProjectName = v.Project?.Name ?? v.Lead?.Project ?? "—",
                LeadId = v.LeadId,
                Status = v.Status,
                ScheduledAtIst = IstTime.Format(v.ScheduledAtUtc),
                CheckInAtIst = v.CheckInAtUtc.HasValue ? IstTime.Format(v.CheckInAtUtc.Value) : "—",
                CheckOutAtIst = v.CheckOutAtUtc.HasValue ? IstTime.Format(v.CheckOutAtUtc.Value) : "—",
                PlaceName = string.IsNullOrWhiteSpace(v.LocationAddress) ? "Location unavailable" : v.LocationAddress!,
                SelfieUrl = v.SelfieUrl,
                FeedbackNotes = v.FeedbackNotes
            }).ToList()
        };

        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(
        string scheduledAtIst,
        int? assignedUserId = null,
        int? leadId = null,
        int? projectId = null,
        string? visitorName = null,
        string? visitorPhone = null,
        string? feedbackNotes = null)
    {
        var ctx = await BuildViewerScopeAsync();
        if (ctx == null)
            return Forbid();

        if (!DateTime.TryParse(scheduledAtIst, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dtScheduled))
        {
            TempData["Toast"] = "Please enter a valid visit date & time.";
            TempData["ToastTone"] = "error";
            return RedirectToAction(nameof(Index));
        }

        int targetUserId = (ctx.CanFilterEmployees && assignedUserId.HasValue && ctx.AllowedUserIds.Contains(assignedUserId.Value))
            ? assignedUserId.Value
            : ctx.CurrentUser.Id;

        Lead? lead = null;
        if (leadId.HasValue && leadId.Value > 0)
        {
            lead = await _context.Leads
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(l => l.Id == leadId.Value && l.TenantId == ctx.TenantId);
        }

        var visit = new SiteVisit
        {
            TenantId = ctx.TenantId,
            UserId = targetUserId,
            LeadId = lead?.Id,
            ProjectId = projectId is > 0 ? projectId : lead?.ProjectId,
            VisitorName = !string.IsNullOrWhiteSpace(visitorName) ? visitorName.Trim() : lead?.FullName,
            VisitorPhone = !string.IsNullOrWhiteSpace(visitorPhone) ? visitorPhone.Trim() : lead?.Phone,
            Status = SiteVisitStatus.Scheduled,
            ScheduledAtUtc = IstTime.IstToUtc(dtScheduled),
            FeedbackNotes = feedbackNotes?.Trim(),
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow
        };

        _context.SiteVisits.Add(visit);
        await _context.SaveChangesAsync();

        TempData["Toast"] = "Site visit scheduled.";
        TempData["ToastTone"] = "success";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RecordCheckIn(
        int id,
        decimal? latitude = null,
        decimal? longitude = null,
        decimal? accuracyMeters = null,
        string? locationAddress = null,
        string? selfieUrl = null,
        string? deviceInfo = null)
    {
        var ctx = await BuildViewerScopeAsync();
        if (ctx == null)
            return Forbid();

        var visit = await _context.SiteVisits
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(v => v.Id == id && v.TenantId == ctx.TenantId);

        if (visit == null || !ctx.AllowedUserIds.Contains(visit.UserId))
            return Forbid();

        var resolvedPlace = latitude.HasValue && longitude.HasValue
        ? await _locationResolver.ResolvePlaceNameAsync(latitude.Value, longitude.Value, locationAddress)
        : locationAddress;

        visit.CheckInAtUtc = DateTime.UtcNow;
        visit.Status = SiteVisitStatus.CheckedIn;
        visit.Latitude = latitude ?? visit.Latitude;
        visit.Longitude = longitude ?? visit.Longitude;
        visit.AccuracyMeters = accuracyMeters ?? visit.AccuracyMeters;
        if (!string.IsNullOrWhiteSpace(resolvedPlace))
            visit.LocationAddress = resolvedPlace.Length > 350 ? resolvedPlace[..350] : resolvedPlace;
        if (!string.IsNullOrWhiteSpace(selfieUrl))
            visit.SelfieUrl = selfieUrl.Trim();
        if (!string.IsNullOrWhiteSpace(deviceInfo))
            visit.DeviceInfo = deviceInfo.Trim();
        visit.UpdatedAtUtc = DateTime.UtcNow;

        await _context.SaveChangesAsync();

        TempData["Toast"] = "Site visit check-in recorded.";
        TempData["ToastTone"] = "success";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CompleteVisit(int id, string? feedbackNotes = null)
    {
        var ctx = await BuildViewerScopeAsync();
        if (ctx == null)
            return Forbid();

        var visit = await _context.SiteVisits
            .IgnoreQueryFilters()
            .Include(v => v.Lead)
            .FirstOrDefaultAsync(v => v.Id == id && v.TenantId == ctx.TenantId);

        if (visit == null || !ctx.AllowedUserIds.Contains(visit.UserId))
            return Forbid();

        visit.CheckOutAtUtc ??= DateTime.UtcNow;
        visit.Status = SiteVisitStatus.Completed;
        if (!string.IsNullOrWhiteSpace(feedbackNotes))
            visit.FeedbackNotes = feedbackNotes.Trim();
        visit.UpdatedAtUtc = DateTime.UtcNow;

        if (visit.Lead != null)
        {
            visit.Lead.SiteVisitCompleted = true;
            visit.Lead.UpdatedAt = DateTime.UtcNow;
        }

        await _context.SaveChangesAsync();

        TempData["Toast"] = "Site visit marked completed.";
        TempData["ToastTone"] = "success";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> ExportCsv(string? fromDate = null, string? toDate = null, int? employeeId = null)
    {
        var ctx = await BuildViewerScopeAsync();
        if (ctx == null)
            return Forbid();

        int? effectiveUserId = ctx.CanFilterEmployees && employeeId.HasValue && ctx.AllowedUserIds.Contains(employeeId.Value)
            ? employeeId.Value
            : (!ctx.CanFilterEmployees ? ctx.CurrentUser.Id : null);

        var scopedUserIds = effectiveUserId.HasValue
            ? new HashSet<int> { effectiveUserId.Value }
            : ctx.AllowedUserIds;

        var nowIst = IstTime.ToIst(DateTime.UtcNow);
        var (parsedFromIst, parsedToIst) = NormalizeDateRange(fromDate, toDate, nowIst.Date.AddDays(-6), nowIst.Date);
        var rangeStartUtc = IstTime.IstToUtc(parsedFromIst);
        var rangeEndExclusiveUtc = IstTime.IstToUtc(parsedToIst.AddDays(1));

        var visits = await _context.SiteVisits
            .IgnoreQueryFilters()
            .Include(v => v.User)
            .Include(v => v.Project)
            .Where(v => v.TenantId == ctx.TenantId &&
                        scopedUserIds.Contains(v.UserId) &&
                        v.ScheduledAtUtc >= rangeStartUtc &&
                        v.ScheduledAtUtc < rangeEndExclusiveUtc)
            .OrderByDescending(v => v.ScheduledAtUtc)
            .ToListAsync();

        var sb = new StringBuilder();
        sb.AppendLine("Executive,Visitor,Phone,Project,Status,ScheduledIST,CheckInIST,CheckOutIST,Location");

        foreach (var v in visits)
        {
            var execName = string.IsNullOrWhiteSpace(v.User?.FullName) ? (v.User?.Username ?? "") : v.User!.FullName;
            sb.AppendLine(string.Join(",",
                Csv(execName),
                Csv(v.VisitorName ?? ""),
                Csv(v.VisitorPhone ?? ""),
                Csv(v.Project?.Name ?? ""),
                Csv(v.Status),
                Csv(IstTime.Format(v.ScheduledAtUtc)),
                Csv(v.CheckInAtUtc.HasValue ? IstTime.Format(v.CheckInAtUtc.Value) : ""),
                Csv(v.CheckOutAtUtc.HasValue ? IstTime.Format(v.CheckOutAtUtc.Value) : ""),
                Csv(v.LocationAddress ?? "")));
        }

        return File(Encoding.UTF8.GetBytes(sb.ToString()), "text/csv; charset=utf-8", $"SiteVisits_{parsedFromIst:yyyyMMdd}_{parsedToIst:yyyyMMdd}.csv");
    }

    private static string Csv(string val) => $"\"{val.Replace("\"", "\"\"")}\"";

    private static (DateTime FromIst, DateTime ToIst) NormalizeDateRange(
        string? fromDate, string? toDate, DateTime defaultFrom, DateTime defaultTo)
    {
        var f = DateTime.TryParseExact(fromDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var pf) ? pf.Date : defaultFrom.Date;
        var t = DateTime.TryParseExact(toDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var pt) ? pt.Date : defaultTo.Date;
        return t < f ? (f, f) : (f, t);
    }

    private static User? ResolveCurrentUser(List<User> tenantUsers, ClaimsPrincipal principal)
    {
        var idClaim = principal.FindFirstValue(ClaimTypes.NameIdentifier) ?? principal.FindFirstValue("UserId");
        if (int.TryParse(idClaim, out int uid))
        {
            var byId = tenantUsers.FirstOrDefault(u => u.Id == uid);
            if (byId != null) return byId;
        }

        var username = principal.Identity?.Name ?? principal.FindFirstValue(ClaimTypes.Name);
        return string.IsNullOrWhiteSpace(username)
            ? null
            : tenantUsers.FirstOrDefault(u => string.Equals(u.Username, username, StringComparison.OrdinalIgnoreCase));
    }

    private static (List<User> AllowedUsers, string Scope, bool CanFilter) GetAllowedUsersForViewer(
        User viewer, List<User> allTenantUsers, int tenantId)
    {
        var roleName = (viewer.Role?.Name ?? "").Trim();
        var normalizedRole = roleName.Replace(" ", "", StringComparison.OrdinalIgnoreCase);
        var scope = (viewer.Role?.DataScope ?? "Own").Trim();
        int? roleLevel = viewer.Role?.Level;

        if (string.Equals(normalizedRole, "SuperAdmin", StringComparison.OrdinalIgnoreCase) ||
            (roleLevel.HasValue && roleLevel.Value <= 0))
        {
            return (new List<User>(), "None", false);
        }

        var sameTenantUsers = allTenantUsers.Where(u => u.TenantId == tenantId && u.IsActive).ToList();

        if (string.Equals(roleName, "Admin", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(scope, "All", StringComparison.OrdinalIgnoreCase) ||
            roleLevel == 1)
        {
            return (sameTenantUsers, "All", true);
        }

        if (string.Equals(roleName, "Manager", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(scope, "Team", StringComparison.OrdinalIgnoreCase) ||
            roleLevel == 2)
        {
            var allowedIds = new HashSet<int> { viewer.Id };
            bool added;
            do
            {
                added = false;
                foreach (var u in sameTenantUsers)
                {
                    if (u.ReportsToUserId.HasValue &&
                        allowedIds.Contains(u.ReportsToUserId.Value) &&
                        allowedIds.Add(u.Id))
                    {
                        added = true;
                    }
                }
            } while (added);

            return (sameTenantUsers.Where(u => allowedIds.Contains(u.Id)).ToList(), "Team", true);
        }

        return (sameTenantUsers.Where(u => u.Id == viewer.Id).ToList(), "Own", false);
    }
}