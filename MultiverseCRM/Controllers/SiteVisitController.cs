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
    private const int GeoRadiusM = 200;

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
        public string ScheduledIso { get; set; } = "";
        public int? ProjectId { get; set; }
        public int? PropertyId { get; set; }
        public string SiteType { get; set; } = "Custom";
        public string SiteSub { get; set; } = "";
        public string Address { get; set; } = "";
        public string? MapUrl { get; set; }
        public int? DistanceM { get; set; }
        public string ScheduledAtIst { get; set; } = "—";
        public string CheckInAtIst { get; set; } = "—";
        public string CheckOutAtIst { get; set; } = "—";
        public string PlaceName { get; set; } = "Location unavailable";
        public string? SelfieUrl { get; set; }
        public string? ReachedMapUrl { get; set; }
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
        public int ViewerId { get; set; }
        public List<DestOptionVm> Destinations { get; set; } = new();
        public List<ProjectOptionVm> Properties { get; set; } = new();
        public List<LeadOptionVm> Leads { get; set; } = new();
        public List<SiteVisitRowVm> Rows { get; set; } = new();
    }

    public record EmployeeOptionVm(int Id, string Label);
    public record DestOptionVm(string Value, string Name, string Address, bool HasPin, int? ProjectId);
    public record ProjectOptionVm(int Id, string Name);
    public record LeadOptionVm(int Id, string Label, string Name, string Phone);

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
        var (parsedFromIst, parsedToIst) = NormalizeDateRange(fromDate, toDate, nowIst.Date.AddDays(-7), nowIst.Date.AddDays(30));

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
                (v.DestinationName ?? "").Contains(term, StringComparison.OrdinalIgnoreCase) ||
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

        var properties = await _context.Properties
            .IgnoreQueryFilters()
            .Where(p => p.TenantId == ctx.TenantId && p.IsActive)
            .OrderBy(p => p.UnitNumber)
            .Select(p => new ProjectOptionVm(p.Id, p.UnitNumber))
            .ToListAsync();

        var projectPins = await _context.Projects.IgnoreQueryFilters().AsNoTracking()
            .Where(p => p.TenantId == ctx.TenantId && p.IsActive).OrderBy(p => p.Name)
            .Select(p => new DestOptionVm("project:" + p.Id, p.Name, p.FullAddress ?? "", p.Latitude != null && p.Longitude != null, p.Id))
            .ToListAsync();
        var propertyRows = await _context.Properties.IgnoreQueryFilters().AsNoTracking().Include(p => p.Project)
            .Where(p => p.TenantId == ctx.TenantId && p.IsActive).OrderBy(p => p.UnitNumber)
            .ToListAsync();
        var destinations = projectPins.Concat(propertyRows.Select(p => new DestOptionVm(
            "property:" + p.Id, p.UnitNumber, p.FullAddress ?? p.Project?.FullAddress ?? "",
            (p.Latitude ?? p.Project?.Latitude) != null && (p.Longitude ?? p.Project?.Longitude) != null, p.ProjectId))).ToList();

        var leads = await ScopedLeads(ctx)
            .OrderByDescending(l => l.Id)
            .Take(200)
            .Select(l => new LeadOptionVm(l.Id, string.IsNullOrWhiteSpace(l.Phone) ? l.FullName : $"{l.FullName} ({l.Phone})", l.FullName, l.Phone))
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
            Properties = properties,
            ViewerId = ctx.CurrentUser.Id,
            Destinations = destinations,
            Leads = leads,
            Rows = pagedVisits.Select(v => new SiteVisitRowVm
            {
                Id = v.Id,
                UserId = v.UserId,
                ExecutiveName = string.IsNullOrWhiteSpace(v.User?.FullName) ? (v.User?.Username ?? "User") : v.User!.FullName,
                RoleName = v.User?.Role?.Name ?? "Employee",
                VisitorName = string.IsNullOrWhiteSpace(v.VisitorName) ? (v.Lead?.FullName ?? "—") : v.VisitorName!,
                VisitorPhone = string.IsNullOrWhiteSpace(v.VisitorPhone) ? (v.Lead?.Phone ?? "—") : v.VisitorPhone!,
                ProjectName = v.DestinationName ?? v.Project?.Name ?? v.Lead?.Project ?? "—",
                LeadId = v.LeadId,
                Status = v.Status,
                ScheduledIso = IstTime.ToIst(v.ScheduledAtUtc).ToString("yyyy-MM-ddTHH:mm"),
                ScheduledAtIst = IstTime.Format(v.ScheduledAtUtc),
                CheckInAtIst = v.CheckInAtUtc.HasValue ? IstTime.Format(v.CheckInAtUtc.Value) : "—",
                CheckOutAtIst = v.CheckOutAtUtc.HasValue ? IstTime.Format(v.CheckOutAtUtc.Value) : "—",
                PlaceName = string.IsNullOrWhiteSpace(v.LocationAddress) ? "Location unavailable" : v.LocationAddress!,
                SelfieUrl = v.SelfieUrl,
                FeedbackNotes = v.FeedbackNotes
            }).ToList()
        };

        var destByKey = destinations.ToDictionary(d => d.Value);
        foreach (var row in vm.Rows)
        {
            var v = pagedVisits.First(x => x.Id == row.Id);
            destByKey.TryGetValue("project:" + v.ProjectId, out var proj);
            destByKey.TryGetValue("property:" + v.PropertyId, out var unit);
            var site = unit ?? proj;

            (row.ProjectId, row.PropertyId, row.DistanceM) = (v.ProjectId, v.PropertyId, v.ReachedDistanceM);
            row.SiteType = v.PropertyId != null ? "Property" : v.ProjectId != null ? "Project" : "Custom";
            row.ProjectName = site?.Name ?? (row.SiteType == "Custom" ? "Custom location" : "—");
            row.SiteSub = unit != null ? proj?.Name ?? "" : "";

            var address = v.DestinationName ?? "";
            if (site != null && address.StartsWith(site.Name + ", ")) address = address[(site.Name.Length + 2)..];
            if (string.IsNullOrWhiteSpace(address)) address = site?.Address ?? v.Project?.Location ?? "";
            row.Address = address;
            if (v.DestinationLat != null && v.DestinationLng != null)
                row.MapUrl = FormattableString.Invariant($"https://www.google.com/maps?q={v.DestinationLat},{v.DestinationLng}");
            if (v.CheckInAtUtc != null && v.Latitude != null && v.Longitude != null)
            row.ReachedMapUrl = FormattableString.Invariant($"https://www.google.com/maps?q={v.Latitude},{v.Longitude}");    
        }

        return View(vm);
    }

    private IActionResult Back(string msg, bool ok = false)
    {
        TempData["Toast"] = msg;
        TempData["ToastTone"] = ok ? "success" : "error";
        return RedirectToAction(nameof(Index));
    }

    private static bool TryFutureUtc(string? ist, out DateTime utc)
    {
        utc = default;
        if (!DateTime.TryParse(ist, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return false;
        utc = IstTime.IstToUtc(d);
        return utc > DateTime.UtcNow;
    }

    private static string Cut(string s, int max) => s.Length > max ? s[..max] : s;

    private static double DistanceM(double lat1, double lng1, double lat2, double lng2)
    {
        const double r = Math.PI / 180;
        var a = Math.Pow(Math.Sin((lat2 - lat1) * r / 2), 2)
              + Math.Cos(lat1 * r) * Math.Cos(lat2 * r) * Math.Pow(Math.Sin((lng2 - lng1) * r / 2), 2);
        return 12742000 * Math.Asin(Math.Sqrt(a));
    }

    private IQueryable<Lead> ScopedLeads(ViewerScopeContext ctx)
    {
        var q = _context.Leads.IgnoreQueryFilters().Where(l => l.TenantId == ctx.TenantId);
        if (ctx.ScopeLabel == "All") return q;
        var names = ctx.AllowedUsers.SelectMany(u => new[] { u.FullName, u.Username }).ToList();
        return q.Where(l => l.Staff != null && names.Contains(l.Staff));
    }

    private async Task<SiteVisit?> FindVisitAsync(ViewerScopeContext ctx, int id)
    {
        var v = await _context.SiteVisits.IgnoreQueryFilters().Include(x => x.Lead)
            .FirstOrDefaultAsync(x => x.Id == id && x.TenantId == ctx.TenantId);
        return v != null && ctx.AllowedUserIds.Contains(v.UserId) ? v : null;
    }

    private async Task<bool> SetDestinationAsync(ViewerScopeContext ctx, SiteVisit visit, string? destination,
        string? customAddress, decimal? customLat, decimal? customLng)
    {
        (visit.ProjectId, visit.PropertyId, visit.DestinationName, visit.DestinationLat, visit.DestinationLng)
            = (null, null, null, null, null);

        var parts = (destination ?? "").Split(':');
        int.TryParse(parts.ElementAtOrDefault(1), out var destId);
        if (parts[0] == "project")
        {
            var p = await _context.Projects.IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.Id == destId && x.TenantId == ctx.TenantId);
            if (p != null)
                (visit.ProjectId, visit.DestinationName, visit.DestinationLat, visit.DestinationLng)
                    = (p.Id, $"{p.Name}, {p.FullAddress}", p.Latitude, p.Longitude);
        }
        else if (parts[0] == "property")
        {
            var p = await _context.Properties.IgnoreQueryFilters().Include(x => x.Project)
                .FirstOrDefaultAsync(x => x.Id == destId && x.TenantId == ctx.TenantId);
            if (p != null)
                (visit.PropertyId, visit.ProjectId, visit.DestinationName, visit.DestinationLat, visit.DestinationLng)
                    = (p.Id, p.ProjectId, $"{p.UnitNumber}, {p.FullAddress ?? p.Project?.FullAddress}",
                       p.Latitude ?? p.Project?.Latitude, p.Longitude ?? p.Project?.Longitude);
        }
        else if (parts[0] == "custom")
            (visit.DestinationName, visit.DestinationLat, visit.DestinationLng) = (customAddress, customLat, customLng);

        if (visit.DestinationLat == null || visit.DestinationLng == null) return false;
        visit.DestinationName = Cut(visit.DestinationName ?? "Custom location", 500);
        return true;
    }

    private static void MarkLeadVisitCompleted(SiteVisit v)
    {
        if (v.Lead == null) return;
        v.Lead.SiteVisitCompleted = true;
        if (v.Lead.Status != LeadStatus.Converted && v.Lead.Status != LeadStatus.Closed)
            v.Lead.Status = LeadStatus.VisitCompleted;
        v.Lead.UpdatedAt = DateTime.UtcNow;
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, string? scheduledAtIst, int? assignedUserId, int? leadId,
        string? destination, string? visitorName, string? visitorPhone, string? feedbackNotes, string? status,
        [FromForm(Name = "Custom.FullAddress")] string? customAddress,
        [FromForm(Name = "Custom.Latitude")] decimal? customLat,
        [FromForm(Name = "Custom.Longitude")] decimal? customLng)
    {
        var ctx = await BuildViewerScopeAsync();
        if (ctx == null || !ctx.CanFilterEmployees) return Forbid();
        var v = await FindVisitAsync(ctx, id);
        if (v == null) return Back("Visit not found.");

        if (!DateTime.TryParse(scheduledAtIst, CultureInfo.InvariantCulture, DateTimeStyles.None, out var when))
            return Back("Please enter a valid visit date & time.");
        if (string.IsNullOrWhiteSpace(visitorName) || string.IsNullOrWhiteSpace(visitorPhone))
            return Back("Visitor name and phone are required.");
        // khali destination = purani location rahegi
        if (!string.IsNullOrEmpty(destination)
            && !await SetDestinationAsync(ctx, v, destination, customAddress, customLat, customLng))
            return Back("Selected location has no map pin.");

        if (leadId > 0 && leadId != v.LeadId)
        {
            var lead = await ScopedLeads(ctx).FirstOrDefaultAsync(l => l.Id == leadId);
            if (lead == null) return Back("Lead not found.");
            (v.Lead, v.LeadId) = (lead, lead.Id);
        }
        if (ctx.AllowedUserIds.Contains(assignedUserId ?? 0)) v.UserId = assignedUserId!.Value;
        v.ScheduledAtUtc = IstTime.IstToUtc(when);
        v.VisitorName = Cut(visitorName.Trim(), 200);
        v.VisitorPhone = Cut(visitorPhone.Trim(), 50);
        v.FeedbackNotes = string.IsNullOrWhiteSpace(feedbackNotes) ? null : Cut(feedbackNotes.Trim(), 1000);

        if (status is SiteVisitStatus.Scheduled or SiteVisitStatus.CheckedIn
            or SiteVisitStatus.Completed or SiteVisitStatus.Cancelled)
        {
            v.Status = status;
            if (status == SiteVisitStatus.Scheduled)
                (v.CheckInAtUtc, v.CheckOutAtUtc, v.ReachedDistanceM, v.ManualReason, v.LocationAddress)
                    = (null, null, null, null, null);
            if (status == SiteVisitStatus.CheckedIn) { v.CheckInAtUtc ??= DateTime.UtcNow; v.CheckOutAtUtc = null; }
            if (status == SiteVisitStatus.Completed) v.CheckOutAtUtc ??= DateTime.UtcNow;
        }
        if (v.Status == SiteVisitStatus.Completed) MarkLeadVisitCompleted(v);
        v.UpdatedAtUtc = DateTime.UtcNow;
        await _context.SaveChangesAsync();
        return Back("Site visit updated.", true);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var ctx = await BuildViewerScopeAsync();
        if (ctx == null || !ctx.CanFilterEmployees) return Forbid();
        var v = await FindVisitAsync(ctx, id);
        if (v == null) return Back("Visit not found.");
        _context.SiteVisits.Remove(v);
        await _context.SaveChangesAsync();
        return Back("Site visit deleted.", true);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(string? scheduledAtIst, int? assignedUserId, int? leadId,
        string? destination, string? visitorName, string? visitorPhone, string? feedbackNotes,
        [FromForm(Name = "Custom.FullAddress")] string? customAddress,
        [FromForm(Name = "Custom.Latitude")] decimal? customLat,
        [FromForm(Name = "Custom.Longitude")] decimal? customLng)
    {
        var ctx = await BuildViewerScopeAsync();
        if (ctx == null) return Forbid();
        if (!TryFutureUtc(scheduledAtIst, out var utc)) return Back("Please choose a future date & time.");

        var lead = leadId > 0 ? await ScopedLeads(ctx).FirstOrDefaultAsync(l => l.Id == leadId) : null;
        var visit = new SiteVisit
        {
            TenantId = ctx.TenantId,
            UserId = ctx.CanFilterEmployees && ctx.AllowedUserIds.Contains(assignedUserId ?? 0)
                ? assignedUserId!.Value : ctx.CurrentUser.Id,
            LeadId = lead?.Id,
            ScheduledAtUtc = utc,
            VisitorName = string.IsNullOrWhiteSpace(visitorName) ? lead?.FullName : visitorName.Trim(),
            VisitorPhone = string.IsNullOrWhiteSpace(visitorPhone) ? lead?.Phone : visitorPhone.Trim(),
            FeedbackNotes = feedbackNotes?.Trim()
        };
        if (visit.VisitorName == null || visit.VisitorPhone == null) return Back("Visitor name and phone are required.");

        if (!await SetDestinationAsync(ctx, visit, destination, customAddress, customLat, customLng))
            return Back("Location is required. Select a project/property with a saved map pin, or set a custom pin.");

        _context.SiteVisits.Add(visit);
        await _context.SaveChangesAsync();
        return Back("Site visit scheduled.", true);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Change(int id, string? scheduledAtIst, int? assignedUserId)
    {
        var ctx = await BuildViewerScopeAsync();
        if (ctx == null) return Forbid();
        var v = await FindVisitAsync(ctx, id);
        if (v == null || v.Status != SiteVisitStatus.Scheduled) return Back("This visit cannot be changed.");
        if (!string.IsNullOrWhiteSpace(scheduledAtIst))
        {
            if (!TryFutureUtc(scheduledAtIst, out var utc)) return Back("Please choose a future date & time.");
            v.ScheduledAtUtc = utc;
        }
        if (ctx.CanFilterEmployees && ctx.AllowedUserIds.Contains(assignedUserId ?? 0)) v.UserId = assignedUserId!.Value;
        v.UpdatedAtUtc = DateTime.UtcNow;
        await _context.SaveChangesAsync();
        return Back("Site visit changed.", true);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Cancel(int id, string? reason)
    {
        var ctx = await BuildViewerScopeAsync();
        if (ctx == null) return Forbid();
        var v = await FindVisitAsync(ctx, id);
        if (v == null || v.Status != SiteVisitStatus.Scheduled) return Back("This visit cannot be cancelled.");
        if (string.IsNullOrWhiteSpace(reason)) return Back("Reason is required.");

        v.Status = SiteVisitStatus.Cancelled;
        v.CancelReason = Cut(reason.Trim(), 300);
        v.UpdatedAtUtc = DateTime.UtcNow;
        await _context.SaveChangesAsync();
        return Back("Site visit cancelled.", true);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Reached(int id, decimal? latitude, decimal? longitude, decimal? accuracyMeters)
    {
        var ctx = await BuildViewerScopeAsync();
        if (ctx == null) return Forbid();
        var v = await FindVisitAsync(ctx, id);
        if (v == null || v.UserId != ctx.CurrentUser.Id) return Back("Only the assigned person can mark reached.");
        if (v.Status != SiteVisitStatus.Scheduled) return Back("Already updated.");
        if (latitude == null || longitude == null) return Back("Location is not available.");

        var gps = FormattableString.Invariant($"{latitude}, {longitude}");
        var place = await _locationResolver.ResolvePlaceNameAsync(latitude.Value, longitude.Value, gps);

        v.Status = SiteVisitStatus.CheckedIn;
        v.CheckInAtUtc = v.UpdatedAtUtc = DateTime.UtcNow;
        (v.Latitude, v.Longitude, v.AccuracyMeters) = (latitude, longitude, accuracyMeters);
        v.ReachedDistanceM = v.DestinationLat != null && v.DestinationLng != null
            ? (int)DistanceM((double)latitude, (double)longitude, (double)v.DestinationLat, (double)v.DestinationLng)
            : null;
        v.LocationAddress = Cut(string.IsNullOrWhiteSpace(place) ? gps : place, 350);

        await _context.SaveChangesAsync();
        return Back($"Reached at {IstTime.Format(v.CheckInAtUtc.Value)}.", true);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ManualReached(int id, string? reason)
    {
        var ctx = await BuildViewerScopeAsync();
        if (ctx == null || !ctx.CanFilterEmployees) return Forbid();
        var v = await FindVisitAsync(ctx, id);
        if (v == null || v.Status != SiteVisitStatus.Scheduled) return Back("This visit cannot be updated.");
        if (string.IsNullOrWhiteSpace(reason)) return Back("Reason is required.");

        v.Status = SiteVisitStatus.CheckedIn;
        v.CheckInAtUtc = v.UpdatedAtUtc = DateTime.UtcNow;
        v.ManualReason = Cut(reason.Trim(), 300);
        v.LocationAddress = "Manual: " + v.ManualReason;
        await _context.SaveChangesAsync();
        return Back("Marked reached manually.", true);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CompleteVisit(int id, string? feedbackNotes)
    {
        var ctx = await BuildViewerScopeAsync();
        if (ctx == null) return Forbid();
        var v = await FindVisitAsync(ctx, id);
        if (v == null || v.Status != SiteVisitStatus.CheckedIn) return Back("Mark reached first.");

        v.Status = SiteVisitStatus.Completed;
        v.CheckOutAtUtc = v.UpdatedAtUtc = DateTime.UtcNow;
        if (!string.IsNullOrWhiteSpace(feedbackNotes)) v.FeedbackNotes = feedbackNotes.Trim();
        MarkLeadVisitCompleted(v);
        await _context.SaveChangesAsync();
        return Back("Site visit marked completed.", true);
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
        var (parsedFromIst, parsedToIst) = NormalizeDateRange(fromDate, toDate, nowIst.Date.AddDays(-7), nowIst.Date.AddDays(30));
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
                Csv(v.DestinationName ?? v.Project?.Name ?? ""),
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