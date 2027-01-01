using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MultiverseCRM.Data;
using MultiverseCRM.Services;
using MultiverseCRM.Models;
using MultiverseCRM.ViewModels;
using MultiverseCRM.Middleware;
using System.Security.Claims;

namespace MultiverseCRM.Controllers;

[Authorize]
[RequireModule("Leads")]
public class LeadsController : Controller
{

    private readonly AppDbContext _context;
    private readonly ILeadImportExportService _importExport;
    private readonly IActivityLogger _activity;
    private readonly INotificationService _notifications;
    private readonly IPropertyMatchService _matchService;
    private readonly IPlanLimitService _limits;
    private readonly ITeamScopeService _teamScope;

    public LeadsController(
        AppDbContext context,
        ILeadImportExportService importExport,
        IActivityLogger activity,
        INotificationService notifications,
        IPropertyMatchService matchService,
        IPlanLimitService limits,
        ITeamScopeService teamScope)
    {
        _context = context;
        _importExport = importExport;
        _activity = activity;
        _notifications = notifications;
        _matchService = matchService;
        _limits = limits;
        _teamScope = teamScope;
    }

    private string CurrentUserName =>
        User.Identity?.Name ?? "system";

    private string CurrentUserDisplay =>
        User.FindFirst("FullName")?.Value ?? User.Identity?.Name ?? "System";

    private bool IsAdminUser =>
    User.FindFirst("IsSuperAdmin")?.Value == "true"
    || string.Equals(User.FindFirst(ClaimTypes.Role)?.Value, "Admin", StringComparison.OrdinalIgnoreCase)
    || string.Equals(User.FindFirst(ClaimTypes.Role)?.Value, "TenantAdmin", StringComparison.OrdinalIgnoreCase);

    private IQueryable<Lead> BuildFilteredQuery(
        string? status, string? search, string? sortBy, string? sortOrder,
        string? staff = null, DateTime? visitedFrom = null, DateTime? visitedTo = null, string? priority = null)
    {
        var query = _context.Leads.AsNoTracking().AsQueryable();

        // Search
        if (!string.IsNullOrWhiteSpace(search))
            query = query.Where(l =>
                l.FullName.Contains(search) ||
                l.Phone.Contains(search) ||
                (l.Email != null && l.Email.Contains(search)));

        // Status
        
        if (!string.IsNullOrWhiteSpace(status) && status != "All")
            query = query.Where(l => l.Status == status);

                    query = ApplyStaffAndVisitedFilters(query, staff, visitedFrom, visitedTo, priority);

        // Sort (match the exact strings Index uses)
        sortBy ??= "CreatedAt";
        sortOrder ??= "desc";
        var asc = sortOrder.Equals("asc", StringComparison.OrdinalIgnoreCase);

        query = sortBy switch
        {
            "CreatedAt"  => asc ? query.OrderBy(l => l.CreatedAt)  : query.OrderByDescending(l => l.CreatedAt),
            "UpdatedAt"  => asc ? query.OrderBy(l => l.UpdatedAt)  : query.OrderByDescending(l => l.UpdatedAt),
            "RemarkDate" => asc ? query.OrderBy(l => l.RemarkDate) : query.OrderByDescending(l => l.RemarkDate),
            "AreaSqft"   => asc ? query.OrderBy(l => l.AreaSqft)   : query.OrderByDescending(l => l.AreaSqft),
            _            => query.OrderByDescending(l => l.CreatedAt)
        };

        return query;
    }

    [RequirePermission("leads.view")]
    public async Task<IActionResult> Index(
    string? search, string? status,
    string sortBy = "CreatedAt", string sortOrder = "desc",
    int page = 1, int pageSize = 25,
    bool unassigned = false,
    string? staff = null, DateTime? visitedFrom = null, DateTime? visitedTo = null, string? priority = null)
{
    // Base query
    var query = _context.Leads.AsQueryable();

    // ═══ Team scope filter — Manager sirf apni team ka data ═══
    if (!IsAdminUser)
    {
        var visibleUsernames = await _teamScope.GetVisibleUsernamesAsync();
        query = query.Where(l =>
            (l.Staff != null && visibleUsernames.Contains(l.Staff))
            || (l.RemarkAssignedTo != null && visibleUsernames.Contains(l.RemarkAssignedTo))
            || (l.SecondaryStaff != null && visibleUsernames.Contains(l.SecondaryStaff)));
    }

    if (!string.IsNullOrWhiteSpace(search))
        query = query.Where(l =>
            l.FullName.Contains(search) ||
            l.Phone.Contains(search) ||
            (l.Email != null && l.Email.Contains(search)));

    if (!string.IsNullOrWhiteSpace(status) && status != "All")
        query = query.Where(l => l.Status == status);

       query = ApplyStaffAndVisitedFilters(query, staff, visitedFrom, visitedTo, priority);

    if (unassigned)
        query = query.Where(l => l.Staff == null || l.Staff == "");

        // Sorting
        query = sortBy switch
        {
            "CreatedAt" => sortOrder == "asc"
                ? query.OrderBy(l => l.CreatedAt) : query.OrderByDescending(l => l.CreatedAt),
            "UpdatedAt" => sortOrder == "asc"
                ? query.OrderBy(l => l.UpdatedAt) : query.OrderByDescending(l => l.UpdatedAt),
            "RemarkDate" => sortOrder == "asc"
                ? query.OrderBy(l => l.RemarkDate) : query.OrderByDescending(l => l.RemarkDate),
            "AreaSqft" => sortOrder == "asc"
                ? query.OrderBy(l => l.AreaSqft) : query.OrderByDescending(l => l.AreaSqft),
            _ => query.OrderByDescending(l => l.CreatedAt)
        };

        // Get all distinct tags for Tom Select suggestions
        var allTags = await _context.Leads
            .Where(l => !string.IsNullOrEmpty(l.Tags))
            .Select(l => l.Tags!)
            .ToListAsync();

        var tagSet = new HashSet<string>();
        foreach (var t in allTags)
            foreach (var tag in t.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                tagSet.Add(tag);

        pageSize = new[] { 10, 25, 50, 100 }.Contains(pageSize) ? pageSize : 25;
        var filteredCount = await query.CountAsync();
        var totalPages = Math.Max(1, (int)Math.Ceiling(filteredCount / (double)pageSize));
        page = Math.Clamp(page, 1, totalPages);

        var statusCounts = await _context.Leads.GroupBy(l => l.Status)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count);

       var pagedLeads = await query
            .Include(l => l.PropertiesBooked)
            .Include(l => l.CampaignEntity)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        foreach (var l in pagedLeads)
        {
            foreach (var p in l.PropertiesBooked)
            {
                p.Project = null;
                p.Images = new List<PropertyImage>();
            }
            l.ProjectEntity = null;
            l.CampaignEntity = null;
        }   

       var vm = new LeadListViewModel
        {
            ActiveStatus = status ?? "All",
            SearchTerm = search,
            SortBy = sortBy,
            SortOrder = sortOrder,
            AllTags = tagSet.OrderBy(x => x).ToList(),
            StatusCounts = statusCounts,
            TotalCount = statusCounts.Values.Sum(),
          FilteredCount = filteredCount,
            Page = page,
            PageSize = pageSize,
            Leads = pagedLeads
        };

        var projectOptions = await _context.Projects.AsNoTracking()
            .Where(p => p.IsActive)
            .OrderBy(p => p.Name)
            .Select(p => new ProjectOption { Id = p.Id, Name = p.Name })
            .ToListAsync();

        vm.AvailableProjects = projectOptions;
        var propertyOptions = await _context.Properties.AsNoTracking()
            .Where(p => p.IsActive)
            .OrderBy(p => p.UnitNumber)
            .Select(p => new ProjectOption
            {
                Id = p.Id,
                Name = p.Title != null ? $"{p.UnitNumber} — {p.Title}" : p.UnitNumber
            })
            .ToListAsync();

        vm.AvailableProperties = propertyOptions;

        // Load staff options directly from Users table
        ViewBag.StaffOptions = await _context.Users
            .AsNoTracking()
            .Where(u => !string.IsNullOrWhiteSpace(u.FullName))
            .Select(u => u.FullName)
            .Distinct()
            .OrderBy(name => name)
            .ToListAsync();
        
        ViewBag.Unassigned = unassigned;
        ViewBag.Staff = staff;
        ViewBag.Priority = priority;
        ViewBag.VisitedFrom = visitedFrom?.ToString("yyyy-MM-dd");
        ViewBag.VisitedTo = visitedTo?.ToString("yyyy-MM-dd");

        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequirePermission("leads.create")]
    public async Task<IActionResult> Create(Lead lead)
    {
        var limit = await _limits.CheckLeadsAsync();
        if (limit.Reached)
        {
            TempData["LimitReached"] = limit.Message;
            return RedirectToAction(nameof(Index));
        }

        lead.Id = 0;
        lead.Phone = CleanPhone(lead.Phone);
        lead.AltPhone = string.IsNullOrWhiteSpace(lead.AltPhone) ? null : CleanPhone(lead.AltPhone);

        if (!string.IsNullOrWhiteSpace(lead.ProjectIds))
        {
            var pIds = lead.ProjectIds.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(s => int.TryParse(s, out var n) ? n : (int?)null)
                .Where(n => n.HasValue).Select(n => n!.Value).Distinct().ToList();

            if (pIds.Count > 0)
            {
                var pNames = await _context.Projects.AsNoTracking()
                    .Where(p => pIds.Contains(p.Id))
                    .Select(p => p.Name)
                    .ToListAsync();
                if (pNames.Count > 0 && string.IsNullOrWhiteSpace(lead.Project))
                    lead.Project = string.Join(", ", pNames);
                if (!lead.ProjectId.HasValue)
                    lead.ProjectId = pIds.First();
            }
        }

        if (!string.IsNullOrWhiteSpace(lead.PropertyIds))
        {
            var propIds = lead.PropertyIds.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(s => int.TryParse(s, out var n) ? n : (int?)null)
                .Where(n => n.HasValue).Select(n => n!.Value).Distinct().ToList();

            if (propIds.Count > 0)
            {
                var propNames = await _context.Properties.AsNoTracking()
                    .Where(p => propIds.Contains(p.Id))
                    .Select(p => p.Title != null ? $"{p.UnitNumber} — {p.Title}" : p.UnitNumber)
                    .ToListAsync();
                lead.Properties = string.Join(", ", propNames);
            }
        }

        // Handle project — if ProjectId set, sync Project name from entity
        if (lead.ProjectId.HasValue)
        {
            var project = await _context.Projects.AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == lead.ProjectId.Value);
            if (project != null)
                lead.Project = project.Name;
        }
     var selectedProjectIds = Request.Form["SelectedProjectIds"]
            .Select(x => int.TryParse(x, out var id) ? id : (int?)null)
            .Where(id => id.HasValue).Select(id => id!.Value).Distinct().ToList();

        if (selectedProjectIds.Count > 0)
        {
            lead.ProjectId ??= selectedProjectIds.First();
            var projNames = await _context.Projects.AsNoTracking()
                .Where(p => selectedProjectIds.Contains(p.Id))
                .Select(p => p.Name)
                .ToListAsync();
            if (projNames.Count > 0)
                lead.Project = string.Join(", ", projNames);
        }

        var selectedPropertyIds = Request.Form["SelectedPropertyIds"]
            .Select(x => int.TryParse(x, out var id) ? id : (int?)null)
            .Where(id => id.HasValue).Select(id => id!.Value).Distinct().ToList();

        if (selectedPropertyIds.Count > 0)
        {
            var props = await _context.Properties
                .Where(p => selectedPropertyIds.Contains(p.Id))
                .ToListAsync();
            foreach (var prop in props)
                lead.PropertiesBooked.Add(prop);
        }

        if (lead.Phone.Length != 10)
            ModelState.AddModelError(nameof(lead.Phone), "Enter a valid 10-digit phone number.");
        else if (await _context.Leads.AnyAsync(l => l.Phone == lead.Phone))
            ModelState.AddModelError(nameof(lead.Phone), "A lead with this phone already exists.");

       if (!lead.RemarkDate.HasValue)
            lead.RemarkDate = NowIst();


        if (ModelState.IsValid)
        {
            lead.CreatedAt = DateTime.UtcNow;
            lead.UpdatedAt = DateTime.UtcNow;
            _context.Leads.Add(lead);
            _context.FollowUps.Add(new FollowUp
            {
                Lead = lead,
                DueDate = lead.RemarkDate.Value.Date,
                Remark = lead.LatestRemark,
                AssignedTo = lead.RemarkAssignedTo ?? lead.Staff,
                Status = FollowUpStatus.Pending,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = CurrentUserDisplay
            });

            await _context.SaveChangesAsync();

            if (string.Equals(lead.Status?.Trim(), LeadStatus.Converted, StringComparison.OrdinalIgnoreCase))
            {
                lead.Status = LeadStatus.Converted;
                lead.RemarkDate = null;

                var createdFollowUps = await _context.FollowUps
                    .Where(f => f.LeadId == lead.Id && f.Status != FollowUpStatus.Done)
                    .ToListAsync();

                foreach (var fu in createdFollowUps)
                {
                    fu.Status = FollowUpStatus.Done;
                    fu.CompletedAt = DateTime.UtcNow;
                    fu.UpdatedAt = DateTime.UtcNow;
                }

                if (createdFollowUps.Count > 0)
                    await _context.SaveChangesAsync();
            }

            await _activity.LogAsync(
                entity: "Lead", action: "Created", title: lead.FullName,
                detail: $"Phone: {lead.Phone} · Status: {lead.Status ?? "-"}",
                url: Url.Action("Index", "Leads"), entityId: lead.Id);

            // Notifications (as-is)
            try
            {
                await _notifications.PushAsync(new Notification
                {
                    UserName = null,
                    Category = NotificationCategory.Lead,
                    Type = NotificationType.Created,
                    Title = $"New lead: {lead.FullName}",
                    Message = $"{lead.Phone} · {lead.Status ?? "New"}",
                    Url = Url.Action("Index", "Leads", new { search = lead.Phone }),
                    EntityId = lead.Id,
                    EntityType = "Lead",
                    ActorName = CurrentUserDisplay
                });

                if (!string.IsNullOrWhiteSpace(lead.Staff))
                {
                    await _notifications.PushAsync(new Notification
                    {
                        UserName = lead.Staff,
                        Category = NotificationCategory.Lead,
                        Type = NotificationType.Assigned,
                        Title = $"Lead assigned: {lead.FullName}",
                        Message = $"{lead.Phone} · {lead.Status ?? "New"}",
                        Url = Url.Action("Index", "Leads", new { search = lead.Phone }),
                        EntityId = lead.Id,
                        EntityType = "Lead",
                        ActorName = CurrentUserDisplay,
                        Priority = 1
                    });
                }
            }
            catch { }

            // matching properties
            try
            {
                var matches = await _matchService.MatchLeadToPropertiesAsync(lead.Id, 5);
                TempData["LeadId"] = lead.Id;
                TempData["MatchCount"] = matches.Count;
                TempData["StrongMatches"] = matches.Count(m => m.Score >= 80);
            }
            catch { /* never break the flow */ }

            TempData["Success"] = "Lead created successfully!";
        }
        else
        {
            TempData["Error"] = ModelState.Values.SelectMany(v => v.Errors)
                                    .Select(e => e.ErrorMessage)
                                    .FirstOrDefault(m => !string.IsNullOrEmpty(m))
                                ?? "Please fill all required fields correctly.";
        }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequirePermission("leads.create")]
    public async Task<IActionResult> Edit(Lead lead)
    {
        if (ModelState.IsValid)
        {
            var existing = await _context.Leads.FindAsync(lead.Id);
            if (existing == null)
            {
                TempData["Error"] = "Lead not found.";
                return RedirectToAction(nameof(Index));
            }
            var phone = CleanPhone(lead.Phone);
            if (phone != CleanPhone(existing.Phone))      // only validate when the phone was actually changed
            {
                if (phone.Length != 10)
                {
                    TempData["Error"] = "Enter a valid 10-digit phone number.";
                    return RedirectToAction(nameof(Index));
                }
                if (await _context.Leads.AnyAsync(l => l.Phone == phone && l.Id != lead.Id))
                {
                    TempData["Error"] = "Another lead already uses this phone number.";
                    return RedirectToAction(nameof(Index));
                }
            }

            var previousStatus = existing.Status;
            var previousStaff  = existing.Staff;

            existing.FullName = lead.FullName;
            existing.Phone = phone;
            existing.AltPhone = string.IsNullOrWhiteSpace(lead.AltPhone) ? null : CleanPhone(lead.AltPhone);
            existing.Email = lead.Email;
            existing.Priority = lead.Priority;
            existing.Status = lead.Status;
            existing.Source = lead.Source;
            existing.PrimarySource = lead.PrimarySource;
            existing.Staff = lead.Staff;
            existing.SecondaryStaff = lead.SecondaryStaff;
            existing.ChannelPartner = lead.ChannelPartner;
            existing.LatestRemark = lead.LatestRemark;
            existing.RemarkAssignedTo = lead.RemarkAssignedTo;
            existing.RemarkDate = lead.RemarkDate;
            existing.Tags = lead.Tags;
            existing.AdditionalRequirements = lead.AdditionalRequirements;
            existing.Project = lead.Project;
            existing.ProjectIds = lead.ProjectIds;
            existing.PropertyIds = lead.PropertyIds;
            existing.Properties = lead.Properties;
            existing.BHK = lead.BHK;
            existing.Location = lead.Location;
            existing.City = lead.City;
            existing.Price = lead.Price;
            existing.MinPrice = lead.MinPrice;
            existing.MaxPrice = lead.MaxPrice;
            existing.MinArea = lead.MinArea;
            existing.MaxArea = lead.MaxArea;
            existing.AreaSqft = lead.AreaSqft;
            existing.AreaUnit = lead.AreaUnit;
            existing.Furnished = lead.Furnished;
            existing.BirthDate = lead.BirthDate;
            existing.LookingFor = lead.LookingFor;
            existing.CustomerType = lead.CustomerType;
            existing.CustomerCategory = lead.CustomerCategory;
            existing.UpdatedAt = DateTime.UtcNow;

            if (lead.ProjectId.HasValue)
            {
                var project = await _context.Projects.AsNoTracking()
                    .FirstOrDefaultAsync(p => p.Id == lead.ProjectId.Value);
                existing.ProjectId = lead.ProjectId;
                existing.Project = project?.Name ?? lead.Project;
            }
            else
            {
                existing.ProjectId = null;
                existing.Project = lead.Project;
            }
            var selectedProjectIds = Request.Form["SelectedProjectIds"]
                .Select(x => int.TryParse(x, out var id) ? id : (int?)null)
                .Where(id => id.HasValue).Select(id => id!.Value).Distinct().ToList();

            if (selectedProjectIds.Count > 0)
            {
                existing.ProjectId = selectedProjectIds.First();
                var projNames = await _context.Projects.AsNoTracking()
                    .Where(p => selectedProjectIds.Contains(p.Id))
                    .Select(p => p.Name)
                    .ToListAsync();
                existing.Project = string.Join(", ", projNames);
            }

            var selectedPropertyIds = Request.Form["SelectedPropertyIds"]
                .Select(x => int.TryParse(x, out var id) ? id : (int?)null)
                .Where(id => id.HasValue).Select(id => id!.Value).Distinct().ToList();

            if (selectedPropertyIds.Count > 0)
            {
                await _context.Entry(existing).Collection(l => l.PropertiesBooked).LoadAsync();
                existing.PropertiesBooked.Clear();
                var props = await _context.Properties
                    .Where(p => selectedPropertyIds.Contains(p.Id))
                    .ToListAsync();
                foreach (var prop in props)
                    existing.PropertiesBooked.Add(prop);
            }

            // Sync Lead RemarkDate with FollowUps table
            var isConverted = string.Equals(existing.Status?.Trim(), LeadStatus.Converted, StringComparison.OrdinalIgnoreCase);

            if (isConverted)
            {
                existing.Status = LeadStatus.Converted;
                existing.RemarkDate = null;

                var openFollowUps = await _context.FollowUps
                    .Where(f => f.LeadId == existing.Id &&
                                f.Status != FollowUpStatus.Done)
                    .ToListAsync();

                foreach (var followUp in openFollowUps)
                {
                    followUp.Status = FollowUpStatus.Done;
                    followUp.CompletedAt = DateTime.UtcNow;
                    followUp.UpdatedAt = DateTime.UtcNow;
                }
            }
            else if (existing.RemarkDate.HasValue)
            {
                var pendingFollowUps = await _context.FollowUps
                    .Where(f => f.LeadId == existing.Id &&
                                f.Status != FollowUpStatus.Done)
                    .ToListAsync();

                if (pendingFollowUps.Any())
                {
                    // Update existing pending follow-ups
                    foreach (var followUp in pendingFollowUps)
                    {
                        followUp.DueDate = existing.RemarkDate.Value.Date;
                        followUp.Remark = existing.LatestRemark;
                        followUp.AssignedTo =
                            existing.RemarkAssignedTo ?? existing.Staff;
                        followUp.UpdatedAt = DateTime.UtcNow;
                    }
                }
                else
                {
                    // Create a new follow-up if no pending record exists
                    _context.FollowUps.Add(new FollowUp
                    {
                        LeadId = existing.Id,
                        DueDate = existing.RemarkDate.Value.Date,
                        Remark = existing.LatestRemark,
                        AssignedTo = existing.RemarkAssignedTo ?? existing.Staff,
                        Status = FollowUpStatus.Pending,
                        CreatedAt = DateTime.UtcNow,
                        CreatedBy = CurrentUserDisplay
                    });
                }
            }

            await _context.SaveChangesAsync();

            await _activity.LogAsync(
                entity: "Lead",
                action: "Updated",
                title: existing.FullName,
                detail: $"Status: {existing.Status ?? "-"}",
                url: Url.Action("Index", "Leads"),
                entityId: existing.Id);

            // ── Notifications: reassignment + status change ─────
            try
            {
                var staffChanged = !string.Equals(previousStaff, existing.Staff, StringComparison.Ordinal);

                if (staffChanged && !string.IsNullOrWhiteSpace(existing.Staff))
                {
                    await _notifications.PushAsync(new Notification
                    {
                        UserName = existing.Staff,
                        Category = NotificationCategory.Lead,
                        Type = NotificationType.Assigned,
                        Title = $"Lead assigned: {existing.FullName}",
                        Message = $"Status: {existing.Status ?? "-"} · Phone: {existing.Phone}",
                        Url = Url.Action("Index", "Leads", new { search = existing.Phone }),
                        EntityId = existing.Id,
                        EntityType = "Lead",
                        ActorName = CurrentUserDisplay,
                        Priority = 1
                    });
                }

                var statusChanged = !string.Equals(previousStatus, existing.Status, StringComparison.Ordinal);
                if (statusChanged)
                {
                    await _notifications.PushAsync(new Notification
                    {
                        UserName = null,
                        Category = NotificationCategory.Lead,
                        Type = NotificationType.Updated,
                        Title = $"Status updated: {existing.FullName}",
                        Message = $"{previousStatus ?? "-"} → {existing.Status ?? "-"}",
                        Url = Url.Action("Index", "Leads", new { search = existing.Phone }),
                        EntityId = existing.Id,
                        EntityType = "Lead",
                        ActorName = CurrentUserDisplay
                    });
                }
            }
            catch { /* never block the main flow */ }

            TempData["Success"] = "Lead updated successfully!";
        }
        else
        {
            TempData["Error"] = "Please fill all required fields correctly.";
        }
        return RedirectToAction(nameof(Index));
    }

//         [HttpPost]
//         [ValidateAntiForgeryToken]
//         [RequirePermission("leads.delete")]
//         public async Task<IActionResult> Delete(int id)
//         {
//             try
//             {
//                 var lead = await _context.Leads.FindAsync(id);

//                 if (lead == null)
//                 {
//             if (Request.Headers["X-Requested-With"] == "XMLHttpRequest")
//                 return NotFound(new { success = false, message = "Lead not found." });

//             TempData["Error"] = "Lead not found.";
//             return RedirectToAction(nameof(Index));
//         }

//         _context.Leads.Remove(lead);
//         await _context.SaveChangesAsync();

//         if (Request.Headers["X-Requested-With"] == "XMLHttpRequest")
//         {
//             return Json(new
//             {
//                 success = true,
//                 message = "Lead deleted successfully!"
//             });
//         }

//         TempData["Success"] = "Lead deleted successfully!";
//         return RedirectToAction(nameof(Index));
//     }
//     catch (Exception ex)
//     {
//         // Log the exception using your existing logger.

//         if (Request.Headers["X-Requested-With"] == "XMLHttpRequest")
//         {
//             return StatusCode(500, new
//             {
//                 success = false,
//                 message = "Something went wrong."
//             });
//         }

//         TempData["Error"] = "Unable to delete lead.";
//         return RedirectToAction(nameof(Index));
//     }
// }

    // AJAX endpoint to create a new tag globally
    [HttpPost]
    public IActionResult AddTag([FromBody] string tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return Json(new { success = false });
        // Tags are stored per-lead; this endpoint just confirms tag acceptance.
        // Frontend adds it to the select for the current lead.
        return Json(new { success = true, tag = tag.Trim() });
    }

    private static string CleanPhone(string? p)
    {
        var d = new string((p ?? "").Where(char.IsDigit).ToArray());
        return d.Length > 10 ? d[^10..] : d;
    }

    public record UpdateTagsRequest(int Id, string? Tags);

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateTags([FromBody] UpdateTagsRequest req)
    {
        if (req == null) return BadRequest();

        var lead = await _context.Leads.FindAsync(req.Id);
        if (lead == null) return NotFound();

        lead.Tags = req.Tags;
        lead.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        await _activity.LogAsync(
            entity: "Lead",
            action: "TagUpdated",
            title: lead.FullName,
            detail: $"Tags: {lead.Tags ?? "(none)"}",
            entityId: lead.Id);

        try
        {
            await _notifications.PushAsync(new Notification
            {
                UserName = null,
                Category = NotificationCategory.Lead,
                Type = NotificationType.Updated,
                Title = $"Tags updated: {lead.FullName}",
                Message = lead.Tags ?? "(cleared)",
                Url = Url.Action("Index", "Leads", new { search = lead.Phone }),
                EntityId = lead.Id,
                EntityType = "Lead",
                ActorName = CurrentUserDisplay
            });
        }
        catch { }

        return Json(new { success = true });
    }

    // [HttpPost]
    // [ValidateAntiForgeryToken]
    // [RequirePermission("leads.delete")]
    // public async Task<IActionResult> DeleteMany(string ids)
    // {
    //     bool isAjax = Request.Headers["X-Requested-With"] == "XMLHttpRequest";

    //     try
    //     {
    //         if (string.IsNullOrWhiteSpace(ids))
    //         {
    //             if (isAjax)
    //                 return BadRequest(new
    //                 {
    //                     success = false,
    //                     message = "No leads selected."
    //                 });

    //             TempData["Error"] = "No leads selected.";
    //             return RedirectToAction(nameof(Index));
    //         }

    //         var idList = ids
    //             .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
    //             .Select(s => int.TryParse(s, out var n) ? n : (int?)null)
    //             .Where(n => n.HasValue)
    //             .Select(n => n!.Value)
    //             .Distinct()
    //             .ToList();

    //         if (idList.Count == 0)
    //         {
    //             if (isAjax)
    //                 return BadRequest(new
    //                 {
    //                     success = false,
    //                     message = "Invalid lead selection."
    //                 });

    //             TempData["Error"] = "No valid leads selected.";
    //             return RedirectToAction(nameof(Index));
    //         }

    //         var leads = await _context.Leads
    //             .Where(l => idList.Contains(l.Id))
    //             .ToListAsync();

    //         if (leads.Count == 0)
    //         {
    //             if (isAjax)
    //                 return NotFound(new
    //                 {
    //                     success = false,
    //                     message = "Selected leads were not found."
    //                 });

    //             TempData["Error"] = "Selected leads not found.";
    //             return RedirectToAction(nameof(Index));
    //         }

    //         _context.Leads.RemoveRange(leads);
    //         await _context.SaveChangesAsync();

    //         // Activity log
    //         await _activity.LogAsync(
    //             entity: "Lead",
    //             action: "BulkDeleted",
    //             title: $"{leads.Count} lead(s) deleted",
    //             detail: leads.Count <= 3
    //                 ? string.Join(", ", leads.Select(l => l.FullName))
    //                 : $"{leads[0].FullName} and {leads.Count - 1} more"
    //         );

    //         // Notification
    //         try
    //         {
    //             await _notifications.PushAsync(new Notification
    //             {
    //                 UserName = null,
    //                 Category = NotificationCategory.Lead,
    //                 Type = NotificationType.Deleted,
    //                 Title = $"{leads.Count} lead(s) deleted",
    //                 Message = leads.Count <= 3
    //                     ? string.Join(", ", leads.Select(l => l.FullName))
    //                     : $"{leads[0].FullName} and {leads.Count - 1} more",
    //                 Url = Url.Action("Index", "Leads"),
    //                 EntityType = "Lead",
    //                 ActorName = CurrentUserDisplay
    //             });
    //         }
    //         catch
    //         {
    //             // Notification failure should not affect deletion.
    //         }

    //         string successMessage = $"{leads.Count} lead(s) deleted successfully.";

    //         if (isAjax)
    //         {
    //             return Json(new
    //             {
    //                 success = true,
    //                 message = successMessage
    //             });
    //         }

    //         TempData["Success"] = successMessage;
    //         return RedirectToAction(nameof(Index));
    //     }
    //     catch (Exception ex)
    //     {
    //         // Add ILogger logging here if available.

    //         if (isAjax)
    //         {
    //             return StatusCode(500, new
    //             {
    //                 success = false,
    //                 message = "Something went wrong."
    //             });
    //         }

    //         TempData["Error"] = "Unable to delete selected leads.";
    //         return RedirectToAction(nameof(Index));
    //     }
    // }


    private async Task DeleteLeadsWithCallLogsAsync(List<Lead> leads)
    {
        var leadIds = leads.Select(l => l.Id).ToList();

        await using var tx = await _context.Database.BeginTransactionAsync();

        var callLogs = await _context.CallLogs
            .Where(c => leadIds.Contains(c.LeadId))
            .ToListAsync();

        if (callLogs.Count > 0)
            _context.CallLogs.RemoveRange(callLogs);

        _context.Leads.RemoveRange(leads);

        await _context.SaveChangesAsync();
        await tx.CommitAsync();
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequirePermission("leads.delete")]
    public async Task<IActionResult> Delete(int id)
    {
        bool isAjax = Request.Headers["X-Requested-With"] == "XMLHttpRequest";

        try
        {
            var lead = await _context.Leads.FindAsync(id);

            if (lead == null)
            {
                if (isAjax)
                    return NotFound(new { success = false, message = "Lead not found." });

                TempData["Error"] = "Lead not found.";
                return RedirectToAction(nameof(Index));
            }

            await DeleteLeadsWithCallLogsAsync(new List<Lead> { lead });

            if (isAjax)
            {
                return Json(new
                {
                    success = true,
                    message = "Lead deleted successfully!"
                });
            }

            TempData["Success"] = "Lead deleted successfully!";
            return RedirectToAction(nameof(Index));
        }
        catch (DbUpdateException)
        {
            if (isAjax)
            {
                return Conflict(new
                {
                    success = false,
                    message = "Cannot delete lead because related records still reference it."
                });
            }

            TempData["Error"] = "Cannot delete lead because related records still reference it.";
            return RedirectToAction(nameof(Index));
        }
        catch (Exception)
        {
            if (isAjax)
            {
                return StatusCode(500, new
                {
                    success = false,
                    message = "Something went wrong."
                });
            }

            TempData["Error"] = "Unable to delete lead.";
            return RedirectToAction(nameof(Index));
        }
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequirePermission("leads.delete")]
    public async Task<IActionResult> DeleteMany(string ids)
    {
        bool isAjax = Request.Headers["X-Requested-With"] == "XMLHttpRequest";

        try
        {
            if (string.IsNullOrWhiteSpace(ids))
            {
                if (isAjax)
                    return BadRequest(new
                    {
                        success = false,
                        message = "No leads selected."
                    });

                TempData["Error"] = "No leads selected.";
                return RedirectToAction(nameof(Index));
            }

            var idList = ids
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(s => int.TryParse(s, out var n) ? n : (int?)null)
                .Where(n => n.HasValue)
                .Select(n => n!.Value)
                .Distinct()
                .ToList();

            if (idList.Count == 0)
            {
                if (isAjax)
                    return BadRequest(new
                    {
                        success = false,
                        message = "Invalid lead selection."
                    });

                TempData["Error"] = "No valid leads selected.";
                return RedirectToAction(nameof(Index));
            }

            var leads = await _context.Leads
                .Where(l => idList.Contains(l.Id))
                .ToListAsync();

            if (leads.Count == 0)
            {
                if (isAjax)
                    return NotFound(new
                    {
                        success = false,
                        message = "Selected leads were not found."
                    });

                TempData["Error"] = "Selected leads not found.";
                return RedirectToAction(nameof(Index));
            }

            await DeleteLeadsWithCallLogsAsync(leads);

            // Activity log
            await _activity.LogAsync(
                entity: "Lead",
                action: "BulkDeleted",
                title: $"{leads.Count} lead(s) deleted",
                detail: leads.Count <= 3
                    ? string.Join(", ", leads.Select(l => l.FullName))
                    : $"{leads[0].FullName} and {leads.Count - 1} more"
            );

            // Notification
            try
            {
                await _notifications.PushAsync(new Notification
                {
                    UserName = null,
                    Category = NotificationCategory.Lead,
                    Type = NotificationType.Deleted,
                    Title = $"{leads.Count} lead(s) deleted",
                    Message = leads.Count <= 3
                        ? string.Join(", ", leads.Select(l => l.FullName))
                        : $"{leads[0].FullName} and {leads.Count - 1} more",
                    Url = Url.Action("Index", "Leads"),
                    EntityType = "Lead",
                    ActorName = CurrentUserDisplay
                });
            }
            catch
            {
                // Notification failure should not affect deletion.
            }

            string successMessage = $"{leads.Count} lead(s) deleted successfully.";

            if (isAjax)
            {
                return Json(new
                {
                    success = true,
                    message = successMessage
                });
            }

            TempData["Success"] = successMessage;
            return RedirectToAction(nameof(Index));
        }
        catch (DbUpdateException)
        {
            if (isAjax)
            {
                return Conflict(new
                {
                    success = false,
                    message = "Cannot delete selected leads because related records still reference them."
                });
            }

            TempData["Error"] = "Cannot delete selected leads because related records still reference them.";
            return RedirectToAction(nameof(Index));
        }
        catch (Exception)
        {
            if (isAjax)
            {
                return StatusCode(500, new
                {
                    success = false,
                    message = "Something went wrong."
                });
            }

            TempData["Error"] = "Unable to delete selected leads.";
            return RedirectToAction(nameof(Index));
        }
    }

    [HttpGet]
    [RequirePermission("leads.view")]
    public async Task<IActionResult> Export(string? status, string? search, string? sortBy, string? sortOrder,
        string? staff = null, DateTime? visitedFrom = null, DateTime? visitedTo = null, string? priority = null)
    {
        var leads = await BuildFilteredQuery(status, search, sortBy, sortOrder, staff, visitedFrom, visitedTo, priority).ToListAsync();
        var bytes = _importExport.Export(leads);
        var fileName = $"leads_{DateTime.UtcNow:yyyyMMdd_HHmmss}.xlsx";
        return File(bytes,
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            fileName);
    }

    [HttpPost]
    [RequestSizeLimit(20_000_000)] // 20 MB
    [ValidateAntiForgeryToken]
    [RequirePermission("leads.create")]
    public async Task<IActionResult> Import(IFormFile file)
    {
        if (file == null || file.Length == 0)
            return BadRequest("No file uploaded.");

            var limit = await _limits.CheckLeadsAsync();
            if (limit.Reached)
            {
                TempData["LimitReached"] = limit.Message;
                return RedirectToAction(nameof(Index));
            }
            var remaining = limit.Max - limit.Current;
            var limitHit = false;

        using var stream = file.OpenReadStream();
        var parsed = await _importExport.ParseAsync(stream, file.FileName);

        if (parsed.FileErrors.Any())
            return BadRequest(string.Join(" | ", parsed.FileErrors));

        // Insert valid rows; skip duplicates by Phone (existing in DB OR seen earlier in this file)
        var phones = parsed.Rows.Select(r => r.Lead.Phone).Where(p => !string.IsNullOrEmpty(p)).Distinct().ToList();
        var existingPhones = await _context.Leads
            .Where(l => phones.Contains(l.Phone))
            .Select(l => l.Phone)
            .ToListAsync();
        var seen = new HashSet<string>(existingPhones);

        var vm = new LeadImportResultViewModel { TotalRows = parsed.Rows.Count };

        foreach (var row in parsed.Rows)
        {
            var res = new ImportRowResult
            {
                RowNumber = row.RowNumber,
                FullName  = row.Lead.FullName,
                Phone     = row.Lead.Phone
            };

            if (!row.IsValid)
            {
                res.Status  = "Error";
                res.Message = string.Join("; ", row.Errors);
                vm.ErrorCount++;
            }
            else if (vm.InsertedCount >= remaining)
            {
                res.Status  = "Skipped (plan limit)";
                res.Message = "Plan limit reached.";
                vm.SkippedCount++;
                limitHit = true;
            }
            else if (seen.Contains(row.Lead.Phone))
            {
                res.Status  = "Skipped (duplicate)";
                res.Message = "Phone already exists.";
                vm.SkippedCount++;
            }
            else
            {
                var importedLead = row.Lead;
                if (!importedLead.RemarkDate.HasValue)
                   importedLead.RemarkDate = NowIst().AddDays(2);

                _context.Leads.Add(importedLead);
                _context.FollowUps.Add(new FollowUp
                {
                    Lead = importedLead,
                    DueDate = importedLead.RemarkDate.Value.Date,
                    Remark = importedLead.LatestRemark,
                    AssignedTo = importedLead.RemarkAssignedTo ?? importedLead.Staff,
                    Status = FollowUpStatus.Pending,
                    CreatedAt = DateTime.UtcNow,
                    CreatedBy = CurrentUserDisplay
                });

                seen.Add(importedLead.Phone);
                res.Status = "Inserted";
                res.Message = "OK";
                vm.InsertedCount++;
            }
            vm.Rows.Add(res);
        }

        await _context.SaveChangesAsync();
        if (limitHit)
        TempData["LimitReached"] = $"Leads limit reached ({limit.Max}/{limit.Max}). Some rows were skipped.";

        if (vm.InsertedCount > 0)
        {
            await _activity.LogAsync(
                entity: "Lead",
                action: "Imported",
                title: $"{vm.InsertedCount} lead(s) imported",
                detail: $"{vm.SkippedCount} skipped · {vm.ErrorCount} errors",
                url: Url.Action("Index", "Leads"));

            try
            {
                await _notifications.PushAsync(new Notification
                {
                    UserName = null,
                    Category = NotificationCategory.Lead,
                    Type = NotificationType.Imported,
                    Title = $"{vm.InsertedCount} lead(s) imported",
                    Message = $"{vm.SkippedCount} skipped · {vm.ErrorCount} errors",
                    Url = Url.Action("Index", "Leads"),
                    EntityType = "Lead",
                    ActorName = CurrentUserDisplay
                });
            }
            catch { }
        }

        return Json(vm);
    }

    [HttpGet]
    public async Task<IActionResult> MatchesPanel(int leadId, CancellationToken ct)
    {
        var vm = await _matchService.GetLeadMatchesPanelAsync(leadId, ct);
        return PartialView("_MatchingPropertiesPanel", vm);
    }

    [HttpGet]
    public IActionResult DownloadSample()
    {
        var bytes = _importExport.Export(new List<Lead>());
        return File(bytes,
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            "leads_import_sample.xlsx");
    }

      private static TimeZoneInfo GetIstTz()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById("India Standard Time"); }
        catch
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata"); }
            catch { return TimeZoneInfo.Utc; }
        }
    }

        private static IQueryable<Lead> ApplyStaffAndVisitedFilters(
        IQueryable<Lead> query, string? staff, DateTime? visitedFrom, DateTime? visitedTo, string? priority)
    {
        if (!string.IsNullOrWhiteSpace(staff))
            query = query.Where(l => l.Staff == staff);

        if (!string.IsNullOrWhiteSpace(priority))
            query = query.Where(l => l.Priority == priority);

        if (visitedFrom.HasValue)
        {
            var fromUtc = IstTime.IstToUtc(visitedFrom.Value.Date);
            query = query.Where(l => l.CreatedAt >= fromUtc);
        }
        if (visitedTo.HasValue)
        {
            var toUtc = IstTime.IstToUtc(visitedTo.Value.Date.AddDays(1));
            query = query.Where(l => l.CreatedAt < toUtc);
        }
        return query;
    }

    private static DateTime TodayIst() =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, GetIstTz()).Date;

    private static DateTime NowIst() =>
    TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, GetIstTz());   

}