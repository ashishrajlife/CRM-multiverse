using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MultiverseCRM.Data;
using MultiverseCRM.Models;

namespace MultiverseCRM.Controllers;

[AllowAnonymous]
[Route("api/webhooks/leads")]
[ApiController]
public class LeadWebhookController : ControllerBase
{
    private readonly AppDbContext _context;

    public LeadWebhookController(AppDbContext context)
    {
        _context = context;
    }

    [HttpPost("{webhookToken}")]
    public async Task<IActionResult> Receive(string webhookToken)
    {
        if (string.IsNullOrWhiteSpace(webhookToken))
            return BadRequest(new { success = false, message = "Webhook token is required." });

        var campaign = await _context.MarketingCampaigns
            .IgnoreQueryFilters()
            .Include(c => c.ProjectEntity)
            .FirstOrDefaultAsync(c => c.WebhookToken == webhookToken.Trim());

        if (campaign == null)
            return NotFound(new { success = false, message = "Invalid webhook token." });

        if (!string.Equals(campaign.Status, "Active", StringComparison.OrdinalIgnoreCase))
            return BadRequest(new { success = false, message = "Campaign is not active." });

        var payload = await ReadFlexiblePayloadAsync();

        var fullName = GetField(payload, "fullName", "name", "full_name", "customer_name");
        var phone = NormalizePhone(GetField(payload, "phone", "mobile", "phone_number", "contact"));
        var email = GetField(payload, "email", "email_address");
        var city = GetField(payload, "city", "location");
        var bhk = GetField(payload, "bhk", "requirement");
        var notes = GetField(payload, "notes", "message", "remarks", "requirements");

        if (string.IsNullOrWhiteSpace(phone))
            return BadRequest(new { success = false, message = "Phone number is required." });

        if (string.IsNullOrWhiteSpace(fullName))
            fullName = $"Lead ({phone})";

        var isDuplicate = await _context.Leads
            .IgnoreQueryFilters()
            .AnyAsync(l => l.TenantId == campaign.TenantId && l.Phone == phone);

        // Optional: assign to first active user in tenant if Staff is empty
        var defaultStaff = await _context.Users
            .IgnoreQueryFilters()
            .Where(u => u.TenantId == campaign.TenantId && u.IsActive)
            .OrderBy(u => u.Id)
            .Select(u => u.Username)
            .FirstOrDefaultAsync();

        var lead = new Lead
        {
            TenantId = campaign.TenantId,
            CampaignId = campaign.Id,
            Campaign = campaign.Name,
            Source = campaign.Channel,
            PrimarySource = "Marketing Webhook",
            ProjectId = campaign.ProjectId,
            Project = campaign.ProjectEntity?.Name,
            FullName = fullName.Trim(),
            Phone = phone,
            Email = string.IsNullOrWhiteSpace(email) ? null : email.Trim(),
            City = string.IsNullOrWhiteSpace(city) ? campaign.ProjectEntity?.City : city.Trim(),
            BHK = string.IsNullOrWhiteSpace(bhk) ? null : bhk.Trim(),
            AdditionalRequirements = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim(),
            Status = isDuplicate ? "Duplicate" : "Fresh Lead",
            Duplicate = isDuplicate,
            DuplicateAt = isDuplicate ? DateTime.UtcNow : null,
            Staff = defaultStaff,
            AssignedAt = defaultStaff != null ? DateTime.UtcNow : null,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        _context.Leads.Add(lead);
        await _context.SaveChangesAsync();

        return Ok(new
        {
            success = true,
            leadId = lead.Id,
            campaign = campaign.Name,
            duplicate = isDuplicate
        });
    }

    private async Task<Dictionary<string, string>> ReadFlexiblePayloadAsync()
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (Request.HasFormContentType)
        {
            var form = await Request.ReadFormAsync();
            foreach (var kv in form)
                result[kv.Key] = kv.Value.ToString();
            return result;
        }

        using var reader = new StreamReader(Request.Body);
        var raw = await reader.ReadToEndAsync();
        if (string.IsNullOrWhiteSpace(raw))
            return result;

        try
        {
            using var doc = JsonDocument.Parse(raw);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in doc.RootElement.EnumerateObject())
                {
                    result[prop.Name] = prop.Value.ValueKind == JsonValueKind.String
                        ? prop.Value.GetString() ?? ""
                        : prop.Value.ToString();
                }
            }
        }
        catch
        {
            // Ignore malformed JSON body; validation will handle missing fields
        }

        return result;
    }

    private static string GetField(Dictionary<string, string> dict, params string[] keys)
    {
        foreach (var k in keys)
        {
            if (dict.TryGetValue(k, out var val) && !string.IsNullOrWhiteSpace(val))
                return val.Trim();
        }
        return string.Empty;
    }

    private static string NormalizePhone(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return string.Empty;

        var digits = new string(raw.Where(char.IsDigit).ToArray());
        if (digits.Length > 10 && digits.StartsWith("91"))
            digits = digits[2..];
        return digits;
    }
}