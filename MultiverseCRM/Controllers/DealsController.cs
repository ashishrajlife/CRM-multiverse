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
[RequirePermission("deals.view")] 
public class DealsController : Controller
{
    private readonly AppDbContext _context;
    private readonly IActivityLogger _activity;
    private readonly INotificationService _notifications;
    private readonly ITeamScopeService _teamScope;

    public DealsController(AppDbContext context, IActivityLogger activity, INotificationService notifications,ITeamScopeService teamScope)
    {
        _context = context;
        _activity = activity;
        _notifications = notifications;
        _teamScope = teamScope;
    }

    private string CurrentUserDisplay =>
        User.FindFirst("FullName")?.Value ?? User.Identity?.Name ?? "System";

    private int? CurrentUserId =>
        int.TryParse(User.FindFirst("UserId")?.Value, out var id) ? id : null;

    private string CurrentRole => User.FindFirst(ClaimTypes.Role)?.Value ?? "";

    private bool IsAdminUser =>
        User.FindFirst("IsSuperAdmin")?.Value == "true"
        || string.Equals(CurrentRole, "Admin", StringComparison.OrdinalIgnoreCase)
        || string.Equals(CurrentRole, "TenantAdmin", StringComparison.OrdinalIgnoreCase);

    private bool IsManagerUser =>
        string.Equals(CurrentRole, "Manager", StringComparison.OrdinalIgnoreCase);
    private string PendingStatusForCurrentUser =>
        (IsAdminUser || IsManagerUser) ? "PendingAdmin" : "Pending";    
    // Single source of truth: kya current user is deal ko edit/delete kar sakta hai?
    private bool CanModifyDeal(Deal d)
    {
        if (d.ApprovalStatus is "Approved" or "Rejected") return false;   // final
        if (IsAdminUser) return true;

        var isCreator = !string.IsNullOrWhiteSpace(d.CreatedByUserName)
            && string.Equals(d.CreatedByUserName, User.Identity?.Name, StringComparison.OrdinalIgnoreCase);

        if (IsManagerUser)
        {
            if (d.ApprovalStatus == "Pending") return true;           // executive ki deal, manager ke paas
            if (d.ApprovalStatus == "PendingAdmin") return isCreator; // apni deal, admin ke paas
            return false;
        }

        // Sales executive / baaki: sirf apni deal, jab tak manager ne action nahi liya
        return isCreator && d.ApprovalStatus == "Pending";
    }

    private async Task PushDealNotificationAsync(NotificationType type, string title, string message, int? entityId = null)
    {
        try
        {
            await _notifications.PushAsync(new Notification
            {
                UserName = null,
                Category = NotificationCategory.Deal,
                Type = type,
                Title = title,
                Message = message,
                Url = Url.Action("Index", "Deals"),
                EntityId = entityId,
                EntityType = "Deal",
                ActorName = CurrentUserDisplay
            });
        }
        catch { /* never block the main flow */ }
    }


    // ---- helpers ----
    private IQueryable<Deal> FilteredQuery(
        string? stage, string? status, string? search, string? owner,
        string sortBy = "UpdatedAt", string sortOrder = "desc")
    {
        var q = _context.Deals.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(search))
            q = q.Where(d =>
                (d.Project != null && d.Project.Contains(search)) ||
                (d.ProjectEntity != null && d.ProjectEntity.Name.Contains(search)) ||
                (d.PropertyEntity != null &&
                    (d.PropertyEntity.Title != null && d.PropertyEntity.Title.Contains(search))) ||
                (d.Location != null && d.Location.Contains(search)) ||
                (d.Notes != null && d.Notes.Contains(search)) ||
                (d.Lead != null && d.Lead.FullName.Contains(search)));

        if (!string.IsNullOrWhiteSpace(stage) && stage != "All")
            q = q.Where(d => d.Stage == stage);

        if (!string.IsNullOrWhiteSpace(status) && status != "All")
            q = q.Where(d => d.Status == status);

        if (!string.IsNullOrWhiteSpace(owner) && owner != "All")
            q = q.Where(d => d.OwnerDisplayName == owner || d.OwnerUserName == owner);

        var asc = sortOrder.Equals("asc", StringComparison.OrdinalIgnoreCase);
        q = sortBy switch
        {
            "Value"              => asc ? q.OrderBy(d => d.Value)              : q.OrderByDescending(d => d.Value),
            "ExpectedCloseDate"  => asc ? q.OrderBy(d => d.ExpectedCloseDate)  : q.OrderByDescending(d => d.ExpectedCloseDate),
            "CreatedAt"          => asc ? q.OrderBy(d => d.CreatedAt)          : q.OrderByDescending(d => d.CreatedAt),
            _                    => asc ? q.OrderBy(d => d.UpdatedAt)          : q.OrderByDescending(d => d.UpdatedAt)
        };
        return q;
    }

    private static string ActorDisplayName(System.Security.Claims.ClaimsPrincipal user) =>
        user.FindFirst("FullName")?.Value
        ?? user.Identity?.Name
        ?? "System";

    public async Task<IActionResult> Index(
        string? stage, string? search, string? owner,
        string? status = "All",
        string? approvalStatus = "All",
        string sortBy = "UpdatedAt", string sortOrder = "desc",
        int page = 1, int pageSize = 10)
    {
        pageSize = new[] { 10, 25, 50, 100 }.Contains(pageSize) ? pageSize : 10;

        var query = FilteredQuery(stage, status, search, owner, sortBy, sortOrder);

            // ═══ Team scope filter — Manager sirf apni team ka data ═══
            if (!IsAdminUser)
            {
                var visibleUsernames = await _teamScope.GetVisibleUsernamesAsync();
                query = query.Where(d =>
                    d.CreatedByUserName != null && visibleUsernames.Contains(d.CreatedByUserName));
            }

        if (!string.IsNullOrWhiteSpace(approvalStatus) && approvalStatus != "All")
        {
            query = approvalStatus == "Pending"
                ? query.Where(d => d.ApprovalStatus == "Pending" || d.ApprovalStatus == "PendingAdmin")
                : query.Where(d => d.ApprovalStatus == approvalStatus);
        }

        var filteredCount = await query.CountAsync();
        var totalPages = Math.Max(1, (int)Math.Ceiling(filteredCount / (double)pageSize));
        page = Math.Clamp(page, 1, totalPages);

        var pageDeals = await query
            .Include(d => d.Lead)
            .Include(d => d.ProjectEntity)
            .Include(d => d.PropertyEntity).ThenInclude(p => p.Project)
            .Include(d => d.DealProjects).ThenInclude(dp => dp.Project)      // ← ADD
            .Include(d => d.DealProperties).ThenInclude(dp => dp.Property)   // ← ADD
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        var stageCounts = await _context.Deals
            .GroupBy(d => d.Stage)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count);

        var stageValues = await _context.Deals
            .Where(d => d.Status == "Open")
            .GroupBy(d => d.Stage)
            .Select(g => new { g.Key, Value = g.Sum(d => d.Value) })
            .ToDictionaryAsync(x => x.Key, x => x.Value);

        var owners = await _context.Deals
            .Where(d => d.OwnerDisplayName != null)
            .Select(d => d.OwnerDisplayName!)
            .Distinct()
            .OrderBy(o => o)
            .ToListAsync();

        var allTags = await _context.Deals
            .Where(d => !string.IsNullOrEmpty(d.Tags))
            .Select(d => d.Tags!)
            .ToListAsync();

        var tagSet = new HashSet<string>();
        foreach (var t in allTags)
            foreach (var tag in t.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                tagSet.Add(tag);

        var boardDeals = await FilteredQuery(stage, status, search, owner, sortBy, sortOrder)
            .Include(d => d.Lead)
            .Take(500)
            .ToListAsync();

        // ---- Leads dropdown for the create/edit modal ----
        // Only leads with no deal attached yet OR the deal currently editing.
        var leadsWithDeals = await _context.Deals
            .Where(d => d.LeadId != null)
            .Select(d => d.LeadId!.Value)
            .ToHashSetAsync();

        var allLeads = await _context.Leads
            .OrderByDescending(l => l.CreatedAt)
            .Take(1000)
            .Select(l => new { l.Id, l.FullName, l.Phone, l.Status })
            .ToListAsync();

        var leadOptions = allLeads
            .Select(l => new LeadOption(
                l.Id,
                $"{l.FullName} · {l.Phone}" + (string.IsNullOrEmpty(l.Status) ? "" : $" ({l.Status})"),
                leadsWithDeals.Contains(l.Id)
            ))
            .ToList();
        
        var projectOptions = await LoadProjectOptionsAsync();
        var propertyOptions = await LoadPropertyOptionsAsync(); 

        // Permission + hierarchy info for UI
        var canApprove = User.HasClaim("permission", "deals.approve")
                        || User.FindFirst("IsSuperAdmin")?.Value == "true";
        ViewBag.CanApprove = canApprove;
        ViewBag.ModifiableDealIds = pageDeals.Where(CanModifyDeal).Select(d => d.Id).ToHashSet();
        ViewBag.CurrentUserFullName = User.FindFirst("FullName")?.Value;
        ViewBag.CurrentUserRole = User.FindFirst(ClaimTypes.Role)?.Value;
        
        // Pending count
        ViewBag.PendingApprovals = await _context.Deals
          .CountAsync(d => d.ApprovalStatus == "Pending" || d.ApprovalStatus == "PendingAdmin");

        var vm = new DealListViewModel
        {
            ActiveStage = stage ?? "All",
            ActiveStatus = status ?? "All",
            SearchTerm = search,
            OwnerFilter = owner,
            SortBy = sortBy,
            SortOrder = sortOrder,
            Page = page,
            PageSize = pageSize,
            FilteredCount = filteredCount,
            StageCounts = stageCounts,
            StageValues = stageValues,
            TotalCount = stageCounts.Values.Sum(),
            TotalPipelineValue = await _context.Deals.Where(d => d.Status == "Open").SumAsync(d => d.Value),
            TotalWonValue = await _context.Deals.Where(d => d.Status == "Won").SumAsync(d => d.Value),
            Deals = pageDeals,
            AllOwners = owners,
            AllTags = tagSet.OrderBy(x => x).ToList(),
            AllLeads = leadOptions,
            AllProjects = projectOptions,
            AllProperties = propertyOptions,
        };

        return View(vm);
    }

    // ---- BOARD (kanban JSON) ----
    [HttpGet]
    public async Task<IActionResult> Board(string? owner, string? search)
    {
        var q = _context.Deals
            .AsNoTracking()
            .Where(d => d.Status == "Open")
            .Include(d => d.Lead)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(owner) && owner != "All")
            q = q.Where(d => d.OwnerDisplayName == owner);
        if (!string.IsNullOrWhiteSpace(search))
            q = q.Where(d => d.Project!.Contains(search) || d.Lead!.FullName.Contains(search));

        var deals = await q.OrderByDescending(d => d.UpdatedAt).Take(500).ToListAsync();

        var grouped = deals.GroupBy(d => d.Stage)
            .ToDictionary(g => g.Key, g => g.Select(d => new
            {
                d.Id,
                d.Stage,
                d.Project,
                d.BHK,
                d.Location,
                d.Value,
                d.ExpectedCloseDate,
                lead = d.Lead?.FullName,
                owner = d.OwnerDisplayName ?? d.OwnerUserName,
                updatedAt = d.UpdatedAt,
                age = FormatAge(d.UpdatedAt)
            }).ToList());

        return Json(grouped);
    }

    // ---- CREATE ----
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequirePermission("deals.manage")]
    public async Task<IActionResult> Create(Deal deal, List<int>? ProjectIds, List<int>? PropertyIds)
    {
        if (!ModelState.IsValid)
        {
            TempData["Error"] = ModelErrors("Please fill all required fields correctly.");
            return RedirectToAction(nameof(Index));
        }

        if (deal.Value <= 0)
        {
            TempData["Error"] = "Deal value must be greater than zero.";
            return RedirectToAction(nameof(Index));
        }

        // Broker amount server-side calculate
        if (deal.BrokerPercent.HasValue && deal.BrokerPercent > 0)
            deal.BrokerAmount = Math.Round(deal.Value * deal.BrokerPercent.Value / 100m, 2);
        else
        {
            deal.BrokerPercent = null;
            deal.BrokerAmount = null;
        }

        // Multi project/property — legacy sync
        if (ProjectIds?.Any() == true)
        {
            deal.ProjectId = ProjectIds.First();
            var projectNames = await _context.Projects
                .Where(p => ProjectIds.Contains(p.Id))
                .Select(p => p.Name).ToListAsync();
            deal.Project = string.Join(", ", projectNames);
        }

        if (PropertyIds?.Any() == true)
        {
            deal.PropertyId = PropertyIds.First();
            var propNames = await _context.Properties
                .Where(p => PropertyIds.Contains(p.Id))
                .Select(p => p.Title != null ? $"{p.UnitNumber} — {p.Title}" : p.UnitNumber)
                .ToListAsync();
            if (propNames.Any())
            {
                // First property se details fill karo
                var firstProp = await _context.Properties.FindAsync(PropertyIds.First());
                if (firstProp != null)
                {
                    deal.BHK ??= firstProp.BHK;
                    deal.Location ??= firstProp.Location;
                    deal.City ??= firstProp.City;
                    if (deal.AreaSqft is null or <= 0)
                        deal.AreaSqft = firstProp.CarpetArea ?? firstProp.BuiltUpArea;
                }
            }
        }

        deal.CreatedAt = DateTime.UtcNow;
        deal.UpdatedAt = DateTime.UtcNow;
        deal.OwnerUserName ??= User.Identity?.Name;
        deal.OwnerDisplayName ??= ActorDisplayName(User);
        deal.Stage = (deal.Stage is null or "Closed Won" or "Closed Lost") ? "New" : deal.Stage;
        deal.Status = "Open";
        deal.ClosedAt = null;
        deal.ApprovalStatus = PendingStatusForCurrentUser;
        deal.CreatedByUserName = User.Identity?.Name;
        deal.CreatedByDisplayName = ActorDisplayName(User);

        _context.Deals.Add(deal);
        await _context.SaveChangesAsync();

        // Junction tables
        if (ProjectIds?.Any() == true)
        {
            foreach (var pid in ProjectIds.Distinct())
                _context.DealProjects.Add(new DealProject { DealId = deal.Id, ProjectId = pid });
        }
        if (PropertyIds?.Any() == true)
        {
            foreach (var pid in PropertyIds.Distinct())
                _context.DealProperties.Add(new DealProperty { DealId = deal.Id, PropertyId = pid });
        }
        await _context.SaveChangesAsync();

        var dealTitle = deal.Project ?? $"Deal #{deal.Id}";

        await _activity.LogAsync("Deal", "Created", dealTitle,
            $"₹{deal.Value:N0} · {deal.Stage}", Url.Action("Index", "Deals"), deal.Id);

        await PushDealNotificationAsync(NotificationType.Created,
            $"New deal: {dealTitle}", $"₹{deal.Value:N0} · {deal.Stage}", deal.Id);

        TempData["Success"] = "Deal created successfully!";
        return RedirectToAction(nameof(Index));
    }

    // ---- EDIT ----
    [HttpPost]
[ValidateAntiForgeryToken]
[RequirePermission("deals.manage")]
public async Task<IActionResult> Edit(Deal deal, List<int>? ProjectIds, List<int>? PropertyIds)
{
    var existing = await _context.Deals
        .Include(d => d.DealProjects)
        .Include(d => d.DealProperties)
        .FirstOrDefaultAsync(d => d.Id == deal.Id);

    if (existing == null)
    {
        TempData["Error"] = "Deal not found.";
        return RedirectToAction(nameof(Index));
    }
        // ═══ FINAL LOCK (Approved / Rejected) ═══
        if (existing.ApprovalStatus is "Approved" or "Rejected")
        {
            TempData["Error"] = "Final decision is already taken. This deal cannot be edited.";
            return RedirectToAction(nameof(Index));
        }
        if (existing.ApprovalStatus == "PendingAdmin" && !IsAdminUser)
        {
            TempData["Error"] = "Manager has already approved this deal. Only admin can modify it now.";
            return RedirectToAction(nameof(Index));
        }
        if (!CanModifyDeal(existing))
        {
            TempData["Error"] = "You can no longer edit this deal.";
            return RedirectToAction(nameof(Index));
        }
        existing.BHK = deal.BHK;
        existing.Location = deal.Location;
        existing.City = deal.City;
        existing.AreaSqft = deal.AreaSqft;
        existing.LeadId = deal.LeadId;
        existing.Value = deal.Value;
        existing.BookingAmount = deal.BookingAmount;
        existing.ReceivedAmount = deal.ReceivedAmount;
        existing.ExpectedCloseDate = deal.ExpectedCloseDate;
        existing.Notes = deal.Notes;
        existing.Tags = deal.Tags;
        existing.BrokerName = deal.BrokerName;
        existing.BrokerMobile = deal.BrokerMobile;
        existing.BrokerPercent = deal.BrokerPercent;
        existing.ApprovedBy = null;
        existing.ApprovedAt = null;
        existing.RejectionReason = null;

        // Broker amount server-side calculate
        if (deal.BrokerPercent.HasValue && deal.BrokerPercent > 0)
            existing.BrokerAmount = Math.Round(deal.Value * deal.BrokerPercent.Value / 100m, 2);
        else
            existing.BrokerAmount = null;

        // Stage/Status/Owner — inline se aayega, agar diya
        if (!string.IsNullOrWhiteSpace(deal.Stage))
        existing.Stage = (deal.Stage is "Closed Won" or "Closed Lost") ? "New" : deal.Stage;
        existing.Status = "Open";
        existing.ClosedAt = null;
        if (!string.IsNullOrWhiteSpace(deal.OwnerDisplayName))
            existing.OwnerDisplayName = deal.OwnerDisplayName;

        // Multi project/property — junction tables rebuild
        existing.DealProjects.Clear();
        existing.DealProperties.Clear();
        if (ProjectIds?.Any() == true)
        {
            foreach (var pid in ProjectIds.Distinct())
                existing.DealProjects.Add(new DealProject { ProjectId = pid });
        }
        if (PropertyIds?.Any() == true)
        {
            foreach (var pid in PropertyIds.Distinct())
                existing.DealProperties.Add(new DealProperty { PropertyId = pid });
        }

        // Legacy sync
        if (ProjectIds?.Any() == true)
        {
            existing.ProjectId = ProjectIds.First();
            var names = await _context.Projects.Where(p => ProjectIds.Contains(p.Id))
                .Select(p => p.Name).ToListAsync();
            existing.Project = string.Join(", ", names);
        }
        else { existing.ProjectId = null; existing.Project = null; }

        if (PropertyIds?.Any() == true)
            existing.PropertyId = PropertyIds.First();
        else
            existing.PropertyId = null;

        existing.UpdatedAt = DateTime.UtcNow;

        if (existing.Value <= 0)
        {
            TempData["Error"] = "Deal value must be greater than zero.";
            return RedirectToAction(nameof(Index));
        }

        await _context.SaveChangesAsync();

        var dealTitle = existing.Project ?? $"Deal #{existing.Id}";
        await _activity.LogAsync("Deal", "Updated", dealTitle,
            $"₹{existing.Value:N0} · {existing.Stage}", Url.Action("Index", "Deals"), existing.Id);

        await PushDealNotificationAsync(NotificationType.Updated,
            $"Deal updated: {dealTitle}", $"₹{existing.Value:N0} · {existing.Stage}", existing.Id);

        TempData["Success"] = "Deal updated successfully!";
        return RedirectToAction(nameof(Index));
    }
 
    /// <summary>
    /// Applies Project and Property to a Deal. Returns an error message, or null when OK.
    /// BHK / Location / City / Area typed by the user always win; the Property's values
    /// are used only to fill blanks. Clearing the Property never wipes manual values.
    /// </summary>
    private async Task<string?> ApplyProjectPropertySelectionsAsync(
        Deal target,
        int? projectId,
        int? propertyId,
        bool usePropertyPriceWhenValueMissing = false)
    {
        var selectedProject = projectId.HasValue
            ? await _context.Projects
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == projectId.Value &&
                    (p.IsActive || _context.Deals.Any(d => d.ProjectId == p.Id)))
            : null;

        if (projectId.HasValue && selectedProject == null)
            return "The selected project is no longer available. Please refresh and try again.";

        var selectedProperty = propertyId.HasValue
            ? await _context.Properties
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == propertyId.Value &&
                    (p.IsActive || _context.Deals.Any(d => d.PropertyId == p.Id)))
            : null;

        if (propertyId.HasValue && selectedProperty == null)
            return "The selected property is no longer available. Please refresh and try again.";

        // Integrity: the property must belong to the selected project
        if (selectedProject != null && selectedProperty != null &&
            (int?)selectedProperty.ProjectId is int propertyProjectId &&
            propertyProjectId != selectedProject.Id)
            return "The selected property does not belong to the selected project.";

        if (selectedProject != null)
        {
            target.ProjectId = selectedProject.Id;
            target.Project = selectedProject.Name;
        }
        else if (target.ProjectId.HasValue)
        {
            // User explicitly cleared the project; a legacy free-text Project is left untouched otherwise.
            target.ProjectId = null;
            target.Project = null;
        }

        target.PropertyId = propertyId;

        target.BHK = string.IsNullOrWhiteSpace(target.BHK) ? null : target.BHK.Trim();
        target.Location = string.IsNullOrWhiteSpace(target.Location) ? null : target.Location.Trim();
        target.City = string.IsNullOrWhiteSpace(target.City) ? null : target.City.Trim();

        // Property values only fill blanks
        if (selectedProperty != null)
        {
            target.BHK ??= selectedProperty.BHK;
            target.Location ??= selectedProperty.Location;
            target.City ??= selectedProperty.City;

            if (target.AreaSqft is null or <= 0)
                target.AreaSqft = selectedProperty.CarpetArea ?? selectedProperty.BuiltUpArea;

            if (usePropertyPriceWhenValueMissing &&
                target.Value <= 0 &&
                selectedProperty.TotalPrice > 0)
            {
                target.Value = (decimal)selectedProperty.TotalPrice;
            }
        }

        return null;
    }

    private string ModelErrors(string fallback) =>
        string.Join(" ", ModelState.Values.SelectMany(v => v.Errors)
            .Select(e => e.ErrorMessage)
            .Where(m => !string.IsNullOrWhiteSpace(m))
            .DefaultIfEmpty(fallback));

    private static string? ValidateDealAmounts(Deal d)
    {
        if (d.Value <= 0) return "Deal value must be greater than zero.";
        if (d.BookingAmount is < 0 || d.ReceivedAmount is < 0) return "Amounts cannot be negative.";
        if (d.BookingAmount > d.Value) return "Booking amount cannot exceed the deal value.";
        if (d.ReceivedAmount > d.Value) return "Received amount cannot exceed the deal value.";
        if (d.AreaSqft is < 0) return "Area cannot be negative.";
        return null;
    }

    // ---- DELETE ----
    [HttpPost]
[ValidateAntiForgeryToken]
[RequirePermission("deals.manage")]
public async Task<IActionResult> Delete(int id)
{
    var deal = await _context.Deals.FindAsync(id);
    if (deal == null)
    {
        TempData["Error"] = "Deal not found.";
        return RedirectToAction(nameof(Index));
    }
    
    // Approved deal delete mat karo
        if (!CanModifyDeal(deal))
        {
            TempData["Error"] = "You can no longer delete this deal.";
            return RedirectToAction(nameof(Index));
        }
        if (deal != null)
        {
            var dealTitle = deal.Project ?? $"Deal #{deal.Id}";
            var dealValue = deal.Value;
            var dealId = deal.Id;

            _context.Deals.Remove(deal);
            await _context.SaveChangesAsync();

            await _activity.LogAsync(
                entity: "Deal",
                action: "Deleted",
                title: dealTitle,
                detail: $"₹{dealValue:N0}",
                url: Url.Action("Index", "Deals"),
                entityId: dealId);

            await PushDealNotificationAsync(
                NotificationType.Deleted,
                $"Deal deleted: {dealTitle}",
                $"₹{dealValue:N0}",
                dealId);

            TempData["Success"] = "Deal deleted.";
        }
        else
        {
            TempData["Error"] = "Deal not found.";
        }
        return RedirectToAction(nameof(Index));
    }

    // ---- MOVE STAGE (kanban drag-drop) ----
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MoveStage([FromBody] MoveStageRequest req)
    {
        var d = await _context.Deals.FindAsync(req.Id);
        if (d == null) return NotFound();

                if (d.ApprovalStatus is "Approved" or "Rejected" || req.Stage is "Closed Won" or "Closed Lost")
            return Json(new { ok = false, message = "Closed stages are set only through approval." });

        var oldStage = d.Stage;
        d.Stage = req.Stage;
        d.UpdatedAt = DateTime.UtcNow;

        if (req.Stage == "Closed Won" || req.Stage == "Closed Lost")
        {
            d.Status = req.Stage == "Closed Won" ? "Won" : "Lost";
            d.ClosedAt = DateTime.UtcNow;
        }

        await _context.SaveChangesAsync();

        await _activity.LogAsync(
            entity: "Deal",
            action: "MovedStage",
            title: d.Project ?? $"Deal #{d.Id}",
            detail: $"{oldStage} → {req.Stage}",
            url: Url.Action("Index", "Deals"),
            entityId: d.Id);

        return Json(new { ok = true });
    }

    // ---- CLOSE WON ----
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CloseWon(int id)
    {
        var d = await _context.Deals.FindAsync(id);
        if (d == null) return NotFound();

        d.Status = "Won";
        d.Stage = "Closed Won";
        d.ClosedAt = DateTime.UtcNow;
        d.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        await _activity.LogAsync(
            entity: "Deal",
            action: "ClosedWon",
            title: d.Project ?? $"Deal #{d.Id}",
            detail: $"₹{d.Value:N0}",
            url: Url.Action("Index", "Deals"),
            entityId: d.Id);

        return Json(new { ok = true });
    }

    // ---- CLOSE LOST ----
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CloseLost([FromBody] CloseDealRequest req)
    {
        var d = await _context.Deals.FindAsync(req.Id);
        if (d == null) return NotFound();

        d.Status = "Lost";
        d.Stage = "Closed Lost";
        d.LostReason = req.LostReason;
        d.ClosedAt = DateTime.UtcNow;
        d.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        await _activity.LogAsync(
            entity: "Deal",
            action: "ClosedLost",
            title: d.Project ?? $"Deal #{d.Id}",
            detail: req.LostReason ?? "No reason given",
            url: Url.Action("Index", "Deals"),
            entityId: d.Id);

        return Json(new { ok = true });
    }

    private static string FormatAge(DateTime utc)
    {
        var diff = DateTime.UtcNow - utc;
        if (diff.TotalMinutes < 60) return $"{(int)diff.TotalMinutes}m ago";
        if (diff.TotalHours < 24) return $"{(int)diff.TotalHours}h ago";
        if (diff.TotalDays < 7) return $"{(int)diff.TotalDays}d ago";
        return utc.ToString("dd MMM");
    }

    // ═══════════════════════════════════════════════════════
    // HELPERS — options for Create/Edit modals
    // ═══════════════════════════════════════════════════════
    private async Task<List<ProjectOption>> LoadProjectOptionsAsync(CancellationToken ct = default)
    {
        return await _context.Projects.AsNoTracking()
            // Keep inactive records that are already referenced by a Deal so
            // the edit modal can display and preserve existing associations.
            .Where(p => p.IsActive || _context.Deals.Any(d => d.ProjectId == p.Id))
            .OrderBy(p => p.Name)
            .Select(p => new ProjectOption { Id = p.Id, Name = p.Name })
            .ToListAsync(ct);
    }

    private async Task<List<PropertyOption>> LoadPropertyOptionsAsync(CancellationToken ct = default)
    {
        return await _context.Properties.AsNoTracking()
            // Keep inactive records that are already referenced by a Deal so
            // the edit modal can display and preserve existing associations.
            .Where(p => p.IsActive || _context.Deals.Any(d => d.PropertyId == p.Id))
            .OrderBy(p => p.UnitNumber)
            .Select(p => new PropertyOption
            {
                Id = p.Id,
                UnitNumber = p.UnitNumber,
                Title = p.Title,
                ProjectId = p.ProjectId,
                ProjectName = p.Project != null ? p.Project.Name : null,
                BHK = p.BHK,
                City = p.City,
                Location = p.Location,
                TotalPrice = p.TotalPrice,
                CarpetArea = p.CarpetArea,
                BuiltUpArea = p.BuiltUpArea,
                Status = p.Status,
                PropertyType = p.PropertyType,
                AreaUnit = p.AreaUnit
            })
            .ToListAsync(ct);
    }   

    // ---- CLOSE / REOPEN (password protected) ----
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleClose(int id, string password)
    {
        const string closeDealPassword = "1234";

        if (!string.Equals(password, closeDealPassword, StringComparison.Ordinal))
        {
            return BadRequest(new { ok = false, message = "Incorrect password." });
        }

        var deal = await _context.Deals.FindAsync(id);

        if (deal == null)
        {
            return NotFound(new { ok = false, message = "Deal not found." });
        }

        bool isClosed = deal.ClosedAt.HasValue
                        || deal.Status == "Won"
                        || deal.Status == "Lost";

        if (isClosed)
        {
            // Reopen deal
            deal.Status = "Open";
            deal.ClosedAt = null;
        }
        else
        {
            // Close deal
            deal.Status = "Won";
            deal.ClosedAt = DateTime.UtcNow;
        }

        deal.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync();

        var dealTitle = deal.Project ?? $"Deal #{deal.Id}";

        await _activity.LogAsync(
            entity: "Deal",
            action: isClosed ? "Reopened" : "Closed",
            title: dealTitle,
            detail: isClosed ? "Deal reopened" : $"Deal closed - ₹{deal.Value:N0}",
            url: Url.Action("Index", "Deals"),
            entityId: deal.Id);

        await PushDealNotificationAsync(
            NotificationType.Updated,
            isClosed ? $"Deal reopened: {dealTitle}" : $"Deal closed: {dealTitle}",
            $"₹{deal.Value:N0}",
            deal.Id);

        return Json(new
        {
            ok = true,
            message = isClosed
                ? "Deal reopened successfully."
                : "Deal closed successfully."
        });
    }

    // ---- BULK DELETE ----
    [HttpPost]
[ValidateAntiForgeryToken]
public async Task<IActionResult> BulkDelete([FromForm] List<int> ids)
{
    if (ids == null || ids.Count == 0)
        return BadRequest(new { ok = false, message = "Please select at least one deal." });

    ids = ids.Where(id => id > 0).Distinct().ToList();
    if (ids.Count == 0)
        return BadRequest(new { ok = false, message = "No valid deals selected." });

    var deals = await _context.Deals
        .Where(d => ids.Contains(d.Id))
        .ToListAsync();

    if (deals.Count == 0)
        return NotFound(new { ok = false, message = "No matching deals found." });

        var deletable = deals.Where(CanModifyDeal).ToList();
    var skipped = deals.Count - deletable.Count;

    if (deletable.Count == 0)
        return BadRequest(new { ok = false, message = "All selected deals are approved — cannot delete." });

    _context.Deals.RemoveRange(deletable);
    await _context.SaveChangesAsync();

    foreach (var deal in deletable)
    {
        await _activity.LogAsync(
            entity: "Deal",
            action: "Deleted",
            title: deal.Project ?? $"Deal #{deal.Id}",
            detail: $"Bulk deleted · ₹{deal.Value:N0}",
            url: Url.Action("Index", "Deals"),
            entityId: deal.Id);
    }

    await PushDealNotificationAsync(
        NotificationType.Deleted,
        $"{deletable.Count} deal(s) deleted",
        deletable.Count <= 3
            ? string.Join(", ", deletable.Select(x => x.Project ?? $"Deal #{x.Id}"))
            : $"{(deletable[0].Project ?? $"Deal #{deletable[0].Id}")} and {deletable.Count - 1} more");

    var msg = skipped > 0
        ? $"{deletable.Count} deal(s) deleted. {skipped} approved deal(s) were skipped."
        : $"{deletable.Count} deal(s) deleted successfully.";

    return Json(new { ok = true, deletedCount = deletable.Count, message = msg });
}

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequirePermission("deals.approve")]
    public async Task<IActionResult> Approve(int id)
    {
        var deal = await _context.Deals.FindAsync(id);
        if (deal == null)
            return Json(new { ok = false, message = "Deal not found." });

        var currentUserFullName = User.FindFirst("FullName")?.Value ?? User.Identity?.Name;
        var currentRole = User.FindFirst(ClaimTypes.Role)?.Value ?? "";
        var currentUserId = CurrentUserId;

        // ═══ Permission-based admin check — role name pe depend nahi ═══
        var isSuperAdmin = User.FindFirst("IsSuperAdmin")?.Value == "true";
        var hasApprovePerm = User.HasClaim("permission", "deals.approve");

        // Admin = SuperAdmin OR role "Admin"/"TenantAdmin" OR has approve permission
        var isAdmin = isSuperAdmin
                || string.Equals(currentRole, "Admin", StringComparison.OrdinalIgnoreCase)
                || string.Equals(currentRole, "TenantAdmin", StringComparison.OrdinalIgnoreCase);

        // Manager = role "Manager" OR (has approve permission but not admin)
        var isManager = string.Equals(currentRole, "Manager", StringComparison.OrdinalIgnoreCase);

        var isCreator = !string.IsNullOrWhiteSpace(deal.CreatedByUserName)
            && string.Equals(deal.CreatedByUserName, User.Identity?.Name, StringComparison.OrdinalIgnoreCase);

        // ═══ Case 1: Already final-approved ═══
        if (deal.ApprovalStatus == "Approved")
            return Json(new { ok = false, message = "Already approved." });

        // ═══ Case 2: Manager approval (first step) ═══
        if (deal.ApprovalStatus == "Pending" && isManager && !isAdmin)
        {
            if (isCreator)
                return Json(new { ok = false, message = "You cannot approve your own deal." });

            var ownerUserId = await _context.Users.AsNoTracking()
                .Where(u => u.Username == deal.CreatedByUserName)
                .Select(u => (int?)u.Id)
                .FirstOrDefaultAsync();
            if (ownerUserId != null && currentUserId != null && ownerUserId.Value == currentUserId.Value)
                return Json(new { ok = false, message = "You cannot approve your own deal." });

            deal.ApprovalStatus = "PendingAdmin";
            deal.ManagerApprovedBy = currentUserFullName;
            deal.ManagerApprovedAt = DateTime.UtcNow;
            deal.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();

            await _activity.LogAsync("Deal", "ManagerApproved", deal.Project ?? $"Deal #{deal.Id}",
                $"₹{deal.Value:N0} — awaiting admin approval", Url.Action("Index", "Deals"), deal.Id);

            await PushDealNotificationAsync(NotificationType.Updated,
                $"Deal pending admin approval: {deal.Project ?? $"Deal #{deal.Id}"}",
                $"Manager {currentUserFullName} approved", deal.Id);

            return Json(new { ok = true, message = "Approved by manager. Awaiting admin approval." });
        }

        // ═══ Case 3: Admin final approval — Pending ya PendingAdmin dono se ═══
        if ((deal.ApprovalStatus == "Pending" || deal.ApprovalStatus == "PendingAdmin") && isAdmin)
        {
            deal.ApprovalStatus = "Approved";
            deal.ApprovedBy = currentUserFullName;
            deal.ApprovedAt = DateTime.UtcNow;
            deal.RejectionReason = null;
            deal.Status = "Won";
            deal.Stage = "Closed Won";
            deal.ClosedAt = DateTime.UtcNow;
            deal.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();

            await _activity.LogAsync("Deal", "Approved", deal.Project ?? $"Deal #{deal.Id}",
                $"Approved by {currentUserFullName} · Closed Won", Url.Action("Index", "Deals"), deal.Id);

            await PushDealNotificationAsync(NotificationType.Updated,
                $"Deal approved & closed: {deal.Project ?? $"Deal #{deal.Id}"}",
                $"By {currentUserFullName}", deal.Id);

            return Json(new { ok = true, message = "Deal approved and closed (Won)." });
        }

        // ═══ Case 4: Manager already approved, dobara try ═══
        if (deal.ApprovalStatus == "PendingAdmin" && isManager && !isAdmin)
            return Json(new { ok = false, message = "Already approved by you. Waiting for admin." });

        // ═══ Case 5: Has approve permission but not admin/manager — custom role ═══
        if (hasApprovePerm && deal.ApprovalStatus == "Pending")
        {
            // Custom role with deals.approve — admin ki tarah final approve
            deal.ApprovalStatus = "Approved";
            deal.ApprovedBy = currentUserFullName;
            deal.ApprovedAt = DateTime.UtcNow;
            deal.RejectionReason = null;
            deal.Status = "Won";
            deal.Stage = "Closed Won";
            deal.ClosedAt = DateTime.UtcNow;
            deal.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();

            await _activity.LogAsync("Deal", "Approved", deal.Project ?? $"Deal #{deal.Id}",
                $"Approved by {currentUserFullName} · Closed Won", Url.Action("Index", "Deals"), deal.Id);

            return Json(new { ok = true, message = "Deal approved and closed (Won)." });
        }

        // ═══ Case 6: Anything else ═══
        return Json(new { ok = false, message = $"Cannot approve in current state ({deal.ApprovalStatus})." });
    }


[HttpPost]
[ValidateAntiForgeryToken]
[RequirePermission("deals.approve")]
public async Task<IActionResult> Reject(int id, string reason)
{
    if (string.IsNullOrWhiteSpace(reason))
        return Json(new { ok = false, message = "Rejection reason is required." });

    var deal = await _context.Deals.FindAsync(id);
    if (deal == null)
        return Json(new { ok = false, message = "Deal not found." });

    if (deal.ApprovalStatus == "Approved")
        return Json(new { ok = false, message = "Cannot reject an already approved deal." });
    if (deal.ApprovalStatus == "Rejected")
        return Json(new { ok = false, message = "Already rejected." });

    var currentUserFullName = User.FindFirst("FullName")?.Value ?? User.Identity?.Name;
    var currentRole = User.FindFirst(ClaimTypes.Role)?.Value ?? "";

    var isCreator = !string.IsNullOrWhiteSpace(deal.CreatedByUserName)
        && string.Equals(deal.CreatedByUserName, User.Identity?.Name, StringComparison.OrdinalIgnoreCase);

    var isAdmin = User.FindFirst("IsSuperAdmin")?.Value == "true"
               || string.Equals(currentRole, "Admin", StringComparison.OrdinalIgnoreCase)
               || string.Equals(currentRole, "TenantAdmin", StringComparison.OrdinalIgnoreCase);

    if (isCreator && !isAdmin)
        return Json(new { ok = false, message = "You cannot reject your own deal." });

    deal.ApprovalStatus = "Rejected";
    deal.ApprovedBy = currentUserFullName;
    deal.ApprovedAt = DateTime.UtcNow;
    deal.RejectionReason = reason.Trim();
    deal.Status = "Lost";
    deal.Stage = "Closed Lost";
    deal.ClosedAt = DateTime.UtcNow;
    deal.UpdatedAt = DateTime.UtcNow;

    await _context.SaveChangesAsync();

    await _activity.LogAsync("Deal", "Rejected", deal.Project ?? $"Deal #{deal.Id}",
        $"Rejected by {currentUserFullName}: {reason}", Url.Action("Index", "Deals"), deal.Id);

    await PushDealNotificationAsync(NotificationType.Updated,
        $"Deal rejected: {deal.Project ?? $"Deal #{deal.Id}"}", reason, deal.Id);

    return Json(new { ok = true, message = "Deal rejected." });
}

    /// <summary>
    /// Returns true if <paramref name="managerUserId"/> is somewhere above
    /// <paramref name="ownerUserId"/> in the reporting hierarchy — direct
    /// or indirect report, at any depth. Cycle-safe.
    /// </summary>
    private async Task<bool> IsInReportingChainAsync(int managerUserId, int ownerUserId)
    {
        if (managerUserId <= 0 || ownerUserId <= 0)
            return false;

        if (managerUserId == ownerUserId)
            return false;

        // Pull the whole (tenant-scoped) reporting map once.
        // TenantId filter is applied automatically by the global query filter,
        // but we keep it explicit-safe here.
        var map = await _context.Users
            .AsNoTracking()
            .Select(u => new { u.Id, u.ReportsToUserId })
            .ToDictionaryAsync(u => u.Id, u => u.ReportsToUserId);

        var visited = new HashSet<int>();
        var current = ownerUserId;

        while (visited.Add(current))
        {
            if (!map.TryGetValue(current, out var parentId) || parentId is null)
                return false; // reached top of chain

            if (parentId.Value == managerUserId)
                return true;

            current = parentId.Value;
        }

        return false; // cycle detected, no match
    }

}