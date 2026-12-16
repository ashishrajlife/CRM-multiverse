using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MultiverseCRM.Data;
using MultiverseCRM.Models;

namespace MultiverseCRM.Controllers;

[AllowAnonymous]
[ApiController]
[Route("api/ads/webhook")]
public class AdsWebhookController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly ILogger<AdsWebhookController> _logger;

    public AdsWebhookController(AppDbContext db, ILogger<AdsWebhookController> logger)
    {
        _db = db;
        _logger = logger;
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

    public sealed class BatchMetricsRequestDto
    {
        public List<AdMetricBatchItemDto> Items { get; set; } = new();
    }

    // Single Ads Performance Webhook URL: POST /api/ads/webhook/{token}
    [HttpPost("{token}")]
    public async Task<IActionResult> CaptureMetrics(string token, [FromBody] JsonElement body, CancellationToken ct)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(token) || token.Length > 128)
                return Unauthorized(new { ok = false, error = "Invalid webhook token." });

            var account = await _db.AdAccounts
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(a => a.WebhookToken == token.Trim() && a.IsActive, ct);

            if (account == null)
                return Unauthorized(new { ok = false, error = "Invalid or inactive ad account token." });

            if (body.ValueKind != JsonValueKind.Object)
                return BadRequest(new { ok = false, error = "Invalid JSON payload." });

            var items = ExtractMetricsItems(body);
            return await ProcessMetricsBatchAsync(account, items, ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error in AdsWebhookController.CaptureMetrics for token prefix {Prefix}",
                token?.Length >= 6 ? token[..6] : "none");
            return StatusCode(StatusCodes.Status500InternalServerError,
                new { ok = false, error = "Failed to sync ad performance metrics." });
        }
    }

    // Backward-compatible route: POST /api/ads/webhook/{token}/metrics
    [HttpPost("{token}/metrics")]
    public async Task<IActionResult> SyncMetricsBatch(string token, [FromBody] BatchMetricsRequestDto request, CancellationToken ct)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(token) || token.Length > 128)
                return Unauthorized(new { ok = false, error = "Invalid webhook token." });

            var account = await _db.AdAccounts
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(a => a.WebhookToken == token.Trim() && a.IsActive, ct);

            if (account == null)
                return Unauthorized(new { ok = false, error = "Invalid or inactive ad account token." });

            return await ProcessMetricsBatchAsync(account, request?.Items ?? new(), ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error in AdsWebhookController.SyncMetricsBatch");
            return StatusCode(StatusCodes.Status500InternalServerError,
                new { ok = false, error = "Failed to sync ad metrics." });
        }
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

    private async Task<IActionResult> ProcessMetricsBatchAsync(
        AdAccount account,
        List<AdMetricBatchItemDto> items,
        CancellationToken ct)
    {
        if (items.Count == 0)
            return BadRequest(new { ok = false, error = "At least one metric item is required." });

        if (items.Count > 500)
            return BadRequest(new { ok = false, error = "Batch size cannot exceed 500 items." });

        var tenantAds = await _db.AdItems
            .IgnoreQueryFilters()
            .Where(a => a.TenantId == account.TenantId)
            .ToListAsync(ct);

        var processed = 0;
        var unmatched = 0;

        foreach (var item in items)
        {
            AdItem? targetAd = null;
            if (!string.IsNullOrWhiteSpace(item.ExternalAdId))
            {
                var ext = item.ExternalAdId.Trim();
                targetAd = tenantAds.FirstOrDefault(a =>
                    string.Equals(a.ExternalAdId?.Trim(), ext, StringComparison.OrdinalIgnoreCase));
            }

            if (targetAd == null && !string.IsNullOrWhiteSpace(item.AdName))
            {
                var name = item.AdName.Trim();
                targetAd = tenantAds.FirstOrDefault(a =>
                    string.Equals(a.AdName.Trim(), name, StringComparison.OrdinalIgnoreCase));
            }

            if (targetAd == null)
            {
                unmatched++;
                continue;
            }

            await UpsertMetricLogInternalAsync(
                account.TenantId,
                targetAd,
                (item.MetricDate ?? DateTime.UtcNow).Date,
                Math.Max(0, item.Spend),
                Math.Max(0, item.Impressions),
                Math.Max(0, item.Clicks),
                Math.Max(0, item.PlatformLeads),
                string.IsNullOrWhiteSpace(item.Source) ? "AdsPerformanceSync" : item.Source.Trim(),
                ct);

            processed++;
        }

        account.LastSyncedAt = DateTime.UtcNow;
        account.LastSyncError = null;
        await _db.SaveChangesAsync(ct);

        return Ok(new
        {
            ok = true,
            module = "ads-performance",
            processedCount = processed,
            unmatchedCount = unmatched
        });
    }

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