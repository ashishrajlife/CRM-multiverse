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

    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var tenantId = _tenantProvider.TenantId;
        if (tenantId <= 0) return Forbid();

        var configs = await EnsureConfigsForTenantAsync(tenantId, ct);

        var recentLogs = await _db.IntegrationInboundLogs
            .AsNoTracking()
            .Where(l => l.TenantId == tenantId)
            .OrderByDescending(l => l.ReceivedAt)
            .Take(20)
            .ToListAsync(ct);

        ViewBag.RecentLogs = recentLogs;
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
            TempData["Toast"] = "Integration configuration not found.";
            TempData["ToastTone"] = "error";
            return RedirectToAction(nameof(Index));
        }

        cfg.IsEnabled = isEnabled;
        cfg.WebhookSecret = string.IsNullOrWhiteSpace(webhookSecret) ? null : webhookSecret.Trim();
        cfg.VerifyToken = string.IsNullOrWhiteSpace(verifyToken) ? null : verifyToken.Trim();
        if (!string.IsNullOrWhiteSpace(accessToken))
            cfg.AccessToken = accessToken.Trim();
        cfg.ExternalAccountId = string.IsNullOrWhiteSpace(externalAccountId) ? null : externalAccountId.Trim();
        cfg.DefaultProjectId = defaultProjectId;
        cfg.DefaultStaff = string.IsNullOrWhiteSpace(defaultStaff) ? null : defaultStaff.Trim();
        cfg.DefaultStatus = string.IsNullOrWhiteSpace(defaultStatus) ? "Fresh Lead" : defaultStatus.Trim();
        cfg.DefaultPriority = string.IsNullOrWhiteSpace(defaultPriority) ? "Medium" : defaultPriority.Trim();
        cfg.DefaultTags = string.IsNullOrWhiteSpace(defaultTags) ? null : defaultTags.Trim();
        cfg.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync(ct);

        TempData["Toast"] = $"{cfg.Provider} integration settings saved.";
        TempData["ToastTone"] = "success";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RotateToken(int id, CancellationToken ct)
    {
        var tenantId = _tenantProvider.TenantId;
        var cfg = await _db.TenantIntegrationConfigs
            .FirstOrDefaultAsync(c => c.Id == id && c.TenantId == tenantId, ct);

        if (cfg != null)
        {
            cfg.WebhookToken = $"{cfg.Provider.ToLowerInvariant()}_{tenantId}_{Guid.NewGuid():N}";
            cfg.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);

            TempData["Toast"] = $"New webhook URL generated for {cfg.Provider}.";
            TempData["ToastTone"] = "success";
        }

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
            TempData["Toast"] = $"Please enable {normalized} first before sending a test lead.";
            TempData["ToastTone"] = "error";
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
            City = "Jabalpur",
            Location = "Vijay Nagar",
            BHK = "3 BHK",
            Remark = $"Test lead pushed from Integrations Hub ({normalized})",
            RawPayload = "{\"test\":true}"
        };

        var result = await _ingestion.IngestAsync(tenantId, dto, ct);

        TempData["Toast"] = result.Success
            ? $"Test lead #{result.LeadId} ({result.Status}) added to Leads table!"
            : $"Test lead failed: {result.Message}";
        TempData["ToastTone"] = result.Success ? "success" : "error";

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
                    DefaultStatus = "Fresh Lead",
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