using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MultiverseCRM.Data;
using MultiverseCRM.Models;
using MultiverseCRM.Services;
using System.IO.Packaging;
using System.Xml.Linq;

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
        public decimal Ctr => Impressions > 0 ? Math.Round((Clicks * 100m) / Impressions, 2) : 0m;
        public decimal Cpc => Clicks > 0 ? Math.Round(TotalSpend / Clicks, 2) : 0m;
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
        public int TotalImpressions { get; set; }
        public int TotalClicks { get; set; }
        public decimal AvgCtr { get; set; }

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
            .Where(a => a.TenantId == _tenant.TenantId)
            .OrderByDescending(a => a.IsActive)
            .ThenBy(a => a.AccountName)
            .ToListAsync();

        var projects = await _db.Projects
            .AsNoTracking()
            .Where(p => p.TenantId == _tenant.TenantId)
            .OrderBy(p => p.Name)
            .ToListAsync();

        var allAds = await _db.AdItems
            .AsNoTracking()
            .Where(a => a.TenantId == _tenant.TenantId)
            .Include(a => a.AdAccount)
            .Include(a => a.Project)
            .OrderByDescending(a => a.CreatedAt)
            .ToListAsync();

        var rows = allAds.Select(a => new AdRowVm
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
            CreativeUrl = a.CreativeUrl,
            Notes = a.Notes,
            StartDate = a.StartDate,
            EndDate = a.EndDate
        }).ToList();

        var totalSpend = rows.Sum(r => r.TotalSpend);
        var totalImpressions = rows.Sum(r => r.Impressions);
        var totalClicks = rows.Sum(r => r.Clicks);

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
            TotalImpressions = totalImpressions,
            TotalClicks = totalClicks,
            AvgCtr = totalImpressions > 0 ? Math.Round((totalClicks * 100m) / totalImpressions, 2) : 0m,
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
    public async Task<IActionResult> ExportExcel()
    {
        if (!await EnsureAdsEnabledAsync() || !HasPerm("ads.view")) return Forbid();

        var ads = await _db.AdItems
            .AsNoTracking()
            .Where(a => a.TenantId == _tenant.TenantId)
            .Include(a => a.Project)
            .Include(a => a.AdAccount)
            .OrderByDescending(a => a.CreatedAt)
            .ToListAsync();

        var headers = new[]
        {
            "S.No",
            "Ad Id",
            "Ad Name",
            "Platform",
            "Ad Set",
            "External Ad ID",
            "Ad Account",
            "Project",
            "Status",
            "Daily Budget",
            "Total Spend",
            "Impressions",
            "Clicks",
            "CTR %",
            "CPC",
            "Creative URL",
            "Start Date",
            "End Date",
            "Created At (UTC)",
            "Updated At (UTC)",
            "Notes"
        };

        var rows = new List<string[]>();
        var sno = 1;
        foreach (var a in ads)
        {
            var ctr = a.Impressions > 0 ? Math.Round((a.Clicks * 100m) / a.Impressions, 2) : 0m;
            var cpc = a.Clicks > 0 ? Math.Round(a.TotalSpend / a.Clicks, 2) : 0m;

            rows.Add(new[]
            {
                sno++.ToString(),
                a.Id.ToString(),
                a.AdName ?? "",
                a.Platform ?? "",
                a.AdSetName ?? "",
                a.ExternalAdId ?? "",
                a.AdAccount?.AccountName ?? "",
                a.Project?.Name ?? "All Projects",
                a.Status ?? "",
                a.DailyBudget.ToString("0.##"),
                a.TotalSpend.ToString("0.##"),
                a.Impressions.ToString(),
                a.Clicks.ToString(),
                ctr.ToString("0.00"),
                cpc.ToString("0.00"),
                a.CreativeUrl ?? "",
                a.StartDate?.ToString("yyyy-MM-dd") ?? "",
                a.EndDate?.ToString("yyyy-MM-dd") ?? "",
                a.CreatedAt.ToString("yyyy-MM-dd HH:mm:ss"),
                a.UpdatedAt.ToString("yyyy-MM-dd HH:mm:ss") ?? "",
                a.Notes ?? ""
            });
        }

        var totalDailyBudget = ads.Sum(x => x.DailyBudget);
        var totalSpend = ads.Sum(x => x.TotalSpend);
        var totalImpressions = ads.Sum(x => x.Impressions);
        var totalClicks = ads.Sum(x => x.Clicks);
        var totalCtr = totalImpressions > 0 ? Math.Round((totalClicks * 100m) / totalImpressions, 2) : 0m;
        var totalCpc = totalClicks > 0 ? Math.Round(totalSpend / totalClicks, 2) : 0m;

        rows.Add(new[]
        {
            "",
            "",
            "TOTAL",
            "",
            "",
            "",
            "",
            "",
            "",
            totalDailyBudget.ToString("0.##"),
            totalSpend.ToString("0.##"),
            totalImpressions.ToString(),
            totalClicks.ToString(),
            totalCtr.ToString("0.00"),
            totalCpc.ToString("0.00"),
            "",
            "",
            "",
            "",
            "",
            $"Total Records: {ads.Count}"
        });

        var xlsxBytes = BuildSimpleXlsx("Ads Report", headers, rows);
        return File(
            xlsxBytes,
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            $"ads-report-{DateTime.UtcNow:yyyyMMdd}.xlsx");
    }

    private static byte[] BuildSimpleXlsx(string sheetName, string[] headers, List<string[]> dataRows)
    {
        XNamespace mainNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XNamespace relNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

        static string ColName(int index)
        {
            var dividend = index + 1;
            var name = string.Empty;
            while (dividend > 0)
            {
                var modulo = (dividend - 1) % 26;
                name = Convert.ToChar(65 + modulo) + name;
                dividend = (dividend - modulo) / 26;
            }
            return name;
        }

        static string SanitizeXmlText(string? s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            return new string(s.Where(ch =>
                ch == 0x9 || ch == 0xA || ch == 0xD ||
                (ch >= 0x20 && ch <= 0xD7FF) ||
                (ch >= 0xE000 && ch <= 0xFFFD)).ToArray());
        }

        XElement MakeCell(string cellRef, string value, bool isNumeric)
        {
            var safeVal = SanitizeXmlText(value);
            if (isNumeric && decimal.TryParse(safeVal, System.Globalization.NumberStyles.Any,
                System.Globalization.CultureInfo.InvariantCulture, out var decVal))
            {
                return new XElement(mainNs + "c",
                    new XAttribute("r", cellRef),
                    new XElement(mainNs + "v", decVal.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            }

            return new XElement(mainNs + "c",
                new XAttribute("r", cellRef),
                new XAttribute("t", "inlineStr"),
                new XElement(mainNs + "is",
                    new XElement(mainNs + "t",
                        new XAttribute(XNamespace.Xml + "space", "preserve"),
                        safeVal)));
        }

        var sheetData = new XElement(mainNs + "sheetData");

        var headerRow = new XElement(mainNs + "row", new XAttribute("r", 1));
        for (var c = 0; c < headers.Length; c++)
            headerRow.Add(MakeCell($"{ColName(c)}1", headers[c], isNumeric: false));
        sheetData.Add(headerRow);

        for (var r = 0; r < dataRows.Count; r++)
        {
            var rowNum = r + 2;
            var rowEl = new XElement(mainNs + "row", new XAttribute("r", rowNum));
            var currentRow = dataRows[r];
            for (var c = 0; c < headers.Length; c++)
            {
                var val = c < currentRow.Length ? currentRow[c] : "";
                var numericCol = c is 0 or 1 or 9 or 10 or 11 or 12 or 13 or 14 && !string.IsNullOrWhiteSpace(val);
                rowEl.Add(MakeCell($"{ColName(c)}{rowNum}", val, isNumeric: numericCol));
            }
            sheetData.Add(rowEl);
        }

        var safeSheetName = string.IsNullOrWhiteSpace(sheetName)
            ? "Sheet1"
            : new string(sheetName.Where(ch => !@"\/*?:[]".Contains(ch)).Take(31).ToArray());
        if (string.IsNullOrWhiteSpace(safeSheetName)) safeSheetName = "Sheet1";

        using var ms = new MemoryStream();
        using (var pkg = Package.Open(ms, FileMode.Create, FileAccess.ReadWrite))
        {
            var wbUri = new Uri("/xl/workbook.xml", UriKind.Relative);
            var wsUri = new Uri("/xl/worksheets/sheet1.xml", UriKind.Relative);
            var stylesUri = new Uri("/xl/styles.xml", UriKind.Relative);

            var wbPart = pkg.CreatePart(
                wbUri,
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml",
                CompressionOption.Normal);

            var wsPart = pkg.CreatePart(
                wsUri,
                "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml",
                CompressionOption.Normal);

            var stylesPart = pkg.CreatePart(
                stylesUri,
                "application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml",
                CompressionOption.Normal);

            pkg.CreateRelationship(
                wbUri,
                TargetMode.Internal,
                "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument",
                "rIdRoot");

            wbPart.CreateRelationship(
                new Uri("worksheets/sheet1.xml", UriKind.Relative),
                TargetMode.Internal,
                "http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet",
                "rId1");

            wbPart.CreateRelationship(
                new Uri("styles.xml", UriKind.Relative),
                TargetMode.Internal,
                "http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles",
                "rId2");

            var wbDoc = new XDocument(
                new XDeclaration("1.0", "UTF-8", "yes"),
                new XElement(mainNs + "workbook",
                    new XAttribute(XNamespace.Xmlns + "r", relNs),
                    new XElement(mainNs + "sheets",
                        new XElement(mainNs + "sheet",
                            new XAttribute("name", safeSheetName),
                            new XAttribute("sheetId", "1"),
                            new XAttribute(relNs + "id", "rId1"))),
                    new XElement(mainNs + "calcPr",
                        new XAttribute("calcId", "0"))));

            var wsDoc = new XDocument(
                new XDeclaration("1.0", "UTF-8", "yes"),
                new XElement(mainNs + "worksheet",
                    new XAttribute(XNamespace.Xmlns + "r", relNs),
                    sheetData));

            var stylesDoc = new XDocument(
                new XDeclaration("1.0", "UTF-8", "yes"),
                new XElement(mainNs + "styleSheet",
                    new XElement(mainNs + "fonts", new XAttribute("count", "1"),
                        new XElement(mainNs + "font",
                            new XElement(mainNs + "sz", new XAttribute("val", "11")),
                            new XElement(mainNs + "name", new XAttribute("val", "Calibri")))),
                    new XElement(mainNs + "fills", new XAttribute("count", "2"),
                        new XElement(mainNs + "fill", new XElement(mainNs + "patternFill", new XAttribute("patternType", "none"))),
                        new XElement(mainNs + "fill", new XElement(mainNs + "patternFill", new XAttribute("patternType", "gray125")))),
                    new XElement(mainNs + "borders", new XAttribute("count", "1"),
                        new XElement(mainNs + "border")),
                    new XElement(mainNs + "cellStyleXfs", new XAttribute("count", "1"),
                        new XElement(mainNs + "xf", new XAttribute("numFmtId", "0"), new XAttribute("fontId", "0"), new XAttribute("fillId", "0"), new XAttribute("borderId", "0"))),
                    new XElement(mainNs + "cellXfs", new XAttribute("count", "1"),
                        new XElement(mainNs + "xf", new XAttribute("numFmtId", "0"), new XAttribute("fontId", "0"), new XAttribute("fillId", "0"), new XAttribute("borderId", "0"), new XAttribute("xfId", "0")))));

            using (var writer = new StreamWriter(wbPart.GetStream(FileMode.Create, FileAccess.Write)))
                wbDoc.Save(writer);

            using (var writer = new StreamWriter(wsPart.GetStream(FileMode.Create, FileAccess.Write)))
                wsDoc.Save(writer);

            using (var writer = new StreamWriter(stylesPart.GetStream(FileMode.Create, FileAccess.Write)))
                stylesDoc.Save(writer);
        }

        return ms.ToArray();
    }
    
}