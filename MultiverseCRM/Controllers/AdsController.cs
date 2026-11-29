using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MultiverseCRM.Data;
using MultiverseCRM.Services;
using MultiverseCRM.Services;
using MultiverseCRM.ViewModels.Ads;

namespace MultiverseCRM.Controllers;

[Authorize]
public class AdsController : Controller
{
private readonly AppDbContext _db;
private readonly ILeadSyncJob _syncJob;
private readonly ILogger<AdsController> _logger;

public AdsController(
    AppDbContext db,
    ILeadSyncJob syncJob,
    ILogger<AdsController> logger)
{
    _db = db;
    _syncJob = syncJob;
    _logger = logger;
}
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var weekAgo = DateTime.UtcNow.AddDays(-7);

        var states = await _db.LeadSourceSyncStates
            .AsNoTracking()
            .ToDictionaryAsync(s => s.Source, s => s, ct);

        var sourceGroups = await _db.Leads
            .AsNoTracking()
            .Where(l => l.Source != null && l.Source != "")
            .GroupBy(l => l.Source!)
            .Select(g => new
            {
                Source = g.Key,
                Total = g.Count(),
                ThisWeek = g.Count(l => l.CreatedAt >= weekAgo)
            })
            .ToListAsync(ct);

        var cards = new List<SourceCard>
        {
            new()
            {
                Source = "Google Form",
                Icon = "bi-google",
                Color = "#0F9D58",
                ReportUrl = Url.Action(nameof(GoogleSheet))
            }
        };

        foreach (var c in cards)
        {
            var g = sourceGroups.FirstOrDefault(s => s.Source == c.Source);
            c.TotalLeads = g?.Total ?? 0;
            c.ThisWeekLeads = g?.ThisWeek ?? 0;

            if (states.TryGetValue(c.Source, out var st))
            {
                c.LastSyncAt = st.LastSyncAt;
                c.IsEnabled = st.IsEnabled;
                c.Status = st.LastError != null ? "Error"
                         : st.LastSyncAt.HasValue ? "Active"
                         : "Never synced";
            }
        }

        var vm = new AdsDashboardViewModel
        {
            Sources = cards,
            TotalLeadsFromAds = sourceGroups.Sum(g => g.Total),
            GoogleFormLeads = sourceGroups.FirstOrDefault(s => s.Source == "Google Form")?.Total ?? 0,
            LastGoogleFormSync = states.TryGetValue("Google Form", out var gs) ? gs.LastSyncAt : null,
            GoogleFormSyncStatus = states.TryGetValue("Google Form", out var gs2) && gs2.LastError != null
                ? "Error" : "Active"
        };

        return View(vm);
    }

    [HttpGet]
    public async Task<IActionResult> GoogleSheet(
        string? search, int page = 1, int pageSize = 25, CancellationToken ct = default)
    {
        pageSize = new[] { 10, 25, 50, 100 }.Contains(pageSize) ? pageSize : 25;
        page = Math.Max(1, page);

        var query = _db.Leads.AsNoTracking()
            .Where(l => l.Source == "Google Form");

        if (!string.IsNullOrWhiteSpace(search))
        {
            var q = search.Trim();
            query = query.Where(l =>
                l.FullName.Contains(q) || l.Phone.Contains(q) ||
                (l.Email != null && l.Email.Contains(q)));
        }

        var total = await query.CountAsync(ct);
        var leads = await query
            .OrderByDescending(l => l.CreatedAt)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .ToListAsync(ct);

        var weekAgo = DateTime.UtcNow.AddDays(-7);
        var monthAgo = DateTime.UtcNow.AddDays(-30);
        var state = await _db.LeadSourceSyncStates
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Source == "Google Form", ct);

        var vm = new GoogleSheetReportViewModel
        {
            Source = "Google Form",
            TotalLeads = await _db.Leads.CountAsync(l => l.Source == "Google Form", ct),
            ThisWeek = await _db.Leads.CountAsync(l =>
                l.Source == "Google Form" && l.CreatedAt >= weekAgo, ct),
            ThisMonth = await _db.Leads.CountAsync(l =>
                l.Source == "Google Form" && l.CreatedAt >= monthAgo, ct),
            LastSyncAt = state?.LastSyncAt,
            LastError = state?.LastError,
            Leads = leads,
            Page = page, PageSize = pageSize,
            TotalFiltered = total, Search = search
        };
        return View(vm);
    }

   [HttpPost]
[ValidateAntiForgeryToken]
public async Task<IActionResult> SyncNow(
    string? returnUrl,
    CancellationToken ct)
{
    try
    {
        var result = await _syncJob.RunOnceAsync(ct);

        if (result.AdaptersRun == 0)
        {
            TempData["SyncError"] =
                "No sync adapter executed. Check Google Sheets configuration.";
        }
        else if (result.TotalErrors > 0)
        {
            TempData["SyncError"] =
                $"Sync completed with errors. Fetched: {result.TotalFetched}, " +
                $"Created: {result.TotalCreated}, Skipped: {result.TotalSkipped}, " +
                $"Errors: {result.TotalErrors}. Check sync logs.";
        }
        else
        {
            TempData["SyncSuccess"] =
                $"Sync successful! Fetched: {result.TotalFetched}, " +
                $"Created: {result.TotalCreated}, Skipped: {result.TotalSkipped}.";
        }
    }
    catch (Exception ex)
    {
        _logger.LogError(ex, "Manual Google Sheets sync failed");

        TempData["SyncError"] =
            "Google Sheets sync failed. Check application logs.";
    }

    if (!string.IsNullOrWhiteSpace(returnUrl) &&
        Url.IsLocalUrl(returnUrl))
    {
        return LocalRedirect(returnUrl);
    }

    return RedirectToAction(nameof(Index));
  }

  
}