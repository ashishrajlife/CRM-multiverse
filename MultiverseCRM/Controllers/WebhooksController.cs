using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MultiverseCRM.Data;
using MultiverseCRM.Models;
using MultiverseCRM.Services;

namespace MultiverseCRM.Controllers;

[AllowAnonymous]
[Route("webhooks")]
public class WebhooksController : Controller
{
    private readonly AppDbContext _db;
    private readonly ILeadIngestionService _ingestion;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<WebhooksController> _logger;

    public WebhooksController(
        AppDbContext db,
        ILeadIngestionService ingestion,
        IHttpClientFactory httpClientFactory,
        ILogger<WebhooksController> logger)
    {
        _db = db;
        _ingestion = ingestion;
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    // 1. Meta / WhatsApp Webhook Verification (GET)
    [HttpGet("{provider}/{token}")]
    public async Task<IActionResult> Verify(
        string provider,
        string token,
        [FromQuery(Name = "hub.mode")] string? mode,
        [FromQuery(Name = "hub.verify_token")] string? verifyToken,
        [FromQuery(Name = "hub.challenge")] string? challenge)
    {
        var normalizedProvider = NormalizeProvider(provider);
        if (normalizedProvider == null) return NotFound();

        var config = await GetConfigByTokenAsync(normalizedProvider, token);
        if (config == null || !config.IsEnabled) return NotFound();

        if (mode == "subscribe" &&
            !string.IsNullOrWhiteSpace(config.VerifyToken) &&
            verifyToken == config.VerifyToken)
        {
            return Content(challenge ?? string.Empty, "text/plain");
        }

        return Forbid();
    }

    // 2. Housing.com Webhook
    [HttpPost("housing/{token}")]
    public async Task<IActionResult> Housing(string token, CancellationToken ct)
    {
        var config = await GetConfigByTokenAsync(IntegrationProviders.Housing, token);
        if (config == null || !config.IsEnabled) return NotFound();

        var rawBody = await ReadRawBodyAsync(ct);
        if (!IsSecretValid(config, Request, rawBody)) return Unauthorized();

        try
        {
            using var doc = JsonDocument.Parse(rawBody);
            var root = GetPayloadRoot(doc.RootElement);

            var dto = new InboundLeadDto
            {
                Provider = IntegrationProviders.Housing,
                ExternalLeadId = GetString(root, "lead_id", "id", "enquiry_id"),
                FullName = GetString(root, "name", "full_name", "customer_name", "user_name") ?? "Housing Lead",
                Phone = GetString(root, "phone", "mobile", "phone_number", "contact_number") ?? "",
                Email = GetString(root, "email", "email_id"),
                Project = GetString(root, "project_name", "project", "apartment_name"),
                ListingType = GetString(root, "category", "listing_type", "transaction_type"),
                PropertyType = GetString(root, "property_type", "unit_type"),
                BHK = GetString(root, "bhk", "bedrooms"),
                Location = GetString(root, "locality", "location", "area"),
                City = GetString(root, "city"),
                Price = GetDecimal(root, "budget", "price", "expected_price"),
                Remark = GetString(root, "message", "comment", "remarks"),
                RawPayload = rawBody
            };

            var res = await _ingestion.IngestAsync(config.TenantId, dto, ct);
            return Ok(res);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Housing webhook error for Tenant {TenantId}", config.TenantId);
            await SaveFailedConfigErrorAsync(config.Id, ex.Message, ct);
            return BadRequest(new { success = false, error = ex.Message });
        }
    }

    // 3. 99acres Webhook
    [HttpPost("99acres/{token}")]
    [HttpPost("ninety-nine-acres/{token}")]
    public async Task<IActionResult> NinetyNineAcres(string token, CancellationToken ct)
    {
        var config = await GetConfigByTokenAsync(IntegrationProviders.NinetyNineAcres, token);
        if (config == null || !config.IsEnabled) return NotFound();

        var rawBody = await ReadRawBodyAsync(ct);
        if (!IsSecretValid(config, Request, rawBody)) return Unauthorized();

        try
        {
            using var doc = JsonDocument.Parse(rawBody);
            var root = GetPayloadRoot(doc.RootElement);

            var dto = new InboundLeadDto
            {
                Provider = IntegrationProviders.NinetyNineAcres,
                ExternalLeadId = GetString(root, "query_id", "lead_id", "id"),
                FullName = GetString(root, "name", "full_name", "user_name", "buyer_name") ?? "99acres Lead",
                Phone = GetString(root, "phone", "mobile", "phone_number") ?? "",
                Email = GetString(root, "email", "email_id"),
                Project = GetString(root, "project_name", "project", "society_name"),
                ListingType = GetString(root, "pref", "listing_type", "preference"),
                PropertyType = GetString(root, "property_type", "res_com"),
                BHK = GetString(root, "bhk", "bedroom"),
                Location = GetString(root, "locality", "location"),
                City = GetString(root, "city"),
                Price = GetDecimal(root, "budget", "price"),
                Remark = GetString(root, "query_text", "message", "remarks"),
                RawPayload = rawBody
            };

            var res = await _ingestion.IngestAsync(config.TenantId, dto, ct);
            return Ok(res);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "99acres webhook error for Tenant {TenantId}", config.TenantId);
            await SaveFailedConfigErrorAsync(config.Id, ex.Message, ct);
            return BadRequest(new { success = false, error = ex.Message });
        }
    }

    // 4. Meta (Facebook / Instagram) Lead Ads Webhook
    [HttpPost("meta/{token}")]
    public async Task<IActionResult> Meta(string token, CancellationToken ct)
    {
        var config = await GetConfigByTokenAsync(IntegrationProviders.Meta, token);
        if (config == null || !config.IsEnabled) return NotFound();

        var rawBody = await ReadRawBodyAsync(ct);

        try
        {
            using var doc = JsonDocument.Parse(rawBody);
            if (!doc.RootElement.TryGetProperty("entry", out var entries) || entries.ValueKind != JsonValueKind.Array)
                return Ok(new { received = true, processed = 0 });

            int processedCount = 0;

            foreach (var entry in entries.EnumerateArray())
            {
                var pageId = GetString(entry, "id");
                if (!entry.TryGetProperty("changes", out var changes) || changes.ValueKind != JsonValueKind.Array)
                    continue;

                foreach (var change in changes.EnumerateArray())
                {
                    if (!change.TryGetProperty("value", out var val)) continue;

                    var leadgenId = GetString(val, "leadgen_id");
                    var formId = GetString(val, "form_id");
                    var adId = GetString(val, "ad_id");
                    var adgroupId = GetString(val, "adgroup_id");
                    var createdTime = GetString(val, "created_time");

                    // Fetch full lead details from Meta Graph API if AccessToken is configured
                    var fields = await FetchMetaLeadFieldsAsync(leadgenId, config.AccessToken, ct);

                    var fullName = fields.GetValueOrDefault("full_name")
                        ?? string.Join(" ", new[]
                        {
                            fields.GetValueOrDefault("first_name"),
                            fields.GetValueOrDefault("last_name")
                        }.Where(s => !string.IsNullOrWhiteSpace(s)));

                    if (string.IsNullOrWhiteSpace(fullName))
                        fullName = "Meta Lead";

                    var phone = fields.GetValueOrDefault("phone_number")
                        ?? fields.GetValueOrDefault("phone")
                        ?? "";

                    var email = fields.GetValueOrDefault("email");

                    var dto = new InboundLeadDto
                    {
                        Provider = IntegrationProviders.Meta,
                        ExternalLeadId = leadgenId,
                        FullName = fullName.Trim(),
                        Phone = phone,
                        Email = email,
                        PageId = pageId,
                        FormId = formId,
                        AdId = adId ?? adgroupId,
                        Remark = string.IsNullOrWhiteSpace(createdTime) ? null : $"Meta LeadGen CreatedTime: {createdTime}",
                        RawPayload = rawBody
                    };

                    await _ingestion.IngestAsync(config.TenantId, dto, ct);
                    processedCount++;
                }
            }

            return Ok(new { received = true, processed = processedCount });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Meta webhook error for Tenant {TenantId}", config.TenantId);
            await SaveFailedConfigErrorAsync(config.Id, ex.Message, ct);
            return Ok(new { received = true, warning = ex.Message });
        }
    }

    // 5. WhatsApp Cloud API / BSP Inbound Webhook
    [HttpPost("whatsapp/{token}")]
    public async Task<IActionResult> WhatsApp(string token, CancellationToken ct)
    {
        var config = await GetConfigByTokenAsync(IntegrationProviders.WhatsApp, token);
        if (config == null || !config.IsEnabled) return NotFound();

        var rawBody = await ReadRawBodyAsync(ct);

        try
        {
            using var doc = JsonDocument.Parse(rawBody);
            int processedCount = 0;

            // Standard WhatsApp Cloud API payload structure
            if (doc.RootElement.TryGetProperty("entry", out var entries) && entries.ValueKind == JsonValueKind.Array)
            {
                foreach (var entry in entries.EnumerateArray())
                {
                    if (!entry.TryGetProperty("changes", out var changes) || changes.ValueKind != JsonValueKind.Array)
                        continue;

                    foreach (var change in changes.EnumerateArray())
                    {
                        if (!change.TryGetProperty("value", out var val)) continue;

                        var contactsMap = new Dictionary<string, string>();
                        if (val.TryGetProperty("contacts", out var contacts) && contacts.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var c in contacts.EnumerateArray())
                            {
                                var waId = GetString(c, "wa_id");
                                var profileName = c.TryGetProperty("profile", out var prof) ? GetString(prof, "name") : null;
                                if (!string.IsNullOrWhiteSpace(waId) && !string.IsNullOrWhiteSpace(profileName))
                                    contactsMap[waId] = profileName!;
                            }
                        }

                        if (!val.TryGetProperty("messages", out var messages) || messages.ValueKind != JsonValueKind.Array)
                            continue;

                        foreach (var msg in messages.EnumerateArray())
                        {
                            var fromPhone = GetString(msg, "from") ?? "";
                            var msgId = GetString(msg, "id");
                            string? textBody = null;

                            if (msg.TryGetProperty("text", out var textObj))
                                textBody = GetString(textObj, "body");
                            else if (msg.TryGetProperty("button", out var btnObj))
                                textBody = GetString(btnObj, "text");

                            var senderName = contactsMap.TryGetValue(fromPhone, out var pName)
                                ? pName
                                : $"WhatsApp ({fromPhone})";

                            var dto = new InboundLeadDto
                            {
                                Provider = IntegrationProviders.WhatsApp,
                                ExternalLeadId = msgId,
                                FullName = senderName,
                                Phone = fromPhone,
                                Remark = string.IsNullOrWhiteSpace(textBody) ? "Inbound WhatsApp enquiry" : textBody,
                                RawPayload = rawBody
                            };

                            await _ingestion.IngestAsync(config.TenantId, dto, ct);
                            processedCount++;
                        }
                    }
                }
            }
            else
            {
                // Fallback for simple/custom WhatsApp BSP JSON payload
                var root = GetPayloadRoot(doc.RootElement);
                var phone = GetString(root, "phone", "from", "mobile", "wa_number") ?? "";
                var name = GetString(root, "name", "sender_name", "profile_name") ?? $"WhatsApp ({phone})";
                var msg = GetString(root, "message", "text", "body");

                var dto = new InboundLeadDto
                {
                    Provider = IntegrationProviders.WhatsApp,
                    ExternalLeadId = GetString(root, "message_id", "id"),
                    FullName = name,
                    Phone = phone,
                    Remark = msg,
                    RawPayload = rawBody
                };

                await _ingestion.IngestAsync(config.TenantId, dto, ct);
                processedCount = 1;
            }

            return Ok(new { received = true, processed = processedCount });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "WhatsApp webhook error for Tenant {TenantId}", config.TenantId);
            await SaveFailedConfigErrorAsync(config.Id, ex.Message, ct);
            return BadRequest(new { success = false, error = ex.Message });
        }
    }

    // ─── Helpers ───────────────────────────────────────────────────────────────────

    private async Task<TenantIntegrationConfig?> GetConfigByTokenAsync(string provider, string token)
    {
        if (string.IsNullOrWhiteSpace(token)) return null;
        return await _db.TenantIntegrationConfigs
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(c => c.Provider == provider && c.WebhookToken == token);
    }

    private static string? NormalizeProvider(string? provider) => provider?.ToLowerInvariant() switch
    {
        "housing" or "housing.com" => IntegrationProviders.Housing,
        "99acres" or "ninety-nine-acres" or "ninetynineacres" => IntegrationProviders.NinetyNineAcres,
        "meta" or "facebook" or "instagram" => IntegrationProviders.Meta,
        "whatsapp" => IntegrationProviders.WhatsApp,
        _ => null
    };

    private async Task<string> ReadRawBodyAsync(CancellationToken ct)
    {
        using var reader = new StreamReader(Request.Body);
        return await reader.ReadToEndAsync(ct);
    }

    private static bool IsSecretValid(TenantIntegrationConfig config, HttpRequest req, string rawBody)
    {
        if (string.IsNullOrWhiteSpace(config.WebhookSecret))
            return true;

        var headerSecret = req.Headers["X-Webhook-Secret"].FirstOrDefault()
            ?? req.Headers["X-Api-Key"].FirstOrDefault()
            ?? req.Query["secret"].FirstOrDefault();

        return string.Equals(headerSecret, config.WebhookSecret, StringComparison.Ordinal);
    }

    private static JsonElement GetPayloadRoot(JsonElement root)
    {
        if (root.ValueKind == JsonValueKind.Object &&
            root.TryGetProperty("data", out var dataEl) &&
            dataEl.ValueKind == JsonValueKind.Object)
        {
            return dataEl;
        }
        return root;
    }

    private static string? GetString(JsonElement el, params string[] keys)
    {
        if (el.ValueKind != JsonValueKind.Object) return null;
        foreach (var k in keys)
        {
            if (el.TryGetProperty(k, out var prop) && prop.ValueKind != JsonValueKind.Null)
            {
                return prop.ValueKind == JsonValueKind.String
                    ? prop.GetString()
                    : prop.ToString();
            }
        }
        return null;
    }

    private static decimal? GetDecimal(JsonElement el, params string[] keys)
    {
        var raw = GetString(el, keys);
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var cleaned = new string(raw.Where(c => char.IsDigit(c) || c == '.').ToArray());
        return decimal.TryParse(cleaned, out var val) ? val : null;
    }

    private async Task<Dictionary<string, string>> FetchMetaLeadFieldsAsync(
        string? leadgenId,
        string? accessToken,
        CancellationToken ct)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(leadgenId) || string.IsNullOrWhiteSpace(accessToken))
            return result;

        var client = _httpClientFactory.CreateClient();
        var url = $"https://graph.facebook.com/v21.0/{Uri.EscapeDataString(leadgenId)}?access_token={Uri.EscapeDataString(accessToken)}";
        using var resp = await client.GetAsync(url, ct);
        if (!resp.IsSuccessStatusCode) return result;

        var json = await resp.Content.ReadAsStringAsync(ct);
        using var doc = JsonDocument.Parse(json);

        if (doc.RootElement.TryGetProperty("field_data", out var fieldData) && fieldData.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in fieldData.EnumerateArray())
            {
                var name = GetString(item, "name");
                if (string.IsNullOrWhiteSpace(name)) continue;

                if (item.TryGetProperty("values", out var vals) && vals.ValueKind == JsonValueKind.Array)
                {
                    var firstVal = vals.EnumerateArray().FirstOrDefault();
                    if (firstVal.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(firstVal.GetString()))
                        result[name!] = firstVal.GetString()!;
                }
            }
        }

        return result;
    }

    private async Task SaveFailedConfigErrorAsync(int configId, string error, CancellationToken ct)
    {
        try
        {
            var cfg = await _db.TenantIntegrationConfigs.IgnoreQueryFilters().FirstOrDefaultAsync(c => c.Id == configId, ct);
            if (cfg != null)
            {
                cfg.LastError = error;
                cfg.UpdatedAt = DateTime.UtcNow;
                await _db.SaveChangesAsync(ct);
            }
        }
        catch { }
    }
}