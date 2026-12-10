using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MultiverseCRM.Attributes;
using MultiverseCRM.Data;
using MultiverseCRM.Middleware;
using MultiverseCRM.Models;
using MultiverseCRM.Services;
using MultiverseCRM.ViewModels;

namespace MultiverseCRM.Controllers;

[Authorize]
[RequireModule("financial.view", 2)]
public class PaymentsController : Controller
{
    private readonly AppDbContext _context;
    private readonly INumberSequenceService _numbers;
    private readonly IActivityLogger _activity;

    public PaymentsController(
        AppDbContext context,
        INumberSequenceService numbers,
        IActivityLogger activity)
    {
        _context = context;
        _numbers = numbers;
        _activity = activity;
    }

    private string CurrentUserDisplay =>
        User.FindFirst("FullName")?.Value ?? User.Identity?.Name ?? "System";

    private bool IsSuperAdmin => User.FindFirst("IsSuperAdmin")?.Value == "true";

    private bool Can(string perm) =>
        IsSuperAdmin || User.HasClaim("permission", perm);

    private void SetFlags()
    {
        ViewBag.CanManage = Can("financial.manage");
    }

    // ═══════════════════════ INDEX ═══════════════════════
    [HttpGet]
    [RequirePermission("financial.view")]
    public async Task<IActionResult> Index(
        string? search,
        string mode = "All",
        int page = 1,
        int pageSize = 10)
    {
        pageSize = new[] { 10, 25, 50, 100 }.Contains(pageSize) ? pageSize : 10;

        var query = _context.Payments
            .AsNoTracking()
            .Include(p => p.Invoice)
                .ThenInclude(i => i.Deal)
                    .ThenInclude(d => d.Lead)
            .Include(p => p.Invoice)
                .ThenInclude(i => i.Deal)
                    .ThenInclude(d => d.ProjectEntity)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(search))
        {
            search = search.Trim();
            query = query.Where(p =>
                p.ReceiptNumber.Contains(search) ||
                (p.ReferenceNumber != null && p.ReferenceNumber.Contains(search)) ||
                (p.BankName != null && p.BankName.Contains(search)) ||
                (p.Invoice != null && p.Invoice.InvoiceNumber.Contains(search)) ||
                (p.Invoice != null && p.Invoice.Deal != null && p.Invoice.Deal.Lead != null && p.Invoice.Deal.Lead.FullName.Contains(search)) ||
                (p.Invoice != null && p.Invoice.Deal != null && p.Invoice.Deal.Lead != null && p.Invoice.Deal.Lead.Phone != null && p.Invoice.Deal.Lead.Phone.Contains(search)));
        }

        var allowedModes = new[] { "Cash", "UPI", "Bank Transfer", "Cheque", "Card", "NEFT/RTGS" };
        if (allowedModes.Contains(mode, StringComparer.OrdinalIgnoreCase))
            query = query.Where(p => p.PaymentMode == mode);
        else
            mode = "All";

        var filteredCount = await query.CountAsync();
        var totalPages = Math.Max(1, (int)Math.Ceiling(filteredCount / (double)pageSize));
        page = Math.Clamp(page, 1, totalPages);

        var rows = await query
            .OrderByDescending(p => p.PaymentDate)
            .ThenByDescending(p => p.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        var invoices = await _context.Invoices
            .AsNoTracking()
            .Include(i => i.Deal).ThenInclude(d => d.Lead)
            .OrderByDescending(i => i.CreatedAt)
            .Select(i => new InvoiceDropdownVm
            {
                Id = i.Id,
                Label = $"{i.InvoiceNumber} · {(i.Deal != null && i.Deal.Lead != null ? i.Deal.Lead.FullName : "Customer")} (Due: ₹{i.BalanceDue:N0})",
                GrandTotal = i.GrandTotal,
                AmountPaid = i.AmountPaid,
                BalanceDue = i.BalanceDue,
                CustomerName = i.Deal != null && i.Deal.Lead != null ? i.Deal.Lead.FullName : "Customer",
                CustomerPhone = i.Deal != null && i.Deal.Lead != null ? i.Deal.Lead.Phone : ""
            })
            .ToListAsync();

        var now = DateTime.UtcNow;
        var monthStart = new DateTime(now.Year, now.Month, 1);

        var vm = new PaymentListViewModel
        {
            Payments = rows.Select(p => new PaymentRowVm
            {
                Id = p.Id,
                ReceiptNumber = p.ReceiptNumber,
                InvoiceId = p.InvoiceId,
                InvoiceNumber = p.Invoice?.InvoiceNumber ?? $"INV-{p.InvoiceId}",
                CustomerName = p.Invoice?.Deal?.Lead?.FullName ?? "-",
                CustomerPhone = p.Invoice?.Deal?.Lead?.Phone,
                ProjectName = p.Invoice?.Deal?.ProjectEntity?.Name ?? p.Invoice?.Deal?.Project ?? "-",
                PaymentDate = p.PaymentDate,
                Amount = p.Amount,
                PaymentMode = p.PaymentMode,
                ReferenceNumber = p.ReferenceNumber,
                BankName = p.BankName,
                Notes = p.Notes,
                ReceivedByDisplayName = p.ReceivedByDisplayName,
                InvoiceGrandTotal = p.Invoice?.GrandTotal ?? 0m,
                InvoiceBalanceDue = p.Invoice?.BalanceDue ?? 0m
            }).ToList(),
            Invoices = invoices,
            TotalCount = await _context.Payments.CountAsync(),
            FilteredCount = filteredCount,
            Page = page,
            PageSize = pageSize,
            SearchTerm = search,
            ActiveMode = mode,
            TotalReceived = await _context.Payments.SumAsync(p => (decimal?)p.Amount) ?? 0m,
            ThisMonthReceived = await _context.Payments.Where(p => p.PaymentDate >= monthStart).SumAsync(p => (decimal?)p.Amount) ?? 0m,
            ReceiptCount = await _context.Payments.CountAsync(),
            TotalInvoiceBalanceDue = await _context.Invoices.SumAsync(i => (decimal?)i.BalanceDue) ?? 0m
        };

        SetFlags();
        return View(vm);
    }

    // ═══════════════════════ CREATE / EDIT PAYMENT ═══════════════════════
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequirePermission("financial.manage")]
    public async Task<IActionResult> Save([FromBody] PaymentSaveRequest model)
    {
        if (model == null || model.InvoiceId <= 0)
            return Json(new { ok = false, message = "Please select an Invoice." });

        if (model.Amount <= 0)
            return Json(new { ok = false, message = "Payment amount must be greater than 0." });

        var invoice = await _context.Invoices
            .Include(i => i.Payments)
            .FirstOrDefaultAsync(i => i.Id == model.InvoiceId);

        if (invoice == null)
            return Json(new { ok = false, message = "Selected invoice was not found." });

        Payment payment;
        bool isNew = model.Id <= 0;

        if (isNew)
        {
            var receiptNo = await _numbers.NextAsync("Payment", "RCP");
            payment = new Payment
            {
                InvoiceId = model.InvoiceId,
                ReceiptNumber = receiptNo,
                ReceivedByUserName = User.Identity?.Name,
                ReceivedByDisplayName = CurrentUserDisplay,
                CreatedAt = DateTime.UtcNow
            };
            _context.Payments.Add(payment);
            invoice.Payments.Add(payment);
        }
        else
        {
            payment = invoice.Payments.FirstOrDefault(p => p.Id == model.Id)
                      ?? await _context.Payments.FirstOrDefaultAsync(p => p.Id == model.Id)!;
            if (payment == null)
                return Json(new { ok = false, message = "Payment record not found." });

            // If invoice changed, load old invoice too so we can recalculate both
            if (payment.InvoiceId != model.InvoiceId)
            {
                var oldInvoice = await _context.Invoices
                    .Include(i => i.Payments)
                    .FirstOrDefaultAsync(i => i.Id == payment.InvoiceId);
                payment.InvoiceId = model.InvoiceId;
                if (oldInvoice != null)
                {
                    oldInvoice.Payments.Remove(payment);
                    RecalculateInvoiceTotals(oldInvoice);
                }
                invoice.Payments.Add(payment);
            }
        }

        payment.PaymentDate = model.PaymentDate.Date;
        payment.Amount = Math.Round(model.Amount, 2);
        payment.PaymentMode = string.IsNullOrWhiteSpace(model.PaymentMode) ? "UPI" : model.PaymentMode.Trim();
        payment.ReferenceNumber = string.IsNullOrWhiteSpace(model.ReferenceNumber) ? null : model.ReferenceNumber.Trim();
        payment.BankName = string.IsNullOrWhiteSpace(model.BankName) ? null : model.BankName.Trim();
        payment.Notes = string.IsNullOrWhiteSpace(model.Notes) ? null : model.Notes.Trim();

        RecalculateInvoiceTotals(invoice);
        await _context.SaveChangesAsync();

        await _activity.LogAsync("Payment", isNew ? "Recorded" : "Updated", payment.ReceiptNumber,
            $"₹{payment.Amount:N0} for {invoice.InvoiceNumber}", Url.Action("Index", "Payments"), payment.Id);

        return Json(new
        {
            ok = true,
            id = payment.Id,
            receiptNumber = payment.ReceiptNumber,
            message = isNew
                ? $"Payment receipt {payment.ReceiptNumber} recorded for {invoice.InvoiceNumber}."
                : $"Payment receipt {payment.ReceiptNumber} updated."
        });
    }

    // ═══════════════════════ DELETE PAYMENT ═══════════════════════
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequirePermission("financial.manage")]
    public async Task<IActionResult> Delete(int id)
    {
        var payment = await _context.Payments.FirstOrDefaultAsync(p => p.Id == id);
        if (payment == null)
            return Json(new { ok = false, message = "Payment not found." });

        var invoice = await _context.Invoices
            .Include(i => i.Payments)
            .FirstOrDefaultAsync(i => i.Id == payment.InvoiceId);

        var receiptNo = payment.ReceiptNumber;
        _context.Payments.Remove(payment);

        if (invoice != null)
        {
            invoice.Payments.Remove(payment);
            RecalculateInvoiceTotals(invoice);
        }

        await _context.SaveChangesAsync();

        await _activity.LogAsync("Payment", "Deleted", receiptNo, "", Url.Action("Index", "Payments"), id);
        return Json(new { ok = true, message = $"Receipt {receiptNo} deleted and invoice balance updated." });
    }

    // ═══════════════════════ CSV EXPORT ═══════════════════════
    [HttpGet]
    [RequirePermission("financial.view")]
    public async Task<IActionResult> Export()
    {
        var rows = await _context.Payments
            .AsNoTracking()
            .Include(p => p.Invoice).ThenInclude(i => i.Deal).ThenInclude(d => d.Lead)
            .OrderByDescending(p => p.PaymentDate)
            .ToListAsync();

        var sb = new System.Text.StringBuilder();
        sb.AppendLine("ReceiptNumber,InvoiceNumber,Customer,Phone,PaymentDate,Amount,PaymentMode,ReferenceNumber,BankName,ReceivedBy,Notes");
        foreach (var p in rows)
        {
            string Esc(string? s) => $"\"{(s ?? "").Replace("\"", "\"\"")}\"";
            sb.AppendLine(string.Join(",",
                Esc(p.ReceiptNumber),
                Esc(p.Invoice?.InvoiceNumber),
                Esc(p.Invoice?.Deal?.Lead?.FullName),
                Esc(p.Invoice?.Deal?.Lead?.Phone),
                p.PaymentDate.ToString("yyyy-MM-dd"),
                p.Amount.ToString("0.00"),
                Esc(p.PaymentMode),
                Esc(p.ReferenceNumber),
                Esc(p.BankName),
                Esc(p.ReceivedByDisplayName),
                Esc(p.Notes)
            ));
        }

        var bytes = System.Text.Encoding.UTF8.GetBytes("\uFEFF" + sb);
        return File(bytes, "text/csv", $"payments-{DateTime.UtcNow:yyyyMMdd-HHmm}.csv");
    }

    // ═══════════════════════ HELPER ═══════════════════════
    private static void RecalculateInvoiceTotals(Invoice invoice)
    {
        var totalPaid = invoice.Payments.Sum(p => p.Amount);
        invoice.AmountPaid = Math.Round(totalPaid, 2);
        invoice.BalanceDue = Math.Max(0m, Math.Round(invoice.GrandTotal - invoice.AmountPaid, 2));
        invoice.UpdatedAt = DateTime.UtcNow;

        if (invoice.GrandTotal > 0 && invoice.AmountPaid >= invoice.GrandTotal)
            invoice.Status = "Paid";
        else if (invoice.AmountPaid > 0 && invoice.BalanceDue > 0)
            invoice.Status = "PartiallyPaid";
        else if (invoice.AmountPaid == 0 && invoice.Status is "Paid" or "PartiallyPaid")
            invoice.Status = "Sent";
    }
}