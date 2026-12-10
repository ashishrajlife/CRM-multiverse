using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MultiverseCRM.Data;
using MultiverseCRM.Models;
using MultiverseCRM.Services;

namespace MultiverseCRM.Controllers;

[Authorize]
public class AdsController : Controller
{
    private readonly AppDbContext _db;
    private readonly ITenantProvider _tenant;
    private readonly IPlanFeatureService _planFeatures;

    public AdsController(AppDbContext db, ITenantProvider tenant, IPlanFeatureService planFeatures)
    {
        _db = db;
        _tenant = tenant;
        _planFeatures = planFeatures;
    }

    public sealed class AdRowVm
    {
        public int Id { get; set; }
        public string AdName { get; set; } = string.Empty;
        public string Platform { get; set; } = string.Empty;
        public string? AdSetName { get; set; }
        public string? ExternalAdId { get; set; }
        public string? AccountName { get; set; }
        public int? AdAccountId { get; set; }
        public int? ProjectId { get; set; }
        public string ProjectName { get; set; } = "All Projects";
        public string Status { get; set; } = "Active";
        public decimal DailyBudget { get; set; }
        public decimal TotalSpend { get; set; }
        public int Impressions { get; set; }
        public int Clicks { get; set; }
        public int LeadsCount { get; set; }
        public int SiteVisitsCount { get; set; }
        public decimal Ctr => Impressions > 0 ? Math.Round((Clicks * 100m) / Impressions, 2) : 0m;
        public decimal CostPerLead => LeadsCount > 0 ? Math.Round(TotalSpend / LeadsCount, 0) : 0m;
        public string? CreativeUrl { get; set; }
        public string? Notes { get; set; }
        public DateTime? StartDate { get; set; }
        public DateTime? EndDate { get; set; }
    }

    public sealed class AdsDashboardVm
    {
        public string TenantName { get; set; } = "Workspace";
        public string ActiveTab { get; set; } = "ads";
        public string? PlatformFilter { get; set; }
        public string? StatusFilter { get; set; }
        public string? Search { get; set; }
        public int Page { get; set; } = 1;
        public int PageSize { get; set; } = 10;
        public int TotalCount { get; set; }

        public int ActiveAdsCount { get; set; }
        public decimal TotalSpend { get; set; }
        public int TotalLeads { get; set; }
        public int TotalSiteVisits { get; set; }
        public decimal AvgCpl { get; set; }

        public List<AdRowVm> Ads { get; set; } = new();
        public List<AdAccount> Accounts { get; set; } = new();
        public List<Project> Projects { get; set; } = new();
    }

    private async Task<bool> EnsureAdsEnabledAsync()
    {
        if (!_tenant.HasTenant) return false;
        var features = await _planFeatures.GetFeaturesAsync();
        return features.TryGetValue("Ads", out var enabled) && enabled;
    }

    [HttpGet]
    public async Task<IActionResult> Index(
        string tab = "ads",
        string? platform = null,
        string? status = null,
        string? search = null,
        int page = 1,
        int pageSize = 10)
    {
        if (!await EnsureAdsEnabledAsync())
        {
            TempData["Error"] = "Ads module is not enabled for your current plan.";
            return RedirectToAction("Index", "Dashboard");
        }

        page = Math.Max(1, page);
        pageSize = pageSize is 10 or 25 or 50 or 100 ? pageSize : 10;
        tab = tab is "ads" or "accounts" ? tab : "ads";

        var tenantEntity = await _db.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == _tenant.TenantId);

        var accounts = await _db.AdAccounts
            .AsNoTracking()
            .OrderByDescending(a => a.IsActive)
            .ThenBy(a => a.AccountName)
            .ToListAsync();

        var projects = await _db.Projects
            .AsNoTracking()
            .OrderBy(p => p.Name)
            .ToListAsync();

        var allAds = await _db.AdItems
            .AsNoTracking()
            .Include(a => a.AdAccount)
            .Include(a => a.Project)
            .OrderByDescending(a => a.CreatedAt)
            .ToListAsync();

        var tenantLeads = await _db.Leads
            .AsNoTracking()
            .Select(l => new { l.AdId, l.AdSet, l.ProjectId, l.SiteVisitCompleted })
            .ToListAsync();

        var rows = allAds.Select(a =>
        {
            var matchedLeads = tenantLeads.Where(l =>
                (!string.IsNullOrWhiteSpace(a.ExternalAdId) &&
                 string.Equals(l.AdId?.Trim(), a.ExternalAdId.Trim(), StringComparison.OrdinalIgnoreCase))
                || (string.IsNullOrWhiteSpace(a.ExternalAdId) &&
                    !string.IsNullOrWhiteSpace(a.AdSetName) &&
                    string.Equals(l.AdSet?.Trim(), a.AdSetName.Trim(), StringComparison.OrdinalIgnoreCase))
                || (string.IsNullOrWhiteSpace(a.ExternalAdId) &&
                    string.IsNullOrWhiteSpace(a.AdSetName) &&
                    a.ProjectId.HasValue &&
                    l.ProjectId == a.ProjectId.Value)
            ).ToList();

            return new AdRowVm
            {
                Id = a.Id,
                AdName = a.AdName,
                Platform = a.Platform,
                AdSetName = a.AdSetName,
                ExternalAdId = a.ExternalAdId,
                AdAccountId = a.AdAccountId,
                AccountName = a.AdAccount?.AccountName,
                ProjectId = a.ProjectId,
                ProjectName = a.Project?.Name ?? "All Projects",
                Status = a.Status,
                DailyBudget = a.DailyBudget,
                TotalSpend = a.TotalSpend,
                Impressions = a.Impressions,
                Clicks = a.Clicks,
                LeadsCount = matchedLeads.Count,
                SiteVisitsCount = matchedLeads.Count(x => x.SiteVisitCompleted),
                CreativeUrl = a.CreativeUrl,
                Notes = a.Notes,
                StartDate = a.StartDate,
                EndDate = a.EndDate
            };
        }).ToList();

        var totalSpend = rows.Sum(r => r.TotalSpend);
        var totalLeads = rows.Sum(r => r.LeadsCount);

        var filtered = rows.AsEnumerable();
        if (!string.IsNullOrWhiteSpace(platform) && platform != "All")
            filtered = filtered.Where(r => string.Equals(r.Platform, platform, StringComparison.OrdinalIgnoreCase));

        if (!string.IsNullOrWhiteSpace(status) && status != "All")
            filtered = filtered.Where(r => string.Equals(r.Status, status, StringComparison.OrdinalIgnoreCase));

        if (!string.IsNullOrWhiteSpace(search))
        {
            var q = search.Trim();
            filtered = filtered.Where(r =>
                r.AdName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                (r.AdSetName?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (r.ExternalAdId?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false) ||
                r.ProjectName.Contains(q, StringComparison.OrdinalIgnoreCase));
        }

        var filteredList = filtered.ToList();
        var totalCount = filteredList.Count;
        var pagedAds = filteredList
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToList();

        var vm = new AdsDashboardVm
        {
            TenantName = tenantEntity?.Name ?? User.FindFirst("TenantName")?.Value ?? "Workspace",
            ActiveTab = tab,
            PlatformFilter = platform,
            StatusFilter = status,
            Search = search,
            Page = page,
            PageSize = pageSize,
            TotalCount = totalCount,
            ActiveAdsCount = rows.Count(r => string.Equals(r.Status, "Active", StringComparison.OrdinalIgnoreCase)),
            TotalSpend = totalSpend,
            TotalLeads = totalLeads,
            TotalSiteVisits = rows.Sum(r => r.SiteVisitsCount),
            AvgCpl = totalLeads > 0 ? Math.Round(totalSpend / totalLeads, 0) : 0m,
            Ads = pagedAds,
            Accounts = accounts,
            Projects = projects
        };

        return View(vm);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateAccount(string accountName, string platform, string? externalAccountId, string? currency)
    {
        if (!await EnsureAdsEnabledAsync()) return Forbid();
        if (string.IsNullOrWhiteSpace(accountName))
        {
            TempData["Error"] = "Ad account name is required.";
            return RedirectToAction(nameof(Index), new { tab = "accounts" });
        }

        _db.AdAccounts.Add(new AdAccount
        {
            AccountName = accountName.Trim(),
            Platform = string.IsNullOrWhiteSpace(platform) ? "Meta Ads" : platform.Trim(),
            ExternalAccountId = externalAccountId?.Trim(),
            Currency = string.IsNullOrWhiteSpace(currency) ? "INR" : currency.Trim().ToUpperInvariant(),
            IsActive = true,
            LastSyncedAt = DateTime.UtcNow
        });

        await _db.SaveChangesAsync();
        TempData["Success"] = "Ad account added.";
        return RedirectToAction(nameof(Index), new { tab = "accounts" });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleAccountStatus(int id)
    {
        if (!await EnsureAdsEnabledAsync()) return Forbid();
        var acc = await _db.AdAccounts.FirstOrDefaultAsync(a => a.Id == id);
        if (acc == null) return NotFound();

        acc.IsActive = !acc.IsActive;
        acc.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        TempData["Success"] = $"Ad account {(acc.IsActive ? "activated" : "paused")}.";
        return RedirectToAction(nameof(Index), new { tab = "accounts" });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteAccount(int id)
    {
        if (!await EnsureAdsEnabledAsync()) return Forbid();
        var acc = await _db.AdAccounts.FirstOrDefaultAsync(a => a.Id == id);
        if (acc == null) return NotFound();

        _db.AdAccounts.Remove(acc);
        await _db.SaveChangesAsync();

        TempData["Success"] = "Ad account removed.";
        return RedirectToAction(nameof(Index), new { tab = "accounts" });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveAd(
        int? id,
        string adName,
        string platform,
        string? adSetName,
        string? externalAdId,
        int? adAccountId,
        int? projectId,
        string? status,
        decimal dailyBudget,
        decimal totalSpend,
        int impressions,
        int clicks,
        string? creativeUrl,
        string? notes,
        DateTime? startDate,
        DateTime? endDate)
    {
        if (!await EnsureAdsEnabledAsync()) return Forbid();
        if (string.IsNullOrWhiteSpace(adName))
        {
            TempData["Error"] = "Ad name is required.";
            return RedirectToAction(nameof(Index));
        }

        if (id.HasValue && id.Value > 0)
        {
            var ad = await _db.AdItems.FirstOrDefaultAsync(a => a.Id == id.Value);
            if (ad == null) return NotFound();

            ad.AdName = adName.Trim();
            ad.Platform = string.IsNullOrWhiteSpace(platform) ? "Meta Ads" : platform.Trim();
            ad.AdSetName = adSetName?.Trim();
            ad.ExternalAdId = externalAdId?.Trim();
            ad.AdAccountId = adAccountId;
            ad.ProjectId = projectId;
            ad.Status = string.IsNullOrWhiteSpace(status) ? "Active" : status.Trim();
            ad.DailyBudget = Math.Max(0, dailyBudget);
            ad.TotalSpend = Math.Max(0, totalSpend);
            ad.Impressions = Math.Max(0, impressions);
            ad.Clicks = Math.Max(0, clicks);
            ad.CreativeUrl = creativeUrl?.Trim();
            ad.Notes = notes?.Trim();
            ad.StartDate = startDate;
            ad.EndDate = endDate;
            ad.UpdatedAt = DateTime.UtcNow;

            TempData["Success"] = "Ad updated.";
        }
        else
        {
            _db.AdItems.Add(new AdItem
            {
                AdName = adName.Trim(),
                Platform = string.IsNullOrWhiteSpace(platform) ? "Meta Ads" : platform.Trim(),
                AdSetName = adSetName?.Trim(),
                ExternalAdId = externalAdId?.Trim(),
                AdAccountId = adAccountId,
                ProjectId = projectId,
                Status = string.IsNullOrWhiteSpace(status) ? "Active" : status.Trim(),
                DailyBudget = Math.Max(0, dailyBudget),
                TotalSpend = Math.Max(0, totalSpend),
                Impressions = Math.Max(0, impressions),
                Clicks = Math.Max(0, clicks),
                CreativeUrl = creativeUrl?.Trim(),
                Notes = notes?.Trim(),
                StartDate = startDate,
                EndDate = endDate
            });

            TempData["Success"] = "Ad created.";
        }

        await _db.SaveChangesAsync();
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleAdStatus(int id)
    {
        if (!await EnsureAdsEnabledAsync()) return Forbid();
        var ad = await _db.AdItems.FirstOrDefaultAsync(a => a.Id == id);
        if (ad == null) return NotFound();

        ad.Status = string.Equals(ad.Status, "Active", StringComparison.OrdinalIgnoreCase) ? "Paused" : "Active";
        ad.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        TempData["Success"] = $"Ad status set to {ad.Status}.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteAd(int id)
    {
        if (!await EnsureAdsEnabledAsync()) return Forbid();
        var ad = await _db.AdItems.FirstOrDefaultAsync(a => a.Id == id);
        if (ad == null) return NotFound();

        _db.AdItems.Remove(ad);
        await _db.SaveChangesAsync();

        TempData["Success"] = "Ad deleted.";
        return RedirectToAction(nameof(Index));
    }


    private bool HasPerm(string perm) =>
        User.FindFirst("IsSuperAdmin")?.Value == "true" ||
        User.Claims.Any(c => c.Type == "permission" && c.Value == perm);

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> LogDailyMetrics(
        int adItemId,
        DateTime metricDate,
        decimal spend,
        int impressions,
        int clicks,
        int platformLeads)
    {
        if (!await EnsureAdsEnabledAsync() || !HasPerm("ads.manage")) return Forbid();

        var ad = await _db.AdItems.FirstOrDefaultAsync(a => a.Id == adItemId);
        if (ad == null) return NotFound();

        var dateOnly = metricDate.Date;
        var existing = await _db.AdMetricLogs
            .FirstOrDefaultAsync(m => m.AdItemId == adItemId && m.MetricDate == dateOnly);

        if (existing != null)
        {
            existing.Spend = Math.Max(0, spend);
            existing.Impressions = Math.Max(0, impressions);
            existing.Clicks = Math.Max(0, clicks);
            existing.PlatformLeads = Math.Max(0, platformLeads);
            existing.RecordedBy = User.Identity?.Name;
        }
        else
        {
            _db.AdMetricLogs.Add(new AdMetricLog
            {
                AdItemId = adItemId,
                MetricDate = dateOnly,
                Spend = Math.Max(0, spend),
                Impressions = Math.Max(0, impressions),
                Clicks = Math.Max(0, clicks),
                PlatformLeads = Math.Max(0, platformLeads),
                Source = "Manual",
                RecordedBy = User.Identity?.Name
            });
        }

        await _db.SaveChangesAsync();

        // Rollup totals onto AdItem from all daily logs
        var totals = await _db.AdMetricLogs
            .Where(m => m.AdItemId == adItemId)
            .GroupBy(m => m.AdItemId)
            .Select(g => new
            {
                Spend = g.Sum(x => x.Spend),
                Impressions = g.Sum(x => x.Impressions),
                Clicks = g.Sum(x => x.Clicks)
            })
            .FirstOrDefaultAsync();

        if (totals != null)
        {
            ad.TotalSpend = totals.Spend;
            ad.Impressions = totals.Impressions;
            ad.Clicks = totals.Clicks;
            ad.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();
        }

        TempData["Success"] = $"Daily metrics saved for {dateOnly:dd MMM yyyy}.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> ExportCsv()
    {
        if (!await EnsureAdsEnabledAsync() || !HasPerm("ads.view")) return Forbid();

        var ads = await _db.AdItems
            .AsNoTracking()
            .Include(a => a.Project)
            .Include(a => a.AdAccount)
            .OrderByDescending(a => a.CreatedAt)
            .ToListAsync();

        var leads = await _db.Leads
            .AsNoTracking()
            .Select(l => new { l.AdId, l.AdSet, l.ProjectId, l.SiteVisitCompleted })
            .ToListAsync();

        var sb = new System.Text.StringBuilder();
        sb.AppendLine("AdName,Platform,AdSet,ExternalAdId,Project,Status,DailyBudget,TotalSpend,Impressions,Clicks,CTR%,Leads,SiteVisits,CPL");

        foreach (var a in ads)
        {
            var matched = leads.Where(l =>
                (!string.IsNullOrWhiteSpace(a.ExternalAdId) && string.Equals(l.AdId?.Trim(), a.ExternalAdId.Trim(), StringComparison.OrdinalIgnoreCase)) ||
                (string.IsNullOrWhiteSpace(a.ExternalAdId) && !string.IsNullOrWhiteSpace(a.AdSetName) && string.Equals(l.AdSet?.Trim(), a.AdSetName.Trim(), StringComparison.OrdinalIgnoreCase)) ||
                (string.IsNullOrWhiteSpace(a.ExternalAdId) && string.IsNullOrWhiteSpace(a.AdSetName) && a.ProjectId.HasValue && l.ProjectId == a.ProjectId.Value)
            ).ToList();

            var ctr = a.Impressions > 0 ? Math.Round((a.Clicks * 100m) / a.Impressions, 2) : 0m;
            var cpl = matched.Count > 0 ? Math.Round(a.TotalSpend / matched.Count, 2) : 0m;
            string Esc(string? s) => $"\"{(s ?? "").Replace("\"", "\"\"")}\"";

            sb.AppendLine(string.Join(",",
                Esc(a.AdName),
                Esc(a.Platform),
                Esc(a.AdSetName),
                Esc(a.ExternalAdId),
                Esc(a.Project?.Name ?? "All Projects"),
                Esc(a.Status),
                a.DailyBudget,
                a.TotalSpend,
                a.Impressions,
                a.Clicks,
                ctr,
                matched.Count,
                matched.Count(x => x.SiteVisitCompleted),
                cpl));
        }

        var bytes = System.Text.Encoding.UTF8.GetBytes(sb.ToString());
        return File(bytes, "text/csv", $"ads-report-{DateTime.UtcNow:yyyyMMdd}.csv");
    }


}