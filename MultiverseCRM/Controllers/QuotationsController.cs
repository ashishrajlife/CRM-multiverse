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

// Permissions: quotations.view · quotations.manage · quotations.approve
// (role names yahan hardcode nahi hain — access RoleTemplates / RolePermissions se aata hai)
[Authorize]
[RequireModule("Quotations")]
public class QuotationsController : Controller
{
    private const string DefaultTerms =
        "1. Prices are subject to change without prior notice.\n" +
        "2. This quotation is valid only till the date mentioned above.\n" +
        "3. Booking is confirmed only on receipt of the booking amount.\n" +
        "4. GST, registration and stamp duty are charged as applicable at the time of payment.\n" +
        "5. Final area and charges are subject to the builder-buyer agreement.";

    private readonly AppDbContext _context;
    private readonly INumberSequenceService _numbers;
    private readonly IPdfService _pdf;
    private readonly IActivityLogger _activity;

    private readonly ITeamScopeService _teamScope;

public QuotationsController(
    AppDbContext context,
    INumberSequenceService numbers,
    IPdfService pdf,
    IActivityLogger activity,
    ITeamScopeService teamScope)
{
    _context = context;
    _numbers = numbers;
    _pdf = pdf;
    _activity = activity;
    _teamScope = teamScope;
}

    private string CurrentUserDisplay =>
        User.FindFirst("FullName")?.Value ?? User.Identity?.Name ?? "System";

    private int? CurrentUserId =>
        int.TryParse(User.FindFirst("UserId")?.Value, out var id) ? id : null;

    private bool IsSuperAdmin => User.FindFirst("IsSuperAdmin")?.Value == "true";

    private bool IsAdminUser =>
    IsSuperAdmin
    || string.Equals(User.FindFirst(ClaimTypes.Role)?.Value, "Admin", StringComparison.OrdinalIgnoreCase)
    || string.Equals(User.FindFirst(ClaimTypes.Role)?.Value, "TenantAdmin", StringComparison.OrdinalIgnoreCase);

   private bool Can(string perm)
{
    if (IsSuperAdmin) return true;
    if (User.HasClaim("permission", perm)) return true;

    // Fallback: quotations.* → financial.* alias
    if (perm.StartsWith("quotations."))
    {
        var alias = "financial." + perm.Substring("quotations.".Length);
        if (User.HasClaim("permission", alias)) return true;
    }
    return false;
}

    private void Toast(string msg, bool error = false)
    {
        TempData["Toast"] = msg;
        TempData["ToastTone"] = error ? "error" : "success";
    }

    private void SetFlags()
    {
        ViewBag.CanManage = Can("quotations.manage");
        ViewBag.CanApprove = Can("quotations.approve");
    }

    // ═══════════════════════ INDEX ═══════════════════════
    [HttpGet]
    [RequirePermission("quotations.view")]
    public async Task<IActionResult> Index(
        string? search, string status = "All", string approvalStatus = "All",
        string sortBy = "CreatedAt", string sortOrder = "desc",
        DateTime? dateFrom = null, DateTime? dateTo = null,
        int page = 1, int pageSize = 5)
    {
        pageSize = new[] {5, 10, 25, 50, 100 }.Contains(pageSize) ? pageSize : 5;

        var q = _context.Quotations.AsNoTracking().Include(x => x.Lead).AsQueryable();

            // ═══ Team scope filter — Manager sirf apni team ka data ═══
            if (!IsAdminUser)
            {
                var visibleUsernames = await _teamScope.GetVisibleUsernamesAsync();
                q = q.Where(x =>
                    x.CreatedByUserName != null && visibleUsernames.Contains(x.CreatedByUserName));
            }

        if (!string.IsNullOrWhiteSpace(search))
        {
            search = search.Trim();
            q = q.Where(x => x.QuotationNumber.Contains(search)
                || (x.ProjectName != null && x.ProjectName.Contains(search))
                || (x.Lead != null && x.Lead.FullName.Contains(search))
                || (x.Lead != null && x.Lead.Phone != null && x.Lead.Phone.Contains(search)));
        }

        var allowedStatuses = new[] { "Draft", "Sent", "Accepted", "Rejected", "Expired", "Cancelled" };
        var allowedApprovalStatuses = new[] { "Pending", "Approved", "Rejected" };
        if (allowedStatuses.Contains(status, StringComparer.OrdinalIgnoreCase))
            q = q.Where(x => x.Status == status);
        else status = "All";

        if (allowedApprovalStatuses.Contains(approvalStatus, StringComparer.OrdinalIgnoreCase))
            q = q.Where(x => x.ApprovalStatus == approvalStatus);
        else approvalStatus = "All";

        if (dateFrom.HasValue)
            q = q.Where(x => x.QuotationDate >= dateFrom.Value.Date);
        if (dateTo.HasValue)
        {
            var exclusiveTo = dateTo.Value.Date.AddDays(1);
            q = q.Where(x => x.QuotationDate < exclusiveTo);
        }

        var asc = sortOrder.Equals("asc", StringComparison.OrdinalIgnoreCase);
        q = sortBy switch
        {
            "GrandTotal"    => asc ? q.OrderBy(x => x.GrandTotal)    : q.OrderByDescending(x => x.GrandTotal),
            "QuotationDate" => asc ? q.OrderBy(x => x.QuotationDate) : q.OrderByDescending(x => x.QuotationDate),
            _               => asc ? q.OrderBy(x => x.CreatedAt)     : q.OrderByDescending(x => x.CreatedAt)
        };

        var filteredCount = await q.CountAsync();
        var totalPages = Math.Max(1, (int)Math.Ceiling(filteredCount / (double)pageSize));
        page = Math.Clamp(page, 1, totalPages);

        var items = await q.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();

        var vm = new QuotationListViewModel
        {
            Quotations = items,
            TotalCount = await _context.Quotations.CountAsync(),
            FilteredCount = filteredCount,
            Page = page,
            PageSize = pageSize,
            SearchTerm = search,
            ActiveStatus = status,
            ActiveApprovalStatus = approvalStatus,
            SortBy = sortBy,
            SortOrder = sortOrder,
            TotalQuotedValue = await _context.Quotations
                .Where(x => x.ApprovalStatus == "Approved").SumAsync(x => (decimal?)x.GrandTotal) ?? 0,
            AcceptedValue = await _context.Quotations
                .Where(x => x.Status == "Accepted").SumAsync(x => (decimal?)x.GrandTotal) ?? 0,
            PendingApprovals = await _context.Quotations.CountAsync(x => x.ApprovalStatus == "Pending"),
            PendingAdminApprovals = await _context.Quotations.CountAsync(x => x.ApprovalStatus == "PendingAdmin"),
        };

        ViewBag.DateFrom = dateFrom?.ToString("yyyy-MM-dd");
        ViewBag.DateTo = dateTo?.ToString("yyyy-MM-dd");
        SetFlags();
        return View(vm);
    }

    // ═══════════════════════ DETAILS ═══════════════════════
    [HttpGet]
    [RequirePermission("quotations.view")]
    public async Task<IActionResult> Details(int id)
    {
        var q = await _context.Quotations.AsNoTracking()
            .Include(x => x.Lead)
            .Include(x => x.Items)
            .FirstOrDefaultAsync(x => x.Id == id);

        if (q == null) { Toast("Quotation not found.", true); return RedirectToAction(nameof(Index)); }

        SetFlags();
        return View(q);
    }

    // ═══════════════════════ PDF ═══════════════════════
    // /Quotations/Pdf/5            → browser me preview
    // /Quotations/Pdf/5?download=true → seedha download
    [HttpGet]
    [RequirePermission("quotations.view")]
    public async Task<IActionResult> Pdf(int id, bool download = false)
    {
        var q = await _context.Quotations.AsNoTracking()
            .Include(x => x.Lead)
            .Include(x => x.Items)
            .FirstOrDefaultAsync(x => x.Id == id);

        if (q == null) { Toast("Quotation not found.", true); return RedirectToAction(nameof(Index)); }

        var tenant = await _context.Tenants.IgnoreQueryFilters().AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == q.TenantId);
        if (tenant == null) { Toast("Company details not found.", true); return RedirectToAction(nameof(Index)); }

        var bytes = _pdf.GenerateQuotationPdf(q, tenant);
        var fileName = $"{q.QuotationNumber}.pdf";

        if (download) return File(bytes, "application/pdf", fileName);

        Response.Headers["Content-Disposition"] = $"inline; filename=\"{fileName}\"";
        return File(bytes, "application/pdf");
    }

    // ═══════════════════════ LEAD SEARCH (typeahead) ═══════════════════════
    [HttpGet]
        public async Task<IActionResult> LeadSearch(string? term)
    {
        if (!Can("quotations.manage")) return Forbid();
        term = term?.Trim();
        var q = _context.Leads.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(term))
            q = q.Where(l => l.FullName.Contains(term)
                || (l.Phone != null && l.Phone.Contains(term))
                || (l.Email != null && l.Email.Contains(term)));

        var rows = await q.OrderBy(l => l.FullName).Take(25)
            .Select(l => new { id = l.Id, name = l.FullName, phone = l.Phone, email = l.Email })
            .ToListAsync();

        return Json(rows);
    }

    // ═══════════════════════ CREATE ═══════════════════════
    [HttpGet]
    [RequirePermission("quotations.manage")]
    public async Task<IActionResult> Create(int? leadId)
    {
        var vm = new QuotationFormModel
        {
            QuotationDate = DateTime.UtcNow.Date,
            ValidUntil = DateTime.UtcNow.Date.AddDays(30),
            TermsAndConditions = DefaultTerms,
            Items = new List<QuotationItemInput> { new() }
        };

        if (leadId.HasValue)
        {
            vm.LeadId = leadId.Value;
            await FillLeadDisplayAsync(vm);
            if (vm.LeadName == null) vm.LeadId = 0;
        }

        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequirePermission("quotations.manage")]
    public async Task<IActionResult> Create(QuotationFormModel model)
    {
        // ═══ DEBUG: terminal me dikhega ═══
        Console.WriteLine("═══ CREATE ATTEMPT ═══");
        Console.WriteLine($"LeadId: {model.LeadId}");
        Console.WriteLine($"Items: {model.Items?.Count ?? 0}");
        if (model.Items != null)
            foreach (var it in model.Items)
                Console.WriteLine($"  Item: Desc='{it.Description}' Qty={it.Quantity} Rate={it.Rate}");
        Console.WriteLine($"Date: {model.QuotationDate:yyyy-MM-dd}, ValidUntil: {model.ValidUntil:yyyy-MM-dd}");

        await CleanAndValidateAsync(model);

        if (!ModelState.IsValid)
        {
            // ═══ Validation errors log ═══
            Console.WriteLine("═══ VALIDATION FAILED ═══");
            foreach (var kv in ModelState)
                foreach (var err in kv.Value.Errors)
                    Console.WriteLine($"  {kv.Key}: {err.ErrorMessage}");

            // ═══ AJAX request? → JSON error response ═══
            if (Request.Headers["X-Requested-With"] == "XMLHttpRequest")
            {
                var errors = ModelState
                    .Where(kv => kv.Value.Errors.Count > 0)
                    .SelectMany(kv => kv.Value.Errors.Select(e => e.ErrorMessage))
                    .Where(m => !string.IsNullOrEmpty(m))
                    .ToList();

                return Json(new
                {
                    ok = false,
                    message = errors.FirstOrDefault() ?? "Validation failed. Please check all required fields.",
                    errors
                });
            }

            await FillLeadDisplayAsync(model);
            Toast("Please fix the errors and try again.", true);
            return View(model);
        }

        var number = await _numbers.NextAsync("Quotation", "QTN");

        var quotation = new Quotation
        {
            QuotationNumber = number,
            Status = "Draft",
            ApprovalStatus = "Pending",
            CreatedByUserName = User.Identity?.Name,
            CreatedByDisplayName = CurrentUserDisplay,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
        };
        ApplyForm(quotation, model);

        _context.Quotations.Add(quotation);
        await _context.SaveChangesAsync();

        await _activity.LogAsync("Quotation", "Created", number,
            $"₹{quotation.GrandTotal:N0}", Url.Action("Details", "Quotations", new { id = quotation.Id }), quotation.Id);

        // ═══ AJAX → JSON success ═══
        if (Request.Headers["X-Requested-With"] == "XMLHttpRequest")
        {
            return Json(new
            {
                ok = true,
                message = $"Quotation {number} created.",
                redirectUrl = Url.Action(nameof(Index), "Quotations")
            });
        }

        Toast($"Quotation {number} created.");
        return RedirectToAction(nameof(Index));
    }

    // ═══════════════════════ EDIT ═══════════════════════
    [HttpGet]
    [RequirePermission("quotations.manage")]
    public async Task<IActionResult> Edit(int id)
    {
        var q = await _context.Quotations.AsNoTracking()
            .Include(x => x.Lead)
            .Include(x => x.Items)
            .FirstOrDefaultAsync(x => x.Id == id);

        if (q == null) { Toast("Quotation not found.", true); return RedirectToAction(nameof(Index)); }
        if (q.ApprovalStatus == "Approved") { Toast("Approved quotation cannot be edited.", true); return RedirectToAction(nameof(Details), new { id }); }

        var vm = new QuotationFormModel
        {
            Id = q.Id,
            LeadId = q.LeadId,
            LeadName = q.Lead?.FullName,
            LeadPhone = q.Lead?.Phone,
            LeadEmail = q.Lead?.Email,
            QuotationDate = q.QuotationDate,
            ValidUntil = q.ValidUntil,
            ProjectName = q.ProjectName,
            UnitNumber = q.UnitNumber,
            PropertyType = q.PropertyType,
            BHK = q.BHK,
            AreaSqft = q.AreaSqft,
            Location = q.Location,
            TaxPercent = q.TaxPercent,
            Discount = q.Discount,
            Notes = q.Notes,
            PaymentPlan = q.PaymentPlan,
            TermsAndConditions = q.TermsAndConditions,
            Items = q.Items.OrderBy(i => i.SortOrder).Select(i => new QuotationItemInput
            {
                Description = i.Description,
                Quantity = i.Quantity,
                Unit = i.Unit,
                Rate = i.Rate
            }).ToList()
        };
        if (vm.Items.Count == 0) vm.Items.Add(new());
        ViewBag.Number = q.QuotationNumber;
        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequirePermission("quotations.manage")]
    public async Task<IActionResult> Edit(QuotationFormModel model)
    {
        var q = await _context.Quotations.Include(x => x.Items).FirstOrDefaultAsync(x => x.Id == model.Id);
        if (q == null) { Toast("Quotation not found.", true); return RedirectToAction(nameof(Index)); }
        if (q.ApprovalStatus == "Approved") { Toast("Approved quotation cannot be edited.", true); return RedirectToAction(nameof(Details), new { id = q.Id }); }

        await CleanAndValidateAsync(model);
        if (!ModelState.IsValid)
        {
            await FillLeadDisplayAsync(model);
            ViewBag.Number = q.QuotationNumber;
            return View(model);
        }

        ApplyForm(q, model);
        q.UpdatedAt = DateTime.UtcNow;
        q.Status = "Draft";             // edit → dobara approval
        q.ApprovalStatus = "Pending";
        q.ApprovedBy = null;
        q.ApprovedAt = null;
        q.ManagerApprovedBy = null;
        q.ManagerApprovedAt = null;
        q.RejectionReason = null;

        await _context.SaveChangesAsync();

        await _activity.LogAsync("Quotation", "Updated", q.QuotationNumber,
            $"₹{q.GrandTotal:N0}", Url.Action("Details", "Quotations", new { id = q.Id }), q.Id);

        Toast($"Quotation {q.QuotationNumber} updated.");
        return RedirectToAction(nameof(Details), new { id = q.Id });
    }

    // ═══════════════════════ DELETE ═══════════════════════
    [HttpPost]
    [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id)
    {
        if (!Can("quotations.manage")) return Forbid();
        var q = await _context.Quotations.FindAsync(id);
        if (q == null) return Json(new { ok = false, message = "Quotation not found." });
        if (q.ApprovalStatus == "Approved" || q.ApprovalStatus == "Rejected")
            return Json(new { ok = false, message = "Approved or rejected quotations are locked and cannot be deleted." });

        var number = q.QuotationNumber;
        _context.Quotations.Remove(q);
        await _context.SaveChangesAsync();

        await _activity.LogAsync("Quotation", "Deleted", number, "", Url.Action("Index", "Quotations"), id);
        return Json(new { ok = true, message = $"Quotation {number} deleted." });
    }

    // ═══════════════════════ DUPLICATE ═══════════════════════
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequirePermission("quotations.manage")]
    public async Task<IActionResult> Duplicate(int id)
    {
        var src = await _context.Quotations.AsNoTracking()
            .Include(x => x.Items).FirstOrDefaultAsync(x => x.Id == id);
        if (src == null) return Json(new { ok = false, message = "Quotation not found." });

        var number = await _numbers.NextAsync("Quotation", "QTN");

        var copy = new Quotation
        {
            LeadId = src.LeadId,
            DealId = src.DealId,
            ProjectName = src.ProjectName,
            UnitNumber = src.UnitNumber,
            PropertyType = src.PropertyType,
            BHK = src.BHK,
            AreaSqft = src.AreaSqft,
            Location = src.Location,
            QuotationNumber = number,
            QuotationDate = DateTime.UtcNow.Date,
            ValidUntil = DateTime.UtcNow.Date.AddDays(30),
            SubTotal = src.SubTotal,
            TaxPercent = src.TaxPercent,
            TaxAmount = src.TaxAmount,
            Discount = src.Discount,
            GrandTotal = src.GrandTotal,
            Notes = src.Notes,
            PaymentPlan = src.PaymentPlan,
            TermsAndConditions = src.TermsAndConditions,
            Status = "Draft",
            ApprovalStatus = "Pending",
            CreatedByUserName = User.Identity?.Name,
            CreatedByDisplayName = CurrentUserDisplay,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
            Items = src.Items.OrderBy(i => i.SortOrder).Select(i => new QuotationItem
            {
                Description = i.Description,
                Quantity = i.Quantity,
                Unit = i.Unit,
                Rate = i.Rate,
                Amount = i.Amount,
                SortOrder = i.SortOrder
            }).ToList()
        };

        _context.Quotations.Add(copy);
        await _context.SaveChangesAsync();

        await _activity.LogAsync("Quotation", "Duplicated", number,
            $"from {src.QuotationNumber}", Url.Action("Details", "Quotations", new { id = copy.Id }), copy.Id);

        return Json(new
        {
            ok = true,
            message = $"Copy created as {number}.",
            redirectUrl = Url.Action("Edit", "Quotations", new { id = copy.Id })
        });
    }

    // ═══════════════════════ STATUS (client ka jawab) ═══════════════════════
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequirePermission("quotations.manage")]
    public async Task<IActionResult> SetStatus(int id, string status)
    {
        var allowed = new[] { "Accepted", "Rejected", "Cancelled" };
        if (!allowed.Contains(status)) return Json(new { ok = false, message = "Invalid status." });

        var q = await _context.Quotations.FindAsync(id);
        if (q == null) return Json(new { ok = false, message = "Quotation not found." });

        if (q.ApprovalStatus != "Approved")
            return Json(new { ok = false, message = "Only approved quotations can be updated." });
        if (q.Status == "Accepted" && status != "Accepted")
            return Json(new { ok = false, message = "An accepted quotation is locked." });

        q.Status = status;
        q.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        await _activity.LogAsync("Quotation", status, q.QuotationNumber,
            $"₹{q.GrandTotal:N0}", Url.Action("Details", "Quotations", new { id = q.Id }), q.Id);

        return Json(new { ok = true, message = $"Marked as {status}." });
    }

    // ═══════════════════════ APPROVE / REJECT ═══════════════════════
   [HttpPost]
[ValidateAntiForgeryToken]
[RequirePermission("quotations.approve")]
public async Task<IActionResult> Approve(int id)
{
    var q = await _context.Quotations.FindAsync(id);
    if (q == null) return Json(new { ok = false, message = "Quotation not found." });

    var role = User.FindFirst(ClaimTypes.Role)?.Value ?? "";
    var isAdmin = IsSuperAdmin || string.Equals(role, "Admin", StringComparison.OrdinalIgnoreCase);
    var isManager = string.Equals(role, "Manager", StringComparison.OrdinalIgnoreCase);
    var fullName = User.FindFirst("FullName")?.Value ?? User.Identity?.Name;
    var hasApprovePerm = User.HasClaim("permission", "quotations.approve");

    // ═══ Case 1: Already final-approved ═══
    if (q.ApprovalStatus == "Approved")
        return Json(new { ok = false, message = "Already approved." });

    // ═══ Case 2: Manager approval (first step) ═══
    if (q.ApprovalStatus == "Pending" && isManager && !isAdmin)
    {
        var err = await CheckApprovalScopeAsync(q, "approve");
        if (err != null) return Json(new { ok = false, message = err });

        q.ApprovalStatus = "PendingAdmin";
        q.ManagerApprovedBy = fullName;
        q.ManagerApprovedAt = DateTime.UtcNow;
        q.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        await _activity.LogAsync("Quotation", "ManagerApproved", q.QuotationNumber,
            $"₹{q.GrandTotal:N0} — awaiting admin approval",
            Url.Action("Details", "Quotations", new { id = q.Id }), q.Id);

        return Json(new { ok = true, message = "Approved by manager. Awaiting admin approval." });
    }

    // ═══ Case 3: Admin approval (final step) ═══
    if ((q.ApprovalStatus == "Pending" || q.ApprovalStatus == "PendingAdmin") && isAdmin)
    {
        var err = await CheckApprovalScopeAsync(q, "approve");
        if (err != null) return Json(new { ok = false, message = err });

        q.ApprovalStatus = "Approved";
        q.ApprovedBy = fullName;
        q.ApprovedAt = DateTime.UtcNow;
        q.RejectionReason = null;
        q.Status = "Sent";
        q.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        await _activity.LogAsync("Quotation", "Approved", q.QuotationNumber,
            $"₹{q.GrandTotal:N0}", Url.Action("Details", "Quotations", new { id = q.Id }), q.Id);

        return Json(new { ok = true, message = "Quotation approved." });
    }

    // ═══ Case 4: Manager already approved ═══
    if (q.ApprovalStatus == "PendingAdmin" && isManager && !isAdmin)
        return Json(new { ok = false, message = "Already approved by you. Waiting for admin." });

    // ═══ Case 5: Custom role with quotations.approve — final approve ═══
    if (hasApprovePerm && q.ApprovalStatus == "Pending")
    {
        var err = await CheckApprovalScopeAsync(q, "approve");
        if (err != null) return Json(new { ok = false, message = err });

        q.ApprovalStatus = "Approved";
        q.ApprovedBy = fullName;
        q.ApprovedAt = DateTime.UtcNow;
        q.RejectionReason = null;
        q.Status = "Sent";
        q.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        await _activity.LogAsync("Quotation", "Approved", q.QuotationNumber,
            $"₹{q.GrandTotal:N0}", Url.Action("Details", "Quotations", new { id = q.Id }), q.Id);

        return Json(new { ok = true, message = "Quotation approved." });
    }

    // ═══ Case 6: Anything else ═══
    return Json(new { ok = false, message = $"Cannot approve in current state ({q.ApprovalStatus})." });
}

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequirePermission("quotations.approve")]
    public async Task<IActionResult> Reject(int id, string reason)
    {
        if (string.IsNullOrWhiteSpace(reason)) return Json(new { ok = false, message = "Reason required." });

        var q = await _context.Quotations.FindAsync(id);
        if (q == null) return Json(new { ok = false, message = "Quotation not found." });

        if (q.ApprovalStatus == "Approved")
            return Json(new { ok = false, message = "Cannot reject an already approved quotation." });
        if (q.ApprovalStatus == "Rejected")
            return Json(new { ok = false, message = "Already rejected." });

        var err = await CheckApprovalScopeAsync(q, "reject");
        if (err != null) return Json(new { ok = false, message = err });

        var fullName = User.FindFirst("FullName")?.Value ?? User.Identity?.Name;
        q.ApprovalStatus = "Rejected";
        q.ApprovedBy = fullName;
        q.ApprovedAt = DateTime.UtcNow;
        q.RejectionReason = reason.Trim();
        q.Status = "Rejected";
        q.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        await _activity.LogAsync("Quotation", "Rejected", q.QuotationNumber,
            reason, Url.Action("Details", "Quotations", new { id = q.Id }), q.Id);

        return Json(new { ok = true, message = "Quotation rejected." });
    }

    // ═══════════════════════ HELPERS ═══════════════════════
    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private async Task FillLeadDisplayAsync(QuotationFormModel m)
    {
        if (m.LeadId <= 0) return;
        var lead = await _context.Leads.AsNoTracking()
            .Where(l => l.Id == m.LeadId)
            .Select(l => new { l.FullName, l.Phone, l.Email })
            .FirstOrDefaultAsync();
        if (lead == null) return;
        m.LeadName = lead.FullName;
        m.LeadPhone = lead.Phone;
        m.LeadEmail = lead.Email;
    }

    // blank rows hatao → dobara validate → business rules
 private async Task CleanAndValidateAsync(QuotationFormModel m)
{
    m.Items = (m.Items ?? new())
        .Where(i => !string.IsNullOrWhiteSpace(i.Description))
        .ToList();
    foreach (var i in m.Items)
    {
        i.Description = i.Description.Trim();
        i.Unit = string.IsNullOrWhiteSpace(i.Unit) ? "Unit" : i.Unit.Trim();
    }

    ModelState.Clear();
    TryValidateModel(m);

    if (m.Items.Count == 0)
        ModelState.AddModelError("Items", "Add at least one line item.");

    if (m.LeadId > 0 && !await _context.Leads.AnyAsync(l => l.Id == m.LeadId))
        ModelState.AddModelError(nameof(m.LeadId), "Selected lead was not found.");

    if (m.ValidUntil.HasValue && m.ValidUntil.Value.Date < m.QuotationDate.Date)
        ModelState.AddModelError(nameof(m.ValidUntil), "Valid Until cannot be before the quotation date.");

    var subtotal = m.Items.Sum(i => Math.Round(i.Quantity * i.Rate, 2));
    if (m.Discount > subtotal)
        ModelState.AddModelError(nameof(m.Discount), "Discount cannot be more than the subtotal.");
}

    // form → entity (totals hamesha server par calculate hote hain)
    private static void ApplyForm(Quotation q, QuotationFormModel m)
    {
        q.LeadId = m.LeadId;
        q.QuotationDate = m.QuotationDate.Date;
        q.ValidUntil = m.ValidUntil?.Date;
        q.ProjectName = Clean(m.ProjectName);
        q.UnitNumber = Clean(m.UnitNumber);
        q.PropertyType = Clean(m.PropertyType);
        q.BHK = Clean(m.BHK);
        q.AreaSqft = m.AreaSqft;
        q.Location = Clean(m.Location);
        q.TaxPercent = m.TaxPercent;
        q.Discount = m.Discount;
        q.Notes = Clean(m.Notes);
        q.PaymentPlan = Clean(m.PaymentPlan);
        q.TermsAndConditions = Clean(m.TermsAndConditions);

        q.Items.Clear();
        decimal subtotal = 0;
        int sort = 0;
        foreach (var i in m.Items)
        {
            var amount = Math.Round(i.Quantity * i.Rate, 2);
            subtotal += amount;
            q.Items.Add(new QuotationItem
            {
                Description = i.Description,
                Quantity = i.Quantity,
                Unit = i.Unit ?? "Unit",
                Rate = i.Rate,
                Amount = amount,
                SortOrder = sort++
            });
        }

        var taxable = Math.Max(0, subtotal - m.Discount);
        q.SubTotal = subtotal;
        q.TaxAmount = Math.Round(taxable * m.TaxPercent / 100m, 2);
        q.GrandTotal = taxable + q.TaxAmount;
    }

    // null = allowed, warna error message
    private async Task<string?> CheckApprovalScopeAsync(Quotation q, string verb)
    {
        var role = User.FindFirst(ClaimTypes.Role)?.Value;

        // Admin / SuperAdmin → kuch bhi kar sakta hai (apni quotation bhi)
        var isAdmin = IsSuperAdmin
            || string.Equals(role, "Admin", StringComparison.OrdinalIgnoreCase);
        if (isAdmin) return null;

        // Baaki sab: jisne banayi woh approve/reject nahi kar sakta
        if (IsCreator(q))
            return $"You cannot {verb} your own quotation.";

        // Manager: sirf apni team ki kr sakta hau
        if (string.Equals(role, "Manager", StringComparison.OrdinalIgnoreCase))
        {
            var ownerId = await _context.Users
                .Where(u => u.Username == q.CreatedByUserName)
                .Select(u => (int?)u.Id).FirstOrDefaultAsync();

            // Agar creator user hi nahi mila → quotation purane data ka hai, allow karo
            if (ownerId is null) return null;

            // Agar current user ka id nahi mila → allow karo (claim missing case)
            if (CurrentUserId is null) return null;

            // Khud ka quotation → block
            if (ownerId.Value == CurrentUserId.Value)
                return $"You cannot {verb} your own quotation.";

            // Chain check — agar chain nahi mili, allow karo (lenient)
            if (!await IsInChainAsync(CurrentUserId.Value, ownerId.Value))
            {
                // Optional: Log warning for debug
                // Console.WriteLine($"[WARN] Manager {CurrentUserId} not in chain of {ownerId}");                
                return null;
            }
        }
        return null;
    }

    private async Task<bool> IsInChainAsync(int managerId, int ownerId)
    {
        if (managerId <= 0 || ownerId <= 0 || managerId == ownerId) return false;
        var map = await _context.Users.AsNoTracking()
            .Select(u => new { u.Id, u.ReportsToUserId })
            .ToDictionaryAsync(x => x.Id, x => x.ReportsToUserId);
        var visited = new HashSet<int>();
        var cur = ownerId;
        while (visited.Add(cur))
        {
            if (!map.TryGetValue(cur, out var parent) || parent is null) return false;
            if (parent.Value == managerId) return true;
            cur = parent.Value;
        }
        return false;
    }

    // ═══════════════════════ REPORT ═══════════════════════
[HttpGet]
[RequirePermission("quotations.view")]
public async Task<IActionResult> Report(DateTime? from, DateTime? to)
{
    var fromDate = (from ?? DateTime.UtcNow.Date.AddDays(-30)).Date;
    var toDate   = (to   ?? DateTime.UtcNow.Date).Date;
    if (toDate < fromDate) toDate = fromDate;

    var q = _context.Quotations.AsNoTracking()
        .Where(x => x.QuotationDate >= fromDate && x.QuotationDate <= toDate);

    var all = await q.ToListAsync();

    var vm = new QuotationReportViewModel
    {
        FromDate = fromDate,
        ToDate   = toDate,
        TotalCount = all.Count,
        TotalValue = all.Sum(x => x.GrandTotal),
        ApprovedValue = all.Where(x => x.ApprovalStatus == "Approved").Sum(x => x.GrandTotal),
        AcceptedValue = all.Where(x => x.Status == "Accepted").Sum(x => x.GrandTotal),
        AvgValue = all.Count == 0 ? 0 : all.Average(x => x.GrandTotal),
        ConversionRate = all.Count == 0 ? 0
            : (decimal)Math.Round(all.Count(x => x.Status == "Accepted") * 100.0 / all.Count, 1),
    };

    vm.ByStatus = all.GroupBy(x => x.Status)
        .Select(g => new StatusCount
        {
            Label = g.Key,
            Count = g.Count(),
            Value = g.Sum(x => x.GrandTotal),
            Percent = all.Count == 0 ? 0 : Math.Round(g.Count() * 100.0 / all.Count, 1)
        }).OrderByDescending(x => x.Count).ToList();

    vm.ByApproval = all.GroupBy(x => x.ApprovalStatus)
        .Select(g => new StatusCount
        {
            Label = g.Key,
            Count = g.Count(),
            Value = g.Sum(x => x.GrandTotal),
            Percent = all.Count == 0 ? 0 : Math.Round(g.Count() * 100.0 / all.Count, 1)
        }).OrderByDescending(x => x.Count).ToList();

    vm.Monthly = all.GroupBy(x => new { x.QuotationDate.Year, x.QuotationDate.Month })
        .Select(g => new MonthlyRow
        {
            Year = g.Key.Year,
            Month = g.Key.Month,
            Count = g.Count(),
            Value = g.Sum(x => x.GrandTotal)
        }).OrderBy(x => x.Year).ThenBy(x => x.Month).ToList();

    vm.Recent = all.OrderByDescending(x => x.CreatedAt).Take(10).ToList();

    SetFlags();
    return View(vm);
}

// ═══════════════════════ CSV EXPORT ═══════════════════════
[HttpGet]
[RequirePermission("quotations.view")]
public async Task<IActionResult> Export()
{
    var rows = await _context.Quotations.AsNoTracking()
        .Include(x => x.Lead)
        .OrderByDescending(x => x.CreatedAt).ToListAsync();

    var sb = new System.Text.StringBuilder();
    sb.AppendLine("QuotationNumber,Date,Lead,Phone,Project,Unit,PropertyType,BHK,AreaSqft,Location,SubTotal,TaxPercent,TaxAmount,Discount,GrandTotal,Status,ApprovalStatus,CreatedBy,CreatedAt");
    foreach (var q in rows)
    {
        string Esc(string? s) => $"\"{(s ?? "").Replace("\"", "\"\"")}\"";
        sb.AppendLine(string.Join(",",
            Esc(q.QuotationNumber),
            q.QuotationDate.ToString("yyyy-MM-dd"),
            Esc(q.Lead?.FullName),
            Esc(q.Lead?.Phone),
            Esc(q.ProjectName),
            Esc(q.UnitNumber),
            Esc(q.PropertyType),
            Esc(q.BHK),
            q.AreaSqft?.ToString("0.##") ?? "",
            Esc(q.Location),
            q.SubTotal.ToString("0.00"),
            q.TaxPercent.ToString("0.00"),
            q.TaxAmount.ToString("0.00"),
            q.Discount.ToString("0.00"),
            q.GrandTotal.ToString("0.00"),
            Esc(q.Status),
            Esc(q.ApprovalStatus),
            Esc(q.CreatedByDisplayName),
            q.CreatedAt.ToString("yyyy-MM-dd HH:mm")
        ));
    }

    var bytes = System.Text.Encoding.UTF8.GetBytes("\uFEFF" + sb);
    return File(bytes, "text/csv", $"quotations-{DateTime.UtcNow:yyyyMMdd-HHmm}.csv");
}

[HttpPost]
[ValidateAntiForgeryToken]
public async Task<IActionResult> BulkDelete([FromForm] int[] ids)
{
    if (!Can("quotations.manage"))
        return Json(new { ok = false, message = "You don't have permission to delete quotations." });

    var selectedIds = (ids ?? Array.Empty<int>()).Where(id => id > 0).Distinct().ToArray();
    if (selectedIds.Length == 0)
        return Json(new { ok = false, message = "Select at least one quotation." });

    var quotations = await _context.Quotations
        .Where(q => selectedIds.Contains(q.Id))
        .ToListAsync();

    if (quotations.Count == 0)
        return Json(new { ok = false, message = "Selected quotations were not found." });

    // Locked rows: never delete approved or rejected
    var blocked = quotations
        .Where(q => q.ApprovalStatus == "Approved" || q.ApprovalStatus == "Rejected")
        .ToList();
    var allowed = quotations
        .Where(q => q.ApprovalStatus != "Approved" && q.ApprovalStatus != "Rejected")
        .ToList();

    if (allowed.Count > 0)
    {
        _context.Quotations.RemoveRange(allowed);
        await _context.SaveChangesAsync();

        foreach (var quotation in allowed)
        {
            await _activity.LogAsync("Quotation", "Deleted", quotation.QuotationNumber, "",
                Url.Action("Index", "Quotations"), quotation.Id);
        }
    }

    var missing = selectedIds.Length - quotations.Count;
    var message = $"{allowed.Count} quotation(s) deleted.";
    if (blocked.Count > 0) message += $" {blocked.Count} approved/rejected skipped.";
    if (missing > 0) message += $" {missing} not found.";

    return Json(new
    {
        ok = allowed.Count > 0,
        message,
        deleted = allowed.Count,
        skipped = blocked.Count,
        missing
    });
}

    // Helpers
    private bool IsCreator(Quotation q)
    {
        if (!string.IsNullOrEmpty(q.CreatedByUserName) &&
            string.Equals(q.CreatedByUserName, User.Identity?.Name, StringComparison.OrdinalIgnoreCase))
            return true;
        var fullName = User.FindFirst("FullName")?.Value;
        return q.CreatedByDisplayName != null && q.CreatedByDisplayName == fullName;
    }
}