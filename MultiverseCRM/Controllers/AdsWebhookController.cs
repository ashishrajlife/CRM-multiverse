using System.ComponentModel.DataAnnotations;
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

    public sealed class InboundAdLeadDto
    {
        public string? EventId { get; set; }
        public string? FullName { get; set; }
        [Required] public string Phone { get; set; } = string.Empty;
        public string? Email { get; set; }
        public string? City { get; set; }
        public string? Location { get; set; }
        public string? BHK { get; set; }
        public string? PropertyType { get; set; }
        public string? AdId { get; set; }
        public string? AdSet { get; set; }
        public string? Campaign { get; set; }
        public string? FormId { get; set; }
        public string? PageId { get; set; }
        public string? Notes { get; set; }

        // Optional automated metrics attached to webhook event
        public DateTime? MetricDate { get; set; }
        public decimal? SpendDelta { get; set; }
        public int? ImpressionsDelta { get; set; }
        public int? ClicksDelta { get; set; }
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

    [HttpPost("{token}")]
    public async Task<IActionResult> Capture(string token, [FromBody] InboundAdLeadDto dto)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(token) || token.Length > 128)
                return Unauthorized(new { ok = false, error = "Invalid webhook token." });

            var account = await _db.AdAccounts
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(a => a.WebhookToken == token.Trim() && a.IsActive);

            if (account == null)
                return Unauthorized(new { ok = false, error = "Invalid or inactive ad account token." });

            var normalizedPhone = new string((dto.Phone ?? string.Empty).Where(char.IsDigit).ToArray());
            if (normalizedPhone.Length < 8 || normalizedPhone.Length > 15)
                return BadRequest(new { ok = false, error = "Invalid phone number." });

            AdItem? matchedAd = null;
            if (!string.IsNullOrWhiteSpace(dto.AdId))
            {
                var extId = dto.AdId.Trim();
                matchedAd = await _db.AdItems
                    .IgnoreQueryFilters()
                    .FirstOrDefaultAsync(x => x.TenantId == account.TenantId && x.ExternalAdId == extId);
            }

            var last10Phone = normalizedPhone.Length > 10
                ? normalizedPhone.Substring(normalizedPhone.Length - 10)
                : normalizedPhone;

            var cutoff = DateTime.UtcNow.AddDays(-30);
            var isDuplicate = await _db.Leads
                .IgnoreQueryFilters()
                .AnyAsync(l => l.TenantId == account.TenantId
                            && l.Phone.EndsWith(last10Phone)
                            && l.CreatedAt >= cutoff);

            var lead = new Lead
            {
                TenantId = account.TenantId,
                FullName = string.IsNullOrWhiteSpace(dto.FullName) ? "Ad Lead" : dto.FullName.Trim(),
                Phone = normalizedPhone,
                Email = dto.Email?.Trim(),
                City = dto.City?.Trim(),
                Location = dto.Location?.Trim(),
                BHK = dto.BHK?.Trim(),
                PropertyType = dto.PropertyType?.Trim(),
                Source = account.Platform,
                PrimarySource = "Paid Ads",
                AdId = dto.AdId?.Trim() ?? matchedAd?.ExternalAdId,
                AdSet = dto.AdSet?.Trim() ?? matchedAd?.AdSetName,
                Campaign = dto.Campaign?.Trim() ?? matchedAd?.AdName,
                FormId = dto.FormId?.Trim(),
                PageId = dto.PageId?.Trim(),
                ProjectId = matchedAd?.ProjectId,
                AdditionalRequirements = dto.Notes?.Trim(),
                Duplicate = isDuplicate,
                DuplicateAt = isDuplicate ? DateTime.UtcNow : null,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };

            _db.Leads.Add(lead);

            // Optional automated metric increment when payload carries spend/impressions/clicks
            if (matchedAd != null &&
                ((dto.SpendDelta ?? 0) > 0 || (dto.ImpressionsDelta ?? 0) > 0 || (dto.ClicksDelta ?? 0) > 0))
            {
                await UpsertMetricLogInternalAsync(
                    account.TenantId,
                    matchedAd,
                    (dto.MetricDate ?? DateTime.UtcNow).Date,
                    Math.Max(0, dto.SpendDelta ?? 0),
                    Math.Max(0, dto.ImpressionsDelta ?? 0),
                    Math.Max(0, dto.ClicksDelta ?? 0),
                    1,
                    "WebhookLead",
                    increment: true);
            }

            account.LastSyncedAt = DateTime.UtcNow;
            account.LastSyncError = null;
            await _db.SaveChangesAsync();

            return Ok(new
            {
                ok = true,
                leadId = lead.Id,
                attributedAd = matchedAd?.AdName,
                duplicate = isDuplicate
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error in AdsWebhookController.Capture for token prefix {Prefix}",
                token?.Length >= 6 ? token[..6] : "none");
            return StatusCode(StatusCodes.Status500InternalServerError,
                new { ok = false, error = "Unable to process webhook lead." });
        }
    }

    [HttpPost("{token}/metrics")]
    public async Task<IActionResult> SyncMetricsBatch(string token, [FromBody] BatchMetricsRequestDto request)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(token) || token.Length > 128)
                return Unauthorized(new { ok = false, error = "Invalid webhook token." });

            if (request?.Items == null || request.Items.Count == 0)
                return BadRequest(new { ok = false, error = "At least one metric item is required." });

            if (request.Items.Count > 500)
                return BadRequest(new { ok = false, error = "Batch size cannot exceed 500 items." });

            var account = await _db.AdAccounts
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(a => a.WebhookToken == token.Trim() && a.IsActive);

            if (account == null)
                return Unauthorized(new { ok = false, error = "Invalid or inactive ad account token." });

            var tenantAds = await _db.AdItems
                .IgnoreQueryFilters()
                .Where(a => a.TenantId == account.TenantId)
                .ToListAsync();

            var processed = 0;
            foreach (var item in request.Items)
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

                if (targetAd == null) continue;

                await UpsertMetricLogInternalAsync(
                    account.TenantId,
                    targetAd,
                    (item.MetricDate ?? DateTime.UtcNow).Date,
                    Math.Max(0, item.Spend),
                    Math.Max(0, item.Impressions),
                    Math.Max(0, item.Clicks),
                    Math.Max(0, item.PlatformLeads),
                    string.IsNullOrWhiteSpace(item.Source) ? "AutomationSync" : item.Source.Trim(),
                    increment: false);

                processed++;
            }

            account.LastSyncedAt = DateTime.UtcNow;
            account.LastSyncError = null;
            await _db.SaveChangesAsync();

            return Ok(new { ok = true, processedCount = processed });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error in AdsWebhookController.SyncMetricsBatch");
            return StatusCode(StatusCodes.Status500InternalServerError,
                new { ok = false, error = "Failed to sync ad metrics." });
        }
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
        bool increment)
    {
        var log = await _db.AdMetricLogs
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(m => m.TenantId == tenantId && m.AdItemId == ad.Id && m.MetricDate == metricDate);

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
        else if (increment)
        {
            log.Spend += spend;
            log.Impressions += impressions;
            log.Clicks += clicks;
            log.PlatformLeads += platformLeads;
            log.Source = source;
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

        await _db.SaveChangesAsync();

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
            .FirstOrDefaultAsync();

        if (rollup != null)
        {
            ad.TotalSpend = rollup.Spend;
            ad.Impressions = rollup.Impressions;
            ad.Clicks = rollup.Clicks;
            ad.UpdatedAt = DateTime.UtcNow;
        }
    }
}