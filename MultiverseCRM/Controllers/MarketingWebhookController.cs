using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MultiverseCRM.Data;
using MultiverseCRM.Models;

namespace MultiverseCRM.Controllers;

[ApiController]
[Route("MarketingWebhook")]
public class MarketingWebhookController : ControllerBase
{
    private readonly AppDbContext _context;
    private readonly ILogger<MarketingWebhookController> _logger;

    public MarketingWebhookController(AppDbContext context, ILogger<MarketingWebhookController> logger)
    {
        _context = context;
        _logger = logger;
    }

    public sealed class LeadWebhookPayload
    {
        public string? FullName { get; set; }
        public string? Name { get; set; }
        public string? Phone { get; set; }
        public string? Mobile { get; set; }
        public string? PhoneNumber { get; set; }
        public string? Email { get; set; }
        public string? City { get; set; }
        public string? Location { get; set; }
        public string? BHK { get; set; }
        public string? PropertyType { get; set; }
        public string? Budget { get; set; }
        public string? Message { get; set; }
        public string? Remark { get; set; }
        public string? Notes { get; set; }
        public string? Query { get; set; }
        public string? Comments { get; set; }
        public string? Utm_Source { get; set; }
        public string? Utm_Medium { get; set; }
        public string? Utm_Campaign { get; set; }
        public string? Fbclid { get; set; }
        public string? Gclid { get; set; }
    }

    private static DateTime TodayIst(DateTime utcNow)
    {
        try
        {
            var ist = TimeZoneInfo.FindSystemTimeZoneById("India Standard Time");
            return TimeZoneInfo.ConvertTimeFromUtc(utcNow, ist).Date;
        }
        catch
        {
            try
            {
                var kolkata = TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata");
                return TimeZoneInfo.ConvertTimeFromUtc(utcNow, kolkata).Date;
            }
            catch
            {
                return utcNow.AddHours(5.5).Date;
            }
        }
    }

    private static string NormalizePhone(string? raw)
    {
        var digits = new string((raw ?? string.Empty).Where(char.IsDigit).ToArray());
        if (digits.Length > 10 && digits.StartsWith("91"))
            digits = digits[2..];
        digits = digits.TrimStart('0');
        return digits;
    }

    private string? ReadField(LeadWebhookPayload? body, params string[] keys)
    {
        if (body != null)
        {
            foreach (var key in keys)
            {
                var val = key.ToLowerInvariant() switch
                {
                    "fullname" => body.FullName,
                    "name" => body.Name,
                    "phone" => body.Phone,
                    "mobile" => body.Mobile,
                    "phonenumber" or "phone_number" => body.PhoneNumber,
                    "email" => body.Email,
                    "city" => body.City,
                    "location" => body.Location,
                    "bhk" => body.BHK,
                    "propertytype" or "property_type" => body.PropertyType,
                    "budget" => body.Budget,
                    "message" => body.Message,
                    "remark" => body.Remark,
                    "notes" => body.Notes,
                    "query" => body.Query,
                    "comments" => body.Comments,
                    "utm_source" => body.Utm_Source,
                    "utm_medium" => body.Utm_Medium,
                    "utm_campaign" => body.Utm_Campaign,
                    "fbclid" => body.Fbclid,
                    "gclid" => body.Gclid,
                    _ => null
                };
                if (!string.IsNullOrWhiteSpace(val))
                    return val.Trim();
            }
        }

        if (Request.HasFormContentType)
        {
            foreach (var key in keys)
            {
                var formVal = Request.Form[key].FirstOrDefault();
                if (!string.IsNullOrWhiteSpace(formVal))
                    return formVal.Trim();
            }
        }

        foreach (var key in keys)
        {
            var qVal = Request.Query[key].FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(qVal))
                return qVal.Trim();
        }

        return null;
    }

    private async Task<LeadWebhookPayload?> TryParseJsonBodyAsync(CancellationToken ct)
    {
        if (Request.ContentLength is null or 0)
            return null;

        if (!string.Equals(Request.Method, HttpMethods.Post, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(Request.Method, HttpMethods.Put, StringComparison.OrdinalIgnoreCase))
            return null;

        if (Request.ContentType != null &&
            !Request.ContentType.Contains("json", StringComparison.OrdinalIgnoreCase))
            return null;

        try
        {
            return await JsonSerializer.DeserializeAsync<LeadWebhookPayload>(
                Request.Body,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true },
                ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to parse JSON webhook payload.");
            return null;
        }
    }

    private static string? NullIfEmpty(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    [HttpPost("Capture")]
    [HttpGet("Capture")]
    [AllowAnonymous]
    public async Task<IActionResult> Capture([FromQuery] string? token, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token))
            return BadRequest(new { ok = false, error = "Missing campaign webhook token." });

        var cleanToken = token.Trim();

        var campaign = await _context.MarketingCampaigns
            .IgnoreQueryFilters()
            .Include(c => c.ProjectEntity)
            .FirstOrDefaultAsync(c => c.WebhookToken == cleanToken, ct);

        if (campaign == null)
            return NotFound(new { ok = false, error = "Invalid campaign webhook token." });

        if (!string.Equals(campaign.Status, "Active", StringComparison.OrdinalIgnoreCase))
            return BadRequest(new { ok = false, error = "Campaign is paused or inactive." });

        var body = await TryParseJsonBodyAsync(ct);

        var rawName = ReadField(body, "fullName", "name");
        var rawPhone = ReadField(body, "phone", "mobile", "phoneNumber", "phone_number");
        var email = NullIfEmpty(ReadField(body, "email"));
        var city = NullIfEmpty(ReadField(body, "city"));
        var location = NullIfEmpty(ReadField(body, "location"));
        var bhk = NullIfEmpty(ReadField(body, "bhk"));
        var propertyType = NullIfEmpty(ReadField(body, "propertyType", "property_type"));
        var budget = NullIfEmpty(ReadField(body, "budget"));
        var rawMessage = ReadField(body, "message", "remark", "notes", "query", "comments");
        var utmSource = NullIfEmpty(ReadField(body, "utm_source"));
        var utmMedium = NullIfEmpty(ReadField(body, "utm_medium"));
        var utmCampaign = NullIfEmpty(ReadField(body, "utm_campaign"));
        var fbclid = NullIfEmpty(ReadField(body, "fbclid"));
        var gclid = NullIfEmpty(ReadField(body, "gclid"));

        var phone = NormalizePhone(rawPhone);
        if (string.IsNullOrWhiteSpace(phone) || phone.Length < 10)
            return BadRequest(new { ok = false, error = "Valid phone number is required." });

        var fullName = !string.IsNullOrWhiteSpace(rawName)
            ? rawName
            : $"Lead {phone[^Math.Min(4, phone.Length)..]}";

        var nowUtc = DateTime.UtcNow;
        var todayIst = TodayIst(nowUtc);
        var remarkText = !string.IsNullOrWhiteSpace(rawMessage)
            ? rawMessage
            : $"Captured via {campaign.Channel} webhook ({campaign.Name})";

        var defaultStaff = await _context.Users
            .IgnoreQueryFilters()
            .Where(u => u.TenantId == campaign.TenantId && !string.IsNullOrWhiteSpace(u.FullName))
            .OrderBy(u => u.Id)
            .Select(u => u.FullName)
            .FirstOrDefaultAsync(ct);

        var existingLead = await _context.Leads
            .IgnoreQueryFilters()
            .Where(l => l.TenantId == campaign.TenantId && l.Phone != null && l.Phone.Contains(phone))
            .OrderByDescending(l => l.Id)
            .FirstOrDefaultAsync(ct);

        if (existingLead != null)
        {
            existingLead.Duplicate = true;
            existingLead.DuplicateAt = nowUtc;
            existingLead.CampaignId ??= campaign.Id;
            existingLead.Campaign ??= campaign.Name;
            existingLead.Source ??= utmSource ?? campaign.Channel;
            existingLead.Email ??= email;
            existingLead.City ??= city;
            existingLead.Location ??= location;
            existingLead.BHK ??= bhk;
            existingLead.PropertyType ??= propertyType;
           existingLead.MaxPrice = decimal.TryParse(budget, out var parsedMaxPrice) ? parsedMaxPrice : null;

            if (string.IsNullOrWhiteSpace(existingLead.Staff) && !string.IsNullOrWhiteSpace(defaultStaff))
                existingLead.Staff = defaultStaff;

            existingLead.LatestRemark = remarkText;
            existingLead.RemarkDate = nowUtc;
            existingLead.UpdatedAt = nowUtc;

            var openFollowUp = await _context.FollowUps
                .IgnoreQueryFilters()
                .Where(f => f.LeadId == existingLead.Id && f.Status == FollowUpStatus.Pending)
                .OrderByDescending(f => f.Id)
                .FirstOrDefaultAsync(ct);

            int followUpId;
            if (openFollowUp != null)
            {
                openFollowUp.Remark = remarkText;
                openFollowUp.DueDate = todayIst;
                openFollowUp.UpdatedAt = nowUtc;
                followUpId = openFollowUp.Id;
            }
            else
            {
                var newFu = new FollowUp
                {
                    LeadId = existingLead.Id,
                    DueDate = todayIst,
                    Remark = remarkText,
                    AssignedTo = existingLead.Staff ?? defaultStaff,
                    Status = FollowUpStatus.Pending,
                    CreatedAt = nowUtc,
                    CreatedBy = "Webhook"
                };
                _context.FollowUps.Add(newFu);
                await _context.SaveChangesAsync(ct);
                followUpId = newFu.Id;
            }

            await _context.SaveChangesAsync(ct);

            return Ok(new
            {
                ok = true,
                duplicate = true,
                leadId = existingLead.Id,
                followUpId,
                campaignId = campaign.Id
            });
        }

        var lead = new Lead
        {
            TenantId = campaign.TenantId,
            CampaignId = campaign.Id,
            Campaign = campaign.Name,
            Source = utmSource ?? campaign.Channel,
            PrimarySource = "Webhook",
            ProjectId = campaign.ProjectId,
            Project = campaign.ProjectEntity?.Name,
            FullName = fullName,
            Phone = phone,
            Email = email,
            City = city ?? campaign.ProjectEntity?.City,
            Location = location,
            BHK = bhk,
            PropertyType = propertyType,
            MaxPrice = decimal.TryParse(budget, out var parsedBudget) ? parsedBudget : null,
            Staff = "",
            Status = "Fresh Lead",
            LatestRemark = remarkText,
            RemarkDate = nowUtc,
            CreatedAt = nowUtc,
            UpdatedAt = nowUtc
        };

        _context.Leads.Add(lead);
        await _context.SaveChangesAsync(ct);

        var followUp = new FollowUp
        {
            LeadId = lead.Id,
            DueDate = todayIst,
            Remark = remarkText,
            AssignedTo = defaultStaff,
            Status = FollowUpStatus.Pending,
            CreatedAt = nowUtc,
            CreatedBy = "Webhook"
        };

        _context.FollowUps.Add(followUp);
        await _context.SaveChangesAsync(ct);

        return Ok(new
        {
            ok = true,
            duplicate = false,
            leadId = lead.Id,
            followUpId = followUp.Id,
            campaignId = campaign.Id
        });
    }
}