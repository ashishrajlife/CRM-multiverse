using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MultiverseCRM.Data;
using MultiverseCRM.Models;
using MultiverseCRM.Services;

namespace MultiverseCRM.Controllers;

[Authorize]
public class IntegrationsController : Controller
{
    private readonly AppDbContext _db;
    private readonly ITenantProvider _tenantProvider;
    private readonly ILeadIngestionService _ingestion;

    public IntegrationsController(
        AppDbContext db,
        ITenantProvider tenantProvider,
        ILeadIngestionService ingestion)
    {
        _db = db;
        _tenantProvider = tenantProvider;
        _ingestion = ingestion;
    }

    private void SetToast(string message, bool isSuccess)
    {
        TempData["Toast"] = message;
        TempData["ToastTone"] = isSuccess ? "success" : "error";
        if (isSuccess)
            TempData["Success"] = message;
        else
            TempData["Error"] = message;
    }

    public async Task<IActionResult> Index(
        int logPage = 1,
        int logPageSize = 15,
        CancellationToken ct = default)
    {
        var tenantId = _tenantProvider.TenantId;
        if (tenantId <= 0) return Forbid();

        var configs = await EnsureConfigsForTenantAsync(tenantId, ct);

        var allowedLogSizes = new[] { 10, 15, 25, 50, 100 };
        logPageSize = allowedLogSizes.Contains(logPageSize) ? logPageSize : 15;
        logPage = Math.Max(1, logPage);

        var logsQuery = _db.IntegrationInboundLogs
            .AsNoTracking()
            .Where(l => l.TenantId == tenantId)
            .OrderByDescending(l => l.ReceivedAt);

        var totalLogs = await logsQuery.CountAsync(ct);
        var totalLogPages = Math.Max(1, (int)Math.Ceiling(totalLogs / (double)logPageSize));
        var safeLogPage = Math.Min(logPage, totalLogPages);

        var recentLogs = await logsQuery
            .Skip((safeLogPage - 1) * logPageSize)
            .Take(logPageSize)
            .ToListAsync(ct);

        var projects = await _db.Projects
            .AsNoTracking()
            .Where(p => p.TenantId == tenantId)
            .OrderBy(p => p.Name)
            .Select(p => new { p.Id, p.Name })
            .ToListAsync(ct);

        var staffList = await _db.Users
            .AsNoTracking()
            .Where(u => u.TenantId == tenantId && !string.IsNullOrWhiteSpace(u.FullName))
            .Select(u => u.FullName!)
            .Distinct()
            .OrderBy(n => n)
            .ToListAsync(ct);

        var statusOptions = await _db.LookupOptions
            .AsNoTracking()
            .Where(o => o.TenantId == tenantId && o.Category == "Status" && o.IsActive && !string.IsNullOrWhiteSpace(o.Value))
            .OrderBy(o => o.SortOrder)
            .ThenBy(o => o.Value)
            .Select(o => o.Value)
            .Distinct()
            .ToListAsync(ct);

        if (!statusOptions.Contains(LeadStatus.FreshLead, StringComparer.OrdinalIgnoreCase))
            statusOptions.Insert(0, LeadStatus.FreshLead);

        ViewBag.RecentLogs = recentLogs;
        ViewBag.LogPage = safeLogPage;
        ViewBag.LogPageSize = logPageSize;
        ViewBag.LogTotalCount = totalLogs;
        ViewBag.LogTotalPages = totalLogPages;
        ViewBag.Projects = projects;
        ViewBag.StaffOptions = staffList;
        ViewBag.StatusOptions = statusOptions;
        ViewBag.BaseUrl = $"{Request.Scheme}://{Request.Host}";
        return View(configs);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveConfig(
        int id,
        bool isEnabled,
        string? webhookSecret,
        string? verifyToken,
        string? accessToken,
        string? externalAccountId,
        int? defaultProjectId,
        string? defaultStaff,
        string? defaultStatus,
        string? defaultPriority,
        string? defaultTags,
        CancellationToken ct)
    {
        var tenantId = _tenantProvider.TenantId;
        var cfg = await _db.TenantIntegrationConfigs
            .FirstOrDefaultAsync(c => c.Id == id && c.TenantId == tenantId, ct);

        if (cfg == null)
        {
            SetToast("Integration configuration not found.", false);
            return RedirectToAction(nameof(Index));
        }

        cfg.IsEnabled = isEnabled;
        cfg.WebhookSecret = string.IsNullOrWhiteSpace(webhookSecret) ? null : webhookSecret.Trim();
        cfg.VerifyToken = string.IsNullOrWhiteSpace(verifyToken) ? null : verifyToken.Trim();
        if (!string.IsNullOrWhiteSpace(accessToken))
            cfg.AccessToken = accessToken.Trim();
        cfg.ExternalAccountId = string.IsNullOrWhiteSpace(externalAccountId) ? null : externalAccountId.Trim();
        cfg.DefaultProjectId = defaultProjectId.HasValue && defaultProjectId.Value > 0 ? defaultProjectId.Value : null;
        cfg.DefaultStaff = string.IsNullOrWhiteSpace(defaultStaff) ? null : defaultStaff.Trim();
        cfg.DefaultStatus = string.IsNullOrWhiteSpace(defaultStatus) ? LeadStatus.FreshLead : defaultStatus.Trim();
        cfg.DefaultPriority = string.IsNullOrWhiteSpace(defaultPriority) ? "Medium" : defaultPriority.Trim();
        cfg.DefaultTags = string.IsNullOrWhiteSpace(defaultTags) ? null : defaultTags.Trim();
        cfg.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync(ct);

        SetToast($"{cfg.Provider} integration settings saved.", true);
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RotateToken(int id, CancellationToken ct)
    {
        var tenantId = _tenantProvider.TenantId;
        var cfg = await _db.TenantIntegrationConfigs
            .FirstOrDefaultAsync(c => c.Id == id && c.TenantId == tenantId, ct);

        if (cfg == null)
        {
            SetToast("Integration configuration not found.", false);
            return RedirectToAction(nameof(Index));
        }

        cfg.WebhookToken = $"{cfg.Provider.ToLowerInvariant()}_{tenantId}_{Guid.NewGuid():N}";
        cfg.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);

        SetToast($"New webhook URL generated for {cfg.Provider}.", true);
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SendTestLead(string provider, CancellationToken ct)
    {
        var tenantId = _tenantProvider.TenantId;
        var normalized = IntegrationProviders.All.FirstOrDefault(p =>
            p.Equals(provider, StringComparison.OrdinalIgnoreCase)) ?? IntegrationProviders.Housing;

        var cfg = await _db.TenantIntegrationConfigs
            .FirstOrDefaultAsync(c => c.TenantId == tenantId && c.Provider == normalized, ct);

        if (cfg == null || !cfg.IsEnabled)
        {
            SetToast($"Please enable {normalized} first before sending a test lead.", false);
            return RedirectToAction(nameof(Index));
        }

        var samplePhone = $"98{Random.Shared.Next(10000000, 99999999)}";
        var dto = new InboundLeadDto
        {
            Provider = normalized,
            ExternalLeadId = $"test_{Guid.NewGuid():N}"[..16],
            FullName = $"Test {normalized} Buyer",
            Phone = samplePhone,
            Email = "test.buyer@example.com",
            ProjectId = cfg.DefaultProjectId,
            City = "Raipur",
            Location = "VIP Road",
            BHK = "3 BHK",
            Remark = $"Test lead pushed from Integrations Hub ({normalized})",
            RawPayload = "{\"test\":true}"
        };

        var result = await _ingestion.IngestAsync(tenantId, dto, ct);

        SetToast(
            result.Success
                ? $"Test lead #{result.LeadId} ({result.Status}) added to Leads table!"
                : $"Test lead failed: {result.Message}",
            result.Success);

        return RedirectToAction(nameof(Index));
    }

    private async Task<List<TenantIntegrationConfig>> EnsureConfigsForTenantAsync(int tenantId, CancellationToken ct)
    {
        var existing = await _db.TenantIntegrationConfigs
            .Where(c => c.TenantId == tenantId)
            .ToListAsync(ct);

        bool added = false;
        foreach (var provider in IntegrationProviders.All)
        {
            if (!existing.Any(e => e.Provider == provider))
            {
                var item = new TenantIntegrationConfig
                {
                    TenantId = tenantId,
                    Provider = provider,
                    IsEnabled = false,
                    WebhookToken = $"{provider.ToLowerInvariant()}_{tenantId}_{Guid.NewGuid():N}",
                    DefaultStatus = LeadStatus.FreshLead,
                    DefaultPriority = "Medium",
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow
                };
                _db.TenantIntegrationConfigs.Add(item);
                existing.Add(item);
                added = true;
            }
        }

        if (added)
            await _db.SaveChangesAsync(ct);

        return existing
            .OrderBy(c => Array.IndexOf(IntegrationProviders.All, c.Provider))
            .ToList();
    }
}