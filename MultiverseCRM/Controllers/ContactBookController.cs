using System.Globalization;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MultiverseCRM.Data;
using MultiverseCRM.Models;
using MultiverseCRM.Services;

namespace MultiverseCRM.Controllers;

[Authorize]
public class ContactBookController : Controller
{
    private const string FeatureKey = "CallBook";
    private const int MaxExportRows = 25000;

    private static readonly HashSet<string> AllowedDirections = new(StringComparer.OrdinalIgnoreCase)
    {
        "Outbound", "Inbound"
    };

    private static readonly HashSet<string> AllowedOutcomes = new(StringComparer.OrdinalIgnoreCase)
    {
        "Connected", "NoAnswer", "Busy", "Voicemail", "FollowUpScheduled", "WrongNumber", "FailedToDial"
    };

    private readonly AppDbContext _db;
    private readonly IAccessService _access;
    private readonly ILogger<ContactBookController> _logger;

    public ContactBookController(
        AppDbContext db,
        IAccessService access,
        ILogger<ContactBookController> logger)
    {
        _db = db;
        _access = access;
        _logger = logger;
    }

    private int GetTenantId()
    {
        var raw = User.FindFirst("TenantId")?.Value;
        return int.TryParse(raw, out var id) ? id : 0;
    }

    private async Task<(bool Allowed, int TenantId)> AuthorizeModuleAsync()
    {
        var access = await _access.GetAsync();
        if (access.IsSuperAdmin) return (false, 0);
        if (!access.Can(FeatureKey)) return (false, 0);

        var tenantId = GetTenantId();
        return (tenantId > 0, tenantId);
    }

    [HttpGet]
    public async Task<IActionResult> Index(
        string? q,
        string? status,
        string? calledFilter,
        int page = 1,
        int pageSize = 25)
    {
        var (allowed, tenantId) = await AuthorizeModuleAsync();
        if (!allowed)
        {
            TempData["Toast"] = "Contact Book is not enabled on your current plan.";
            TempData["ToastTone"] = "error";
            return RedirectToAction("Index", "Home");
        }

        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 10, 100);

        var leadsQuery = _db.Leads
            .AsNoTracking()
            .Where(l => l.TenantId == tenantId && !l.Duplicate);

        if (!string.IsNullOrWhiteSpace(status))
        {
            var trimmedStatus = status.Trim();
            leadsQuery = leadsQuery.Where(l => l.Status == trimmedStatus);
        }

        var callAgg = _db.CallLogs
            .AsNoTracking()
            .Where(c => c.TenantId == tenantId)
            .GroupBy(c => c.LeadId)
            .Select(g => new
            {
                LeadId = g.Key,
                CallCount = (int?)g.Count(),
                TotalSeconds = (int?)g.Sum(x => x.DurationSeconds),
                LastCalledAt = (DateTime?)g.Max(x => x.StartedAtUtc)
            });

        var joined = from l in leadsQuery
                     join a in callAgg on l.Id equals a.LeadId into aggGroup
                     from a in aggGroup.DefaultIfEmpty()
                     select new ContactBookRowVm
                     {
                         LeadId = l.Id,
                         FullName = l.FullName,
                         Phone = l.Phone,
                         AltPhone = l.AltPhone,
                         Email = l.Email,
                         Status = l.Status,
                         Project = l.Project,
                         LatestRemark = l.LatestRemark,
                         CallCount = a.CallCount ?? 0,
                         TotalSeconds = a.TotalSeconds ?? 0,
                         LastCalledAtUtc = a.LastCalledAt
                     };

        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim().ToLowerInvariant();
            var digits = new string(term.Where(char.IsDigit).ToArray());

            joined = joined.Where(x =>
                x.FullName.ToLower().Contains(term) ||
                (x.Project != null && x.Project.ToLower().Contains(term)) ||
                (x.Email != null && x.Email.ToLower().Contains(term)) ||
                x.Phone.Contains(term) ||
                (x.AltPhone != null && x.AltPhone.Contains(term)) ||
                (!string.IsNullOrEmpty(digits) &&
                    (x.Phone.Contains(digits) || (x.AltPhone != null && x.AltPhone.Contains(digits)))));
        }

        if (string.Equals(calledFilter, "called", StringComparison.OrdinalIgnoreCase))
            joined = joined.Where(x => x.CallCount > 0);
        else if (string.Equals(calledFilter, "never", StringComparison.OrdinalIgnoreCase))
            joined = joined.Where(x => x.CallCount == 0);

        var totalCount = await joined.CountAsync();

        var items = await joined
            .OrderByDescending(x => x.LastCalledAtUtc.HasValue)
            .ThenByDescending(x => x.LastCalledAtUtc)
            .ThenBy(x => x.FullName)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        var tenantCalls = _db.CallLogs
            .AsNoTracking()
            .Where(c => c.TenantId == tenantId);

        var totalCalls = await tenantCalls.CountAsync();
        var totalSeconds = await tenantCalls.SumAsync(c => (int?)c.DurationSeconds) ?? 0;
        var connectedCalls = await tenantCalls.CountAsync(c => c.Outcome == "Connected");
        var totalContacts = await _db.Leads
            .AsNoTracking()
            .CountAsync(l => l.TenantId == tenantId && !l.Duplicate);

        var vm = new ContactBookIndexVm
        {
            Query = q,
            Status = status,
            CalledFilter = calledFilter,
            Page = page,
            PageSize = pageSize,
            TotalCount = totalCount,
            TotalContacts = totalContacts,
            TotalCalls = totalCalls,
            TotalMinutes = Math.Round(totalSeconds / 60.0, 1),
            ConnectedRate = totalCalls == 0 ? 0 : Math.Round(connectedCalls * 100.0 / totalCalls, 1),
            Contacts = items
        };

        ViewData["Title"] = "Contact Book";
        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> LogCall([FromBody] LogCallRequest? req)
    {
        var (allowed, tenantId) = await AuthorizeModuleAsync();
        if (!allowed)
            return Forbid();

        if (req == null || req.LeadId <= 0)
            return BadRequest(new { message = "Invalid call log request." });

        var lead = await _db.Leads
            .FirstOrDefaultAsync(l => l.Id == req.LeadId && l.TenantId == tenantId);
        if (lead == null)
            return NotFound(new { message = "Contact not found." });

        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? User.FindFirstValue("UserId")
            ?? User.Identity?.Name
            ?? "unknown";

        var callerName = User.FindFirst("FullName")?.Value
            ?? User.Identity?.Name
            ?? "User";

        var phone = string.IsNullOrWhiteSpace(req.PhoneDialed) ? lead.Phone : req.PhoneDialed.Trim();
        if (phone.Length > 32) phone = phone[..32];

        var direction = !string.IsNullOrWhiteSpace(req.Direction) && AllowedDirections.Contains(req.Direction.Trim())
            ? NormalizeDirection(req.Direction.Trim())
            : "Outbound";

        var outcome = !string.IsNullOrWhiteSpace(req.Outcome) && AllowedOutcomes.Contains(req.Outcome.Trim())
            ? NormalizeOutcome(req.Outcome.Trim())
            : "Connected";

        DateTime? followUpDueIst = null;
        if (string.Equals(outcome, "FollowUpScheduled", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(req.FollowUpDueAtIst) ||
                !DateTime.TryParse(req.FollowUpDueAtIst, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedIst))
            {
                return BadRequest(new { message = "Follow-up date & time is required." });
            }
            followUpDueIst = parsedIst;
        }

        var nowUtc = DateTime.UtcNow;

        DateTime startedUtc;
        if (req.StartedAtUtc.HasValue)
        {
            var dt = req.StartedAtUtc.Value;
            startedUtc = dt.Kind == DateTimeKind.Utc ? dt : dt.ToUniversalTime();
            if (startedUtc > nowUtc.AddMinutes(1) || startedUtc < nowUtc.AddHours(-6))
                startedUtc = nowUtc;
        }
        else
        {
            startedUtc = nowUtc;
        }

        // Server-derived talk time only when Connected; never editable/trusted from client
        var duration = string.Equals(outcome, "Connected", StringComparison.OrdinalIgnoreCase)
            ? Math.Clamp((int)(nowUtc - startedUtc).TotalSeconds, 0, 86400)
            : 0;

        var notes = string.IsNullOrWhiteSpace(req.Notes) ? null : req.Notes.Trim();
        if (notes is { Length: > 1000 }) notes = notes[..1000];

        var log = new CallLog
        {
            TenantId = tenantId,
            LeadId = lead.Id,
            UserId = userId.Length > 128 ? userId[..128] : userId,
            CallerName = callerName.Length > 120 ? callerName[..120] : callerName,
            PhoneDialed = phone,
            Direction = direction,
            Outcome = outcome,
            DurationSeconds = duration,
            Notes = notes,
            NextFollowUpAt = followUpDueIst.HasValue ? IstTime.IstToUtc(followUpDueIst.Value) : null,
            StartedAtUtc = startedUtc,
            CreatedAtUtc = nowUtc
        };

        _db.CallLogs.Add(log);

        lead.UpdatedAt = nowUtc;
        lead.FollowUps += 1;

        if (!string.IsNullOrWhiteSpace(notes))
        {
            lead.LatestRemark = notes;
            lead.RemarkDate = nowUtc;
            lead.RemarkAssignedTo = callerName;
        }

       if (string.Equals(outcome, "FollowUpScheduled", StringComparison.OrdinalIgnoreCase) && followUpDueIst.HasValue)
        {
            var fuRemark = notes ?? $"Follow-up scheduled on {followUpDueIst.Value:dd MMM yyyy, hh:mm tt}";
            var assignedTo = lead.Staff ?? callerName;

            var existingPending = await _db.FollowUps
                .FirstOrDefaultAsync(f => f.LeadId == lead.Id && f.Status == FollowUpStatus.Pending);

            if (existingPending != null)
            {
                existingPending.DueDate = followUpDueIst.Value;
                existingPending.Remark = fuRemark;
                existingPending.AssignedTo = assignedTo;
                existingPending.UpdatedAt = nowUtc;
            }
            else
            {
                _db.FollowUps.Add(new FollowUp
                {
                    LeadId = lead.Id,
                    DueDate = followUpDueIst.Value,
                    Remark = fuRemark,
                    AssignedTo = assignedTo,
                    Status = FollowUpStatus.Pending,
                    CreatedAt = nowUtc,
                    CreatedBy = callerName
                });
            }

            lead.RemarkDate = followUpDueIst.Value;
            lead.LatestRemark = fuRemark;
            lead.RemarkAssignedTo = assignedTo;
        }

        if (string.Equals(lead.Status, LeadStatus.FreshLead, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(outcome, "FailedToDial", StringComparison.OrdinalIgnoreCase)
            && (string.Equals(outcome, "Connected", StringComparison.OrdinalIgnoreCase)
                || string.Equals(outcome, "FollowUpScheduled", StringComparison.OrdinalIgnoreCase)))
        {
            lead.Status = LeadStatus.Contacted;
        }

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException ex)
        {
            _logger.LogError(ex, "Failed to save CallLog for TenantId={TenantId}, LeadId={LeadId}", tenantId, lead.Id);
            return StatusCode(500, new { message = "Could not save call log." });
        }

        return Ok(new
        {
            ok = true,
            id = log.Id,
            durationSeconds = log.DurationSeconds,
            leadStatus = lead.Status
        });
    }

    [HttpGet]
    public async Task<IActionResult> History(int leadId)
    {
        var (allowed, tenantId) = await AuthorizeModuleAsync();
        if (!allowed)
            return Forbid();

        if (leadId <= 0)
            return BadRequest(new { message = "Invalid lead id." });

        var exists = await _db.Leads
            .AsNoTracking()
            .AnyAsync(l => l.Id == leadId && l.TenantId == tenantId);
        if (!exists)
            return NotFound(new { message = "Contact not found." });

        var logs = await _db.CallLogs
            .AsNoTracking()
            .Where(c => c.TenantId == tenantId && c.LeadId == leadId)
            .OrderByDescending(c => c.StartedAtUtc)
            .Take(50)
            .Select(c => new
            {
                c.Id,
                c.CallerName,
                c.PhoneDialed,
                c.Direction,
                c.Outcome,
                c.DurationSeconds,
                c.Notes,
                StartedAtUtc = c.StartedAtUtc
            })
            .ToListAsync();

        var result = logs.Select(c => new
        {
            c.Id,
            c.CallerName,
            c.PhoneDialed,
            c.Direction,
            c.Outcome,
            c.DurationSeconds,
            c.Notes,
            StartedAtIst = IstTime.ToIst(c.StartedAtUtc).ToString("dd MMM yyyy, hh:mm tt", CultureInfo.InvariantCulture)
        });

        return Json(result);
    }

    [HttpGet]
    public async Task<IActionResult> Reports(DateTime? fromDate, DateTime? toDate)
    {
        var (allowed, tenantId) = await AuthorizeModuleAsync();
        if (!allowed)
        {
            TempData["Toast"] = "Contact Book is not enabled on your current plan.";
            TempData["ToastTone"] = "error";
            return RedirectToAction("Index", "Home");
        }

        var (fromIst, toIst, fromUtc, toUtc) = NormalizeIstRange(fromDate, toDate);

        var logs = _db.CallLogs
            .AsNoTracking()
            .Where(c => c.TenantId == tenantId && c.StartedAtUtc >= fromUtc && c.StartedAtUtc < toUtc);

        var totalCalls = await logs.CountAsync();
        var totalSeconds = await logs.SumAsync(c => (int?)c.DurationSeconds) ?? 0;
        var connectedCalls = await logs.CountAsync(c => c.Outcome == "Connected");

        var byUser = await logs
            .GroupBy(c => new { c.UserId, c.CallerName })
            .Select(g => new CallUserReportRowVm
            {
                UserId = g.Key.UserId,
                CallerName = g.Key.CallerName,
                TotalCalls = g.Count(),
                ConnectedCalls = g.Count(x => x.Outcome == "Connected"),
                TotalSeconds = g.Sum(x => x.DurationSeconds)
            })
            .OrderByDescending(x => x.TotalSeconds)
            .ThenByDescending(x => x.TotalCalls)
            .ToListAsync();

        var vm = new CallReportVm
        {
            FromDate = fromIst,
            ToDate = toIst,
            TotalCalls = totalCalls,
            TotalMinutes = Math.Round(totalSeconds / 60.0, 1),
            ConnectedRate = totalCalls == 0 ? 0 : Math.Round(connectedCalls * 100.0 / totalCalls, 1),
            ByUser = byUser
        };

        ViewData["Title"] = "Call Reports";
        return View(vm);
    }

    [HttpGet]
    public async Task<IActionResult> ExportCsv(DateTime? fromDate, DateTime? toDate)
    {
        var (allowed, tenantId) = await AuthorizeModuleAsync();
        if (!allowed)
            return Forbid();

        var (fromIst, toIst, fromUtc, toUtc) = NormalizeIstRange(fromDate, toDate);

        var rows = await _db.CallLogs
            .AsNoTracking()
            .Where(c => c.TenantId == tenantId && c.StartedAtUtc >= fromUtc && c.StartedAtUtc < toUtc)
            .OrderByDescending(c => c.StartedAtUtc)
            .Take(MaxExportRows)
            .Select(c => new
            {
                c.StartedAtUtc,
                c.CallerName,
                LeadName = c.Lead != null ? c.Lead.FullName : null,
                c.PhoneDialed,
                c.Direction,
                c.Outcome,
                c.DurationSeconds,
                c.Notes
            })
            .ToListAsync();

        var sb = new StringBuilder();
        sb.AppendLine("DateIst,Caller,LeadName,Phone,Direction,Outcome,DurationSeconds,DurationMinutes,Notes");

        foreach (var r in rows)
        {
            var mins = (r.DurationSeconds / 60.0).ToString("0.0", CultureInfo.InvariantCulture);
            var dt = IstTime.ToIst(r.StartedAtUtc).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            sb.AppendLine(string.Join(",",
                Csv(dt),
                Csv(r.CallerName),
                Csv(r.LeadName),
                Csv(r.PhoneDialed),
                Csv(r.Direction),
                Csv(r.Outcome),
                r.DurationSeconds.ToString(CultureInfo.InvariantCulture),
                mins,
                Csv(r.Notes)));
        }

        var bomAndCsv = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
        return File(bomAndCsv, "text/csv; charset=utf-8", $"call-report-{fromIst:yyyyMMdd}-{toIst:yyyyMMdd}.csv");
    }

    private static (DateTime FromIst, DateTime ToIst, DateTime FromUtc, DateTime ToUtc) NormalizeIstRange(
        DateTime? fromDate,
        DateTime? toDate)
    {
        var nowIst = IstTime.ToIst(DateTime.UtcNow).Date;
        var fromIst = (fromDate ?? nowIst.AddDays(-6)).Date;
        var toIst = (toDate ?? nowIst).Date;

        if (fromIst > toIst)
            (fromIst, toIst) = (toIst, fromIst);

        if ((toIst - fromIst).TotalDays > 366)
            fromIst = toIst.AddDays(-366);

        var fromUtc = IstTime.IstToUtc(fromIst);
        var toUtc = IstTime.IstToUtc(toIst.AddDays(1));
        return (fromIst, toIst, fromUtc, toUtc);
    }

    private static string NormalizeDirection(string value) =>
        string.Equals(value, "Inbound", StringComparison.OrdinalIgnoreCase) ? "Inbound" : "Outbound";

    private static string NormalizeOutcome(string value) =>
        AllowedOutcomes.FirstOrDefault(o => string.Equals(o, value, StringComparison.OrdinalIgnoreCase)) ?? "Connected";

    private static string Csv(string? s)
    {
        var val = s ?? string.Empty;
        if (val.Length > 0 && (val[0] == '=' || val[0] == '+' || val[0] == '-' || val[0] == '@' || val[0] == '\t' || val[0] == '\r'))
            val = "'" + val;

        return "\"" + val.Replace("\"", "\"\"") + "\"";
    }
}

public sealed class ContactBookIndexVm
{
    public string? Query { get; set; }
    public string? Status { get; set; }
    public string? CalledFilter { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
    public int TotalCount { get; set; }
    public int TotalContacts { get; set; }
    public int TotalCalls { get; set; }
    public double TotalMinutes { get; set; }
    public double ConnectedRate { get; set; }
    public List<ContactBookRowVm> Contacts { get; set; } = new();
}

public sealed class ContactBookRowVm
{
    public int LeadId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public string? AltPhone { get; set; }
    public string? Email { get; set; }
    public string Status { get; set; } = string.Empty;
    public string? Project { get; set; }
    public string? LatestRemark { get; set; }
    public int CallCount { get; set; }
    public int TotalSeconds { get; set; }
    public DateTime? LastCalledAtUtc { get; set; }
}

public sealed class LogCallRequest
{
    public int LeadId { get; set; }
    public string? PhoneDialed { get; set; }
    public string? Direction { get; set; }
    public string? Outcome { get; set; }
    public int DurationSeconds { get; set; }
    public string? Notes { get; set; }
    public DateTime? StartedAtUtc { get; set; }
    public string? FollowUpDueAtIst { get; set; }
}

public sealed class CallReportVm
{
    public DateTime FromDate { get; set; }
    public DateTime ToDate { get; set; }
    public int TotalCalls { get; set; }
    public double TotalMinutes { get; set; }
    public double ConnectedRate { get; set; }
    public List<CallUserReportRowVm> ByUser { get; set; } = new();
}

public sealed class CallUserReportRowVm
{
    public string UserId { get; set; } = string.Empty;
    public string CallerName { get; set; } = string.Empty;
    public int TotalCalls { get; set; }
    public int ConnectedCalls { get; set; }
    public int TotalSeconds { get; set; }
}