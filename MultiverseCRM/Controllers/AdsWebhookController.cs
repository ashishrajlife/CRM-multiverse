using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MultiverseCRM.Data;
using MultiverseCRM.Models;
using MultiverseCRM.Services;

namespace MultiverseCRM.Controllers;

[AllowAnonymous]
[ApiController]
[Route("api/ads/webhook")]
public class AdsWebhookController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly ILogger<AdsWebhookController> _logger;
    private readonly ILeadIngestionService _leadIngestion;

    public AdsWebhookController(
        AppDbContext db,
        ILogger<AdsWebhookController> logger,
        ILeadIngestionService leadIngestion)
    {
        _db = db;
        _logger = logger;
        _leadIngestion = leadIngestion;
    }

    public sealed class AdMetricBatchItemDto
    {
        public string? ExternalAdId { get; set; }
        public string? AdName { get; set; }
        public DateTime? MetricDate { get; set; }
        public decimal Spend { get; set; }
        public int Impressions { get; set; }
        public int Clicks { get; set; }
        public int PlatformLeads { get; set; }
        public string? Source { get; set; }
    }

    // ✅ PER-AD webhook — POST /api/ads/webhook/ad/{adToken}
    [HttpPost("ad/{adToken}")]
    public async Task<IActionResult> CaptureAdMetrics(string adToken, [FromBody] JsonElement body, CancellationToken ct)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(adToken) || adToken.Length > 128)
                return Unauthorized(new { ok = false, error = "Invalid ad webhook token." });

            var ad = await _db.AdItems
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(a => a.WebhookToken == adToken.Trim(), ct);

            if (ad == null)
                return Unauthorized(new { ok = false, error = "Ad webhook token not found." });

            if (string.Equals(ad.Status, "Paused", StringComparison.OrdinalIgnoreCase))
                return Ok(new { ok = true, skipped = true, reason = "Ad is paused." });

            if (body.ValueKind != JsonValueKind.Object)
                return BadRequest(new { ok = false, error = "Invalid JSON payload." });

            var isLeadPayload = HasAnyKey(body, "fullName", "FullName", "phone", "Phone", "mobile", "Mobile", "name", "Name");
            var isMetricsPayload = HasAnyKey(body, "items", "Items", "spend", "Spend", "impressions", "Impressions");

            if (isLeadPayload && !isMetricsPayload)
            {
                return await HandleLeadPayloadAsync(ad, body, ct);
            }

            return await HandleMetricsPayloadAsync(ad, body, ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error in AdsWebhookController.CaptureAdMetrics");
            return StatusCode(StatusCodes.Status500InternalServerError,
                new { ok = false, error = "Failed to sync ad webhook." });
        }
    }

    // ─────────────────────────────────────────────────────────
    // LEAD BRANCH — creates Lead + increments PlatformLeads
    // ─────────────────────────────────────────────────────────
    private async Task<IActionResult> HandleLeadPayloadAsync(AdItem ad, JsonElement body, CancellationToken ct)
    {
        var provider = ResolveIntegrationProvider(ad.Platform);
        var fullName = GetStr(body, "fullName", "FullName", "name", "Name", "customerName");
        var phone = GetStr(body, "phone", "Phone", "mobile", "Mobile", "phoneNumber", "contact");
        var email = GetStr(body, "email", "Email");
        var externalLeadId = GetStr(body, "externalLeadId", "ExternalLeadId", "leadId", "LeadId", "id", "Id");

        // Ensure TenantIntegrationConfig exists & enabled (auto-provision, prod-safe)
        var config = await EnsureIntegrationConfigAsync(ad, provider, ct);

        var dto = new InboundLeadDto
        {
            Provider = provider,
            ExternalLeadId = externalLeadId,
            FullName = fullName,
            Phone = phone,
            Email = email,
            AdId = ad.ExternalAdId,
            Campaign = GetStr(body, "campaign", "Campaign", "campaignName"),
            AdSet = ad.AdSetName,
            RawPayload = body.GetRawText()
        };

        var result = await _leadIngestion.IngestAsync(ad.TenantId, dto, ct);

        // Count lead only when actually processed OR duplicate re-engagement
        // (Ignored/Failed → don't inflate counter)
        var countedAsLead = result.Success &&
            (string.Equals(result.Status, "Processed", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(result.Status, "Duplicate", StringComparison.OrdinalIgnoreCase));

        if (countedAsLead)
        {
            await IncrementPlatformLeadsAsync(ad, ct);
        }

        ad.LastWebhookSyncAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);

        _logger.LogInformation(
            "Ad webhook lead processed. AdId={AdId}, Provider={Provider}, Status={Status}, LeadId={LeadId}, Counted={Counted}",
            ad.Id, provider, result.Status, result.LeadId, countedAsLead);

        return Ok(new
        {
            ok = true,
            module = "lead-capture",
            adId = ad.Id,
            leadId = result.LeadId,
            status = result.Status,
            counted = countedAsLead
        });
    }

    // ─────────────────────────────────────────────────────────
    // METRICS BRANCH — spend/impressions/clicks/platformLeads
    // ─────────────────────────────────────────────────────────
    private async Task<IActionResult> HandleMetricsPayloadAsync(AdItem ad, JsonElement body, CancellationToken ct)
    {
        var items = ExtractMetricsItems(body);
        if (items.Count == 0)
            items.Add(ParseMetricItem(body));

        if (items.Count > 500)
            return BadRequest(new { ok = false, error = "Batch size cannot exceed 500 items." });

        var processed = 0;
        foreach (var item in items)
        {
            await UpsertMetricLogInternalAsync(
                ad.TenantId, ad,
                (item.MetricDate ?? DateTime.UtcNow).Date,
                Math.Max(0, item.Spend),
                Math.Max(0, item.Impressions),
                Math.Max(0, item.Clicks),
                Math.Max(0, item.PlatformLeads),
                string.IsNullOrWhiteSpace(item.Source) ? "AdWebhookSync" : item.Source.Trim(),
                ct);
            processed++;
        }

        ad.LastWebhookSyncAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);

        return Ok(new { ok = true, module = "ad-metrics", adId = ad.Id, processedCount = processed });
    }

    // ─────────────────────────────────────────────────────────
    // Ensure TenantIntegrationConfig exists (auto-provision)
    // ─────────────────────────────────────────────────────────
    private async Task<TenantIntegrationConfig> EnsureIntegrationConfigAsync(
    AdItem ad, string provider, CancellationToken ct)
    {
        var config = await _db.TenantIntegrationConfigs
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(c => c.TenantId == ad.TenantId && c.Provider == provider, ct);

        if (config != null)
        {
            if (!config.IsEnabled)
            {
                config.IsEnabled = true;
                config.UpdatedAt = DateTime.UtcNow;
            }
            return config;
        }

        config = new TenantIntegrationConfig
        {
            TenantId = ad.TenantId,
            Provider = provider,
            IsEnabled = true,
            WebhookToken = WebhookTokenService.NewIntegrationToken(),   // ← updated
            DefaultStatus = "Fresh Lead",
            DefaultPriority = "Medium",
            DefaultProjectId = ad.ProjectId,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        _db.TenantIntegrationConfigs.Add(config);
        await _db.SaveChangesAsync(ct);

        _logger.LogInformation(
            "Auto-provisioned TenantIntegrationConfig for Tenant={TenantId}, Provider={Provider}",
            ad.TenantId, provider);

        return config;
    }

    // ─────────────────────────────────────────────────────────
    // Ad.Platform → IntegrationProviders.* mapping
    // ─────────────────────────────────────────────────────────
    private static string ResolveIntegrationProvider(string? platform)
    {
        if (string.IsNullOrWhiteSpace(platform)) return IntegrationProviders.Website;
        var p = platform.Trim().ToLowerInvariant();

        return p switch
        {
            "meta" or "meta ads" or "meta ads (facebook & instagram)" or "facebook" or "instagram"
                => IntegrationProviders.Meta,
            "whatsapp" or "whatsapp marketing"
                => IntegrationProviders.WhatsApp,
            "99acres" or "ninety nine acres" or "99 acres"
                => IntegrationProviders.NinetyNineAcres,
            "housing" or "housing.com"
                => IntegrationProviders.Housing,
            "magicbricks" or "magic bricks"
                => IntegrationProviders.MagicBricks,
            "nobroker" or "no broker"
                => IntegrationProviders.NoBroker,
            "olx"
                => IntegrationProviders.Olx,
            "website" or "landing page" or "google ads" or "youtube" or "linkedin"
                or "google business profile" or "offline" or "other"
                => IntegrationProviders.Website,
            _ => IntegrationProviders.Website
        };
    }

    // ─────────────────────────────────────────────────────────
    // PlatformLeads counter (today's AdMetricLog)
    // ─────────────────────────────────────────────────────────
    private async Task IncrementPlatformLeadsAsync(AdItem ad, CancellationToken ct)
    {
        var today = DateTime.UtcNow.Date;

        var log = await _db.AdMetricLogs
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(m =>
                m.TenantId == ad.TenantId &&
                m.AdItemId == ad.Id &&
                m.MetricDate == today, ct);

        if (log == null)
        {
            _db.AdMetricLogs.Add(new AdMetricLog
            {
                TenantId = ad.TenantId,
                AdItemId = ad.Id,
                MetricDate = today,
                Spend = 0,
                Impressions = 0,
                Clicks = 0,
                PlatformLeads = 1,
                Source = "LeadWebhook",
                RecordedBy = "Automation"
            });
        }
        else
        {
            log.PlatformLeads += 1;
        }
    }

    // ─────────────────────────────────────────────────────────
    // Metric upsert + rollup (unchanged logic)
    // ─────────────────────────────────────────────────────────
    private async Task UpsertMetricLogInternalAsync(
        int tenantId,
        AdItem ad,
        DateTime metricDate,
        decimal spend,
        int impressions,
        int clicks,
        int platformLeads,
        string source,
        CancellationToken ct)
    {
        var log = await _db.AdMetricLogs
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(m => m.TenantId == tenantId && m.AdItemId == ad.Id && m.MetricDate == metricDate, ct);

        if (log == null)
        {
            log = new AdMetricLog
            {
                TenantId = tenantId,
                AdItemId = ad.Id,
                MetricDate = metricDate,
                Spend = spend,
                Impressions = impressions,
                Clicks = clicks,
                PlatformLeads = platformLeads,
                Source = source,
                RecordedBy = "Automation"
            };
            _db.AdMetricLogs.Add(log);
        }
        else
        {
            log.Spend = spend;
            log.Impressions = impressions;
            log.Clicks = clicks;
            log.PlatformLeads = platformLeads;
            log.Source = source;
            log.RecordedBy = "Automation";
        }

        await _db.SaveChangesAsync(ct);

        var rollup = await _db.AdMetricLogs
            .IgnoreQueryFilters()
            .Where(m => m.TenantId == tenantId && m.AdItemId == ad.Id)
            .GroupBy(m => m.AdItemId)
            .Select(g => new
            {
                Spend = g.Sum(x => x.Spend),
                Impressions = g.Sum(x => x.Impressions),
                Clicks = g.Sum(x => x.Clicks)
            })
            .FirstOrDefaultAsync(ct);

        if (rollup != null)
        {
            ad.TotalSpend = rollup.Spend;
            ad.Impressions = rollup.Impressions;
            ad.Clicks = rollup.Clicks;
            ad.UpdatedAt = DateTime.UtcNow;
        }
    }

    // ─────────────────────────────────────────────────────────
    // JSON helpers
    // ─────────────────────────────────────────────────────────
    private static bool HasAnyKey(JsonElement el, params string[] keys)
    {
        if (el.ValueKind != JsonValueKind.Object) return false;
        foreach (var k in keys)
            if (el.TryGetProperty(k, out _)) return true;
        return false;
    }

    private static List<AdMetricBatchItemDto> ExtractMetricsItems(JsonElement el)
    {
        var list = new List<AdMetricBatchItemDto>();

        if (el.TryGetProperty("items", out var itemsLower) && itemsLower.ValueKind == JsonValueKind.Array)
        {
            foreach (var row in itemsLower.EnumerateArray())
                list.Add(ParseMetricItem(row));
            return list;
        }

        if (el.TryGetProperty("Items", out var itemsUpper) && itemsUpper.ValueKind == JsonValueKind.Array)
        {
            foreach (var row in itemsUpper.EnumerateArray())
                list.Add(ParseMetricItem(row));
            return list;
        }

        if (HasAnyKey(el, "spend", "Spend", "impressions", "Impressions", "clicks", "Clicks"))
            list.Add(ParseMetricItem(el));

        return list;
    }

    private static AdMetricBatchItemDto ParseMetricItem(JsonElement row) => new()
    {
        ExternalAdId = GetStr(row, "externalAdId", "ExternalAdId", "adId", "AdId", "ad_id"),
        AdName = GetStr(row, "adName", "AdName", "name", "Name", "campaign", "Campaign"),
        MetricDate = GetDate(row, "metricDate", "MetricDate", "date", "Date"),
        Spend = GetDec(row, "spend", "Spend") ?? 0m,
        Impressions = GetInt(row, "impressions", "Impressions") ?? 0,
        Clicks = GetInt(row, "clicks", "Clicks") ?? 0,
        PlatformLeads = GetInt(row, "platformLeads", "PlatformLeads", "leads", "Leads") ?? 0,
        Source = GetStr(row, "source", "Source")
    };

    private static string? GetStr(JsonElement el, params string[] keys)
    {
        foreach (var k in keys)
        {
            if (el.TryGetProperty(k, out var p) && p.ValueKind != JsonValueKind.Null)
                return p.ValueKind == JsonValueKind.String ? p.GetString() : p.ToString();
        }
        return null;
    }

    private static decimal? GetDec(JsonElement el, params string[] keys)
    {
        foreach (var k in keys)
        {
            if (!el.TryGetProperty(k, out var p) || p.ValueKind == JsonValueKind.Null) continue;
            if (p.ValueKind == JsonValueKind.Number && p.TryGetDecimal(out var d)) return d;
            if (p.ValueKind == JsonValueKind.String && decimal.TryParse(p.GetString(), out var ds)) return ds;
        }
        return null;
    }

    private static int? GetInt(JsonElement el, params string[] keys)
    {
        foreach (var k in keys)
        {
            if (!el.TryGetProperty(k, out var p) || p.ValueKind == JsonValueKind.Null) continue;
            if (p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out var i)) return i;
            if (p.ValueKind == JsonValueKind.String && int.TryParse(p.GetString(), out var isVal)) return isVal;
        }
        return null;
    }

    private static DateTime? GetDate(JsonElement el, params string[] keys)
    {
        var raw = GetStr(el, keys);
        return !string.IsNullOrWhiteSpace(raw) && DateTime.TryParse(raw, out var dt) ? dt : null;
    }
}