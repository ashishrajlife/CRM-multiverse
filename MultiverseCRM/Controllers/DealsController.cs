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

    public DealsController(AppDbContext context, IActivityLogger activity, INotificationService notifications)
    {
        _context = context;
        _activity = activity;
        _notifications = notifications;
    }

    private string CurrentUserDisplay =>
        User.FindFirst("FullName")?.Value ?? User.Identity?.Name ?? "System";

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
        string sortBy = "UpdatedAt", string sortOrder = "desc",
        int page = 1, int pageSize = 10)
    {
        pageSize = new[] { 10, 25, 50, 100 }.Contains(pageSize) ? pageSize : 10;

        var query = FilteredQuery(stage, status, search, owner, sortBy, sortOrder);

        var filteredCount = await query.CountAsync();
        var totalPages = Math.Max(1, (int)Math.Ceiling(filteredCount / (double)pageSize));
        page = Math.Clamp(page, 1, totalPages);

        var pageDeals = await query
            .Include(d => d.Lead)
            .Include(d => d.ProjectEntity)
            .Include(d => d.PropertyEntity)
                .ThenInclude(p => p.Project)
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
    public async Task<IActionResult> Create(Deal deal, int? ProjectId, int? PropertyId)
    {
        if (!ModelState.IsValid)
        {
            TempData["Error"] = ModelErrors("Please fill all required fields correctly.");
            return RedirectToAction(nameof(Index));
        }

        // BHK / Location / City / AreaSqft come from the form inputs; the Property only fills blanks.
        var selectionError = await ApplyProjectPropertySelectionsAsync(
            deal, ProjectId, PropertyId, usePropertyPriceWhenValueMissing: true);
        if (selectionError != null)
        {
            TempData["Error"] = selectionError;
            return RedirectToAction(nameof(Index));
        }

        var amountError = ValidateDealAmounts(deal);
        if (amountError != null)
        {
            TempData["Error"] = amountError;
            return RedirectToAction(nameof(Index));
        }

        deal.CreatedAt = DateTime.UtcNow;
        deal.UpdatedAt = DateTime.UtcNow;
        deal.OwnerUserName ??= User.Identity?.Name;
        deal.OwnerDisplayName ??= ActorDisplayName(User);

        _context.Deals.Add(deal);
        await _context.SaveChangesAsync();

        var dealTitle = deal.Project ?? $"Deal #{deal.Id}";

        await _activity.LogAsync(
            entity: "Deal",
            action: "Created",
            title: dealTitle,
            detail: $"₹{deal.Value:N0} · {deal.Stage}",
            url: Url.Action("Index", "Deals"),
            entityId: deal.Id);

        await PushDealNotificationAsync(
            NotificationType.Created,
            $"New deal: {dealTitle}",
            $"₹{deal.Value:N0} · {deal.Stage}",
            deal.Id);

        TempData["Success"] = "Deal created successfully!";
        return RedirectToAction(nameof(Index));
    }

    // ---- EDIT ----
    [HttpPost]
    [ValidateAntiForgeryToken]
     [RequirePermission("deals.manage")]
    public async Task<IActionResult> Edit(Deal deal, int? ProjectId, int? PropertyId)
    {
        if (!ModelState.IsValid)
        {
            TempData["Error"] = ModelErrors("Please check the submitted deal details and try again.");
            return RedirectToAction(nameof(Index));
        }

        var existing = await _context.Deals
            .FirstOrDefaultAsync(d => d.Id == deal.Id);

        if (existing == null)
        {
            TempData["Error"] = "Deal not found.";
            return RedirectToAction(nameof(Index));
        }

        // Manual property details come from the form
        existing.BHK = deal.BHK;
        existing.Location = deal.Location;
        existing.City = deal.City;
        existing.AreaSqft = deal.AreaSqft;

        var selectionError = await ApplyProjectPropertySelectionsAsync(existing, ProjectId, PropertyId);
        if (selectionError != null)
        {
            TempData["Error"] = selectionError;
            return RedirectToAction(nameof(Index));
        }

        existing.LeadId = deal.LeadId;
        existing.Stage = deal.Stage;
        existing.Value = deal.Value;
        existing.BookingAmount = deal.BookingAmount;
        existing.ReceivedAmount = deal.ReceivedAmount;
        existing.ExpectedCloseDate = deal.ExpectedCloseDate;

        // Keep ClosedAt in sync with Status
        if (existing.Status != deal.Status)
            existing.ClosedAt = deal.Status is "Won" or "Lost" ? DateTime.UtcNow : null;
        existing.Status = deal.Status;

        existing.OwnerUserName = deal.OwnerUserName ?? existing.OwnerUserName;
        existing.OwnerDisplayName = deal.OwnerDisplayName ?? existing.OwnerDisplayName;
        existing.Notes = deal.Notes;
        existing.Tags = deal.Tags;
        existing.UpdatedAt = DateTime.UtcNow;

        var amountError = ValidateDealAmounts(existing);
        if (amountError != null)
        {
            TempData["Error"] = amountError;
            return RedirectToAction(nameof(Index));
        }

        await _context.SaveChangesAsync();

        var dealTitle = existing.Project ?? $"Deal #{existing.Id}";

        await _activity.LogAsync(
            entity: "Deal",
            action: "Updated",
            title: dealTitle,
            detail: $"₹{existing.Value:N0} · {existing.Stage}",
            url: Url.Action("Index", "Deals"),
            entityId: existing.Id);

        await PushDealNotificationAsync(
            NotificationType.Updated,
            $"Deal updated: {dealTitle}",
            $"₹{existing.Value:N0} · {existing.Stage}",
            existing.Id);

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
        var d = await _context.Deals.FindAsync(id);
        if (d != null)
        {
            var dealTitle = d.Project ?? $"Deal #{d.Id}";
            var dealValue = d.Value;
            var dealId = d.Id;

            _context.Deals.Remove(d);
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
        {
            return BadRequest(new { ok = false, message = "Please select at least one deal." });
        }

        // Remove duplicate and invalid IDs
        ids = ids.Where(id => id > 0).Distinct().ToList();

        if (ids.Count == 0)
        {
            return BadRequest(new { ok = false, message = "No valid deals selected." });
        }

        var deals = await _context.Deals
            .Where(d => ids.Contains(d.Id))
            .ToListAsync();

        if (deals.Count == 0)
        {
            return NotFound(new { ok = false, message = "No matching deals found." });
        }

        // Delete all selected deals in one database save
        _context.Deals.RemoveRange(deals);
        await _context.SaveChangesAsync();

        // Activity log for each deleted deal
        foreach (var deal in deals)
        {
            await _activity.LogAsync(
                entity: "Deal",
                action: "Deleted",
                title: deal.Project ?? $"Deal #{deal.Id}",
                detail: $"Bulk deleted · ₹{deal.Value:N0}",
                url: Url.Action("Index", "Deals"),
                entityId: deal.Id);
        }

        // One summary bell notification (same style as Leads)
        await PushDealNotificationAsync(
            NotificationType.Deleted,
            $"{deals.Count} deal(s) deleted",
            deals.Count <= 3
                ? string.Join(", ", deals.Select(x => x.Project ?? $"Deal #{x.Id}"))
                : $"{(deals[0].Project ?? $"Deal #{deals[0].Id}")} and {deals.Count - 1} more");

        return Json(new
        {
            ok = true,
            deletedCount = deals.Count,
            message = $"{deals.Count} deal(s) deleted successfully."
        });
    }
}