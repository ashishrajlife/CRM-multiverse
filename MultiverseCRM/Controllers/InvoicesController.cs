using System.Security.Claims;
using System.Text.Json;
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
[RequireModule("Invoices")]
public class InvoicesController : Controller
{
    private const string DefaultTerms =
        "1. Payment is due on or before the due date mentioned on this invoice.\n" +
        "2. Please quote the Invoice Number in all bank/UPI payment references.\n" +
        "3. Applicable GST and statutory charges are included as itemized above.";

    private readonly AppDbContext _context;
    private readonly INumberSequenceService _numbers;
    private readonly IPdfService _pdf;
    private readonly IActivityLogger _activity;
    private readonly ITeamScopeService _teamScope;

public InvoicesController(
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

    private bool IsSuperAdmin => User.FindFirst("IsSuperAdmin")?.Value == "true";

    private bool IsAdminUser =>
    IsSuperAdmin
    || string.Equals(User.FindFirst(ClaimTypes.Role)?.Value, "Admin", StringComparison.OrdinalIgnoreCase)
    || string.Equals(User.FindFirst(ClaimTypes.Role)?.Value, "TenantAdmin", StringComparison.OrdinalIgnoreCase);

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private bool Can(string perm) =>
        IsSuperAdmin || User.HasClaim("permission", perm);

    private void SetFlags()
    {
        ViewBag.CanManage = Can("invoices.manage");
        ViewBag.CanApprove = Can("invoices.approve");
        ViewBag.DefaultTerms = DefaultTerms;
    }

    // ═══════════════════════ INDEX ═══════════════════════
    [HttpGet]
    [RequirePermission("invoices.view")]
    public async Task<IActionResult> Index(
        string? search,
        string status = "All",
        string approvalStatus = "All",
        int page = 1,
        int pageSize = 10)
    {
        pageSize = new[] { 10, 25, 50, 100 }.Contains(pageSize) ? pageSize : 10;

        var query = _context.Invoices
            .AsNoTracking()
            .Include(i => i.Deal).ThenInclude(d => d.Lead)
            .Include(i => i.Deal).ThenInclude(d => d.ProjectEntity)
            .Include(i => i.Items)
            .AsQueryable();

            // ═══ Team scope filter — Manager sirf apni team ka data ═══
            if (!IsAdminUser)
            {
                var visibleUsernames = await _teamScope.GetVisibleUsernamesAsync();
                query = query.Where(i =>
                    i.CreatedByUserName != null && visibleUsernames.Contains(i.CreatedByUserName));
            }    

        if (!string.IsNullOrWhiteSpace(search))
        {
            search = search.Trim();
            query = query.Where(i =>
                i.InvoiceNumber.Contains(search) ||
                (i.Deal != null && i.Deal.Project != null && i.Deal.Project.Contains(search)) ||
                (i.Deal != null && i.Deal.Lead != null && i.Deal.Lead.FullName.Contains(search)) ||
                (i.Deal != null && i.Deal.Lead != null && i.Deal.Lead.Phone != null && i.Deal.Lead.Phone.Contains(search)));
        }

        var allowedStatuses = new[] { "Draft", "Sent", "PartiallyPaid", "Paid", "Overdue", "Cancelled" };
        if (allowedStatuses.Contains(status, StringComparer.OrdinalIgnoreCase))
            query = query.Where(i => i.Status == status);
        else
            status = "All";

        var allowedApprovals = new[] { "Pending", "Approved", "Rejected" };
        if (allowedApprovals.Contains(approvalStatus, StringComparer.OrdinalIgnoreCase))
            query = query.Where(i => i.ApprovalStatus == approvalStatus);
        else
            approvalStatus = "All";

        var filteredCount = await query.CountAsync();
        var totalPages = Math.Max(1, (int)Math.Ceiling(filteredCount / (double)pageSize));
        page = Math.Clamp(page, 1, totalPages);

        var rows = await query
            .OrderByDescending(i => i.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        var deals = await _context.Deals
            .AsNoTracking()
            .Include(d => d.Lead)
            .Include(d => d.ProjectEntity)
            .OrderByDescending(d => d.CreatedAt)
            .Select(d => new DealDropdownVm
            {
                Id = d.Id,
                Label = $"DL-{d.Id:D4} · {(d.Lead != null ? d.Lead.FullName : "No Lead")} — {(d.ProjectEntity != null ? d.ProjectEntity.Name : (d.Project ?? "General"))} (₹{d.Value:N0})"
            })
            .ToListAsync();

        var vm = new InvoiceListViewModel
        {
           Invoices = rows.Select(i => new InvoiceRowVm
            {
                Id = i.Id,
                InvoiceNumber = i.InvoiceNumber,
                DealId = i.DealId,
                DealLabel = i.DealId.HasValue ? $"DL-{i.DealId:D4}" : "Manual",
                CompanyName = i.CompanyName,
                CompanyLogoPath = i.CompanyLogoPath,
                CompanyAddress = i.CompanyAddress,
                CompanyGSTIN = i.CompanyGSTIN,
                CompanyPAN = i.CompanyPAN,
                CompanyEmail = i.CompanyEmail,
                CompanyPhone = i.CompanyPhone,
                CustomerName = i.CustomerName ?? i.Deal?.Lead?.FullName ?? "-",
                CustomerPhone = i.CustomerPhone ?? i.Deal?.Lead?.Phone,
                CustomerEmail = i.CustomerEmail ?? i.Deal?.Lead?.Email,
                CustomerBillingAddress = i.CustomerBillingAddress,
                CustomerGSTIN = i.CustomerGSTIN,
                ProjectName = i.ProjectName ?? i.Deal?.ProjectEntity?.Name ?? i.Deal?.Project ?? "-",
                UnitNumber = i.UnitNumber,
                PropertyType = i.PropertyType,
                BHK = i.BHK,
                AreaSqft = i.AreaSqft,
                Location = i.Location,
                DealReference = i.DealReference,
                InvoiceDate = i.InvoiceDate,
                DueDate = i.DueDate,
                SubTotal = i.SubTotal,
                TaxPercent = i.TaxPercent,
                TaxAmount = i.TaxAmount,
                Discount = i.Discount,
                GrandTotal = i.GrandTotal,
                AmountPaid = i.AmountPaid,
                BalanceDue = i.BalanceDue,
                Status = i.Status,
                ApprovalStatus = i.ApprovalStatus,
                ItemCount = i.Items.Count,
                Notes = i.Notes,
                TermsAndConditions = i.TermsAndConditions,
                IncludedFieldsJson = i.IncludedFieldsJson,
                Items = i.Items.OrderBy(x => x.SortOrder).Select(x => new InvoiceItemInput
                {
                    IsIncluded = true,
                    Description = x.Description,
                    Quantity = x.Quantity,
                    Unit = x.Unit,
                    Rate = x.Rate
                }).ToList()
            }).ToList(),
            Deals = deals,
            TotalCount = await _context.Invoices.CountAsync(),
            FilteredCount = filteredCount,
            Page = page,
            PageSize = pageSize,
            SearchTerm = search,
            ActiveStatus = status,
            ActiveApprovalStatus = approvalStatus,
            TotalBilled = await _context.Invoices.SumAsync(x => (decimal?)x.GrandTotal) ?? 0m,
            TotalCollected = await _context.Invoices.SumAsync(x => (decimal?)x.AmountPaid) ?? 0m,
            TotalBalanceDue = await _context.Invoices.SumAsync(x => (decimal?)x.BalanceDue) ?? 0m,
            OverdueCount = await _context.Invoices.CountAsync(x => x.Status == "Overdue" || (x.BalanceDue > 0 && x.DueDate.HasValue && x.DueDate.Value.Date < DateTime.UtcNow.Date))
        };

        SetFlags();
        return View(vm);
    }

    // ═══════════════════════ DEAL AUTO-POPULATE API ═══════════════════════
    [HttpGet]
    [RequirePermission("invoices.view")]
    public async Task<IActionResult> DealDetails(int id)
    {
        var deal = await _context.Deals
            .AsNoTracking()
            .Include(d => d.Lead)
            .Include(d => d.ProjectEntity)
            .Include(d => d.PropertyEntity)
            .FirstOrDefaultAsync(d => d.Id == id);

        if (deal == null)
            return Json(new { ok = false, message = "Deal not found." });

        // Check if an accepted/approved quotation exists for this deal or lead
        var quote = await _context.Quotations
            .AsNoTracking()
            .Include(q => q.Items)
            .Where(q => q.DealId == deal.Id || (deal.LeadId.HasValue && q.LeadId == deal.LeadId.Value))
            .OrderByDescending(q => q.ApprovalStatus == "Approved")
            .ThenByDescending(q => q.CreatedAt)
            .FirstOrDefaultAsync();

        var items = new List<object>();

        if (quote != null && quote.Items.Any())
        {
            foreach (var qi in quote.Items.OrderBy(x => x.SortOrder))
            {
                items.Add(new
                {
                    isIncluded = true,
                    description = qi.Description,
                    quantity = qi.Quantity,
                    unit = qi.Unit,
                    rate = qi.Rate
                });
            }
        }
        else
        {
            var projName = deal.ProjectEntity?.Name ?? deal.Project ?? "Property Booking";
            var unitStr = deal.PropertyEntity != null ? $" - Unit {deal.PropertyEntity.UnitNumber}" : "";
            var bhkStr = !string.IsNullOrWhiteSpace(deal.BHK) ? $" ({deal.BHK})" : "";
            items.Add(new
            {
                isIncluded = true,
                description = $"{projName}{unitStr}{bhkStr}",
                quantity = 1m,
                unit = "Unit",
                rate = deal.Value > 0 ? deal.Value : (deal.BookingAmount ?? 0m)
            });
        }

        return Json(new
        {
            ok = true,
            dealId = deal.Id,
            quotationId = quote?.Id,
            customerName = deal.Lead?.FullName ?? "Customer",
            customerPhone = deal.Lead?.Phone ?? "",
            customerEmail = deal.Lead?.Email ?? "",
            project = deal.ProjectEntity?.Name ?? deal.Project ?? "",
            unit = deal.PropertyEntity?.UnitNumber ?? "",
            bhk = deal.BHK ?? "",
            areaSqft = deal.AreaSqft?.ToString("0.##") ?? "",
            location = deal.Location ?? deal.City ?? "",
            dealValue = deal.Value,
            receivedAmount = deal.ReceivedAmount ?? deal.BookingAmount ?? 0m,
            taxPercent = quote?.TaxPercent ?? 5m,
            discount = quote?.Discount ?? 0m,
            notes = deal.Notes ?? "",
            items
        });
    }

    // ═══════════════════════ CREATE / UPDATE INVOICE ═══════════════════════
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequirePermission("invoices.manage")]
    public async Task<IActionResult> Save([FromBody] InvoiceSaveRequest model)
    {
        if (model == null)
            return Json(new { ok = false, message = "Invalid request." });

        // Deal optional — agar diya hai to valid hona chahiye
        if (model.DealId.HasValue && model.DealId > 0)
        {
            var dealExists = await _context.Deals.AnyAsync(d => d.Id == model.DealId.Value);
            if (!dealExists)
                return Json(new { ok = false, message = "Selected Deal does not exist." });
        }

        var activeItems = (model.Items ?? new())
            .Where(i => i.IsIncluded && !string.IsNullOrWhiteSpace(i.Description))
            .ToList();

        if (activeItems.Count == 0)
            return Json(new { ok = false, message = "Include at least one checked line item with a description." });

        var fieldSet = (model.IncludedFields ?? new()).ToHashSet(StringComparer.OrdinalIgnoreCase);

        Invoice invoice;
        bool isNew = model.Id <= 0;

        if (isNew)
        {
            var invNumber = await _numbers.NextAsync("Invoice", "INV");
            invoice = new Invoice
            {
                InvoiceNumber = invNumber,
                ApprovalStatus = "Pending",
                CreatedByUserName = User.Identity?.Name,
                CreatedByDisplayName = CurrentUserDisplay,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };
            _context.Invoices.Add(invoice);
        }
        else
        {
            invoice = await _context.Invoices
                .Include(i => i.Items)
                .FirstOrDefaultAsync(i => i.Id == model.Id)!;
            if (invoice == null)
                return Json(new { ok = false, message = "Invoice not found." });

                if (string.Equals(invoice.ApprovalStatus, "Approved",
                StringComparison.OrdinalIgnoreCase))
                {
                    return Json(new
                    {
                        ok = false,
                        message = "Approved invoices cannot be edited."
                    });
                }

            invoice.UpdatedAt = DateTime.UtcNow;
            invoice.Items.Clear();
        }

        invoice.DealId = model.DealId;
        invoice.QuotationId = model.QuotationId;

        // ─── Company snapshot ───
        invoice.CompanyName = Clean(model.CompanyName);
        invoice.CompanyLogoPath = Clean(model.CompanyLogoPath);
        invoice.CompanyAddress = Clean(model.CompanyAddress);
        invoice.CompanyGSTIN = Clean(model.CompanyGSTIN);
        invoice.CompanyPAN = Clean(model.CompanyPAN);
        invoice.CompanyEmail = Clean(model.CompanyEmail);
        invoice.CompanyPhone = Clean(model.CompanyPhone);

        // ─── Customer snapshot ───
        invoice.CustomerName = Clean(model.CustomerName);
        invoice.CustomerPhone = Clean(model.CustomerPhone);
        invoice.CustomerEmail = Clean(model.CustomerEmail);
        invoice.CustomerBillingAddress = Clean(model.CustomerBillingAddress);
        invoice.CustomerGSTIN = Clean(model.CustomerGSTIN);

        // ─── Property snapshot ───
        invoice.ProjectName = Clean(model.ProjectName);
        invoice.UnitNumber = Clean(model.UnitNumber);
        invoice.PropertyType = Clean(model.PropertyType);
        invoice.BHK = Clean(model.BHK);
        invoice.AreaSqft = model.AreaSqft;
        invoice.Location = Clean(model.Location);
        invoice.DealReference = Clean(model.DealReference);

        invoice.InvoiceDate = model.InvoiceDate.Date;
        invoice.DueDate = model.DueDate?.Date;
        invoice.Status = string.IsNullOrWhiteSpace(model.Status) ? "Draft" : model.Status.Trim();
        invoice.Notes = Clean(model.Notes);
        invoice.TermsAndConditions = Clean(model.TermsAndConditions);

        // ─── Items ───
        decimal subTotal = 0m;
        int sortOrder = 0;
        foreach (var item in activeItems)
        {
            var qty = Math.Max(0, item.Quantity);
            var rate = Math.Max(0, item.Rate);
            var amount = Math.Round(qty * rate, 2);
            subTotal += amount;

            invoice.Items.Add(new InvoiceItem
            {
                Description = item.Description.Trim(),
                Quantity = qty,
                Unit = string.IsNullOrWhiteSpace(item.Unit) ? "Unit" : item.Unit.Trim(),
                Rate = rate,
                Amount = amount,
                SortOrder = sortOrder++
            });
        }

        var discount = Math.Min(subTotal, Math.Max(0, model.Discount));
        var taxable = Math.Max(0m, subTotal - discount);
        var taxPercent = Math.Max(0, model.TaxPercent);
        var taxAmount = Math.Round(taxable * taxPercent / 100m, 2);
        var grandTotal = taxable + taxAmount;
        var amountPaid = Math.Max(0, model.AmountPaid);
        var balanceDue = Math.Max(0m, grandTotal - amountPaid);

        invoice.SubTotal = subTotal;
        invoice.Discount = discount;
        invoice.TaxPercent = taxPercent;
        invoice.TaxAmount = taxAmount;
        invoice.GrandTotal = grandTotal;
        invoice.AmountPaid = amountPaid;
        invoice.BalanceDue = balanceDue;

        if (amountPaid >= grandTotal && grandTotal > 0)
            invoice.Status = "Paid";
        else if (amountPaid > 0 && balanceDue > 0 && invoice.Status == "Draft")
            invoice.Status = "PartiallyPaid";

        // ─── Save included fields as JSON ───
        invoice.IncludedFieldsJson = System.Text.Json.JsonSerializer.Serialize(fieldSet.ToArray());

        await _context.SaveChangesAsync();

        var pdfUrl = Url.Action(nameof(Pdf), "Invoices", new { id = invoice.Id });

        await _activity.LogAsync("Invoice", isNew ? "Created" : "Updated", invoice.InvoiceNumber,
            $"₹{invoice.GrandTotal:N0}", pdfUrl, invoice.Id);

        return Json(new
        {
            ok = true,
            id = invoice.Id,
            invoiceNumber = invoice.InvoiceNumber,
            pdfUrl,
            message = isNew ? $"Invoice {invoice.InvoiceNumber} created." : $"Invoice {invoice.InvoiceNumber} updated."
        });
    }

    // ═══════════════════════ PDF VIEW / DOWNLOAD ═══════════════════════
    [HttpGet]
    [RequirePermission("invoices.view")]
    public async Task<IActionResult> Pdf(int id, bool download = false)
    {
        var inv = await _context.Invoices
            .AsNoTracking()
            .Include(i => i.Deal).ThenInclude(d => d.Lead)
            .Include(i => i.Deal).ThenInclude(d => d.ProjectEntity)
            .Include(i => i.Deal).ThenInclude(d => d.PropertyEntity)
            .Include(i => i.Items)
            .FirstOrDefaultAsync(i => i.Id == id);

        if (inv == null)
            return NotFound("Invoice not found.");

        var tenant = await _context.Tenants
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == inv.TenantId);

        if (tenant == null)
            return NotFound("Company profile not found.");

        // Parse included fields from invoice
        InvoicePdfOptions options;
        if (!string.IsNullOrWhiteSpace(inv.IncludedFieldsJson))
        {
            try
            {
                var fields = System.Text.Json.JsonSerializer.Deserialize<string[]>(inv.IncludedFieldsJson);
                options = InvoicePdfOptions.FromFields(fields);
            }
            catch { options = new InvoicePdfOptions(); }
        }
        else
        {
            options = new InvoicePdfOptions();  // all on
        }

        var bytes = _pdf.GenerateInvoicePdf(inv, tenant, options);
        var fileName = $"{inv.InvoiceNumber}.pdf";

        if (download)
            return File(bytes, "application/pdf", fileName);

        Response.Headers["Content-Disposition"] = $"inline; filename=\"{fileName}\"";
        return File(bytes, "application/pdf");
    }
    // ═══════════════════════ APPROVE / STATUS / DELETE ═══════════════════════
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequirePermission("invoices.approve")] 
    public async Task<IActionResult> Approve(int id)
    {
        var inv = await _context.Invoices.FindAsync(id);
        if (inv == null) return Json(new { ok = false, message = "Invoice not found." });

        inv.ApprovalStatus = "Approved";
        inv.ApprovedBy = CurrentUserDisplay;
        inv.ApprovedAt = DateTime.UtcNow;
        if (inv.Status == "Draft") inv.Status = "Sent";
        inv.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        await _activity.LogAsync("Invoice", "Approved", inv.InvoiceNumber, $"₹{inv.GrandTotal:N0}", null, inv.Id);
        return Json(new { ok = true, message = $"Invoice {inv.InvoiceNumber} approved." });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
  [RequirePermission("invoices.manage")]
    public async Task<IActionResult> Delete(int id)
    {
        var inv = await _context.Invoices.FindAsync(id);
        if (string.Equals(inv.ApprovalStatus, "Approved",
        StringComparison.OrdinalIgnoreCase))
        {
            return Json(new
            {
                ok = false,
                message = "Approved invoices cannot be deleted."
            });
        }
        if (inv == null) return Json(new { ok = false, message = "Invoice not found." });

        var number = inv.InvoiceNumber;
        _context.Invoices.Remove(inv);
        await _context.SaveChangesAsync();

        await _activity.LogAsync("Invoice", "Deleted", number, "", null, id);
        return Json(new { ok = true, message = $"Invoice {number} deleted." });
    }

    [HttpGet]
    [RequirePermission("invoices.view")]
    public async Task<IActionResult> Export()
    {
        var rows = await _context.Invoices
            .AsNoTracking()
            .Include(i => i.Deal).ThenInclude(d => d.Lead)
            .OrderByDescending(i => i.CreatedAt)
            .ToListAsync();

        var sb = new System.Text.StringBuilder();
        sb.AppendLine("InvoiceNumber,DealId,Customer,Phone,InvoiceDate,DueDate,SubTotal,TaxPercent,TaxAmount,Discount,GrandTotal,AmountPaid,BalanceDue,Status,ApprovalStatus");
        foreach (var i in rows)
        {
            string Esc(string? s) => $"\"{(s ?? "").Replace("\"", "\"\"")}\"";
            sb.AppendLine(string.Join(",",
                Esc(i.InvoiceNumber),
                i.DealId,
                Esc(i.Deal?.Lead?.FullName),
                Esc(i.Deal?.Lead?.Phone),
                i.InvoiceDate.ToString("yyyy-MM-dd"),
                i.DueDate?.ToString("yyyy-MM-dd") ?? "",
                i.SubTotal.ToString("0.00"),
                i.TaxPercent.ToString("0.00"),
                i.TaxAmount.ToString("0.00"),
                i.Discount.ToString("0.00"),
                i.GrandTotal.ToString("0.00"),
                i.AmountPaid.ToString("0.00"),
                i.BalanceDue.ToString("0.00"),
                Esc(i.Status),
                Esc(i.ApprovalStatus)
            ));
        }

        var bytes = System.Text.Encoding.UTF8.GetBytes("\uFEFF" + sb);
        return File(bytes, "text/csv", $"invoices-{DateTime.UtcNow:yyyyMMdd-HHmm}.csv");
    }
}