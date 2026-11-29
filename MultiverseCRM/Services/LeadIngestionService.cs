using Microsoft.EntityFrameworkCore; 
using MultiverseCRM.Data;
using MultiverseCRM.Models;
using MultiverseCRM.Services.Dtos;
using MultiverseCRM.Services;

namespace MultiverseCRM.Services;

public class LeadIngestionService : ILeadIngestionService
{
    private readonly AppDbContext _db;
    private readonly INotificationService _notify;
    private readonly IActivityLogger _activity;
    private readonly ILogger<LeadIngestionService> _log;

    public LeadIngestionService(
        AppDbContext db, INotificationService notify,
        IActivityLogger activity, ILogger<LeadIngestionService> log)
    { _db = db; _notify = notify; _activity = activity; _log = log; }

    public async Task<IReadOnlyList<IngestResult>> IngestBatchAsync(
        IEnumerable<LeadIngestDto> dtos, CancellationToken ct = default)
    {
        var results = new List<IngestResult>();
        foreach (var dto in dtos)
            results.Add(await IngestAsync(dto, ct));
        return results;
    }

    public async Task<IngestResult> IngestAsync(LeadIngestDto dto, CancellationToken ct = default)
    {
        var phone = CleanPhone(dto.Phone);
        if (phone.Length != 10)
            return new IngestResult(false, null, "invalid_phone");

        var existing = await _db.Leads.FirstOrDefaultAsync(l => l.Phone == phone, ct);
        if (existing != null)
        {
            existing.LatestRemark = $"[{dto.Source}] Re-inquiry on {DateTime.UtcNow:dd MMM yyyy}";
            existing.ReengagedCount = (existing.ReengagedCount) + 1;
            existing.UpdatedAt = DateTime.UtcNow;

            _db.LeadSourceLogs.Add(new LeadSourceLog
            {
                LeadId = existing.Id, Source = dto.Source,
                ExternalId = dto.ExternalId, RawPayload = dto.RawPayload,
                ReceivedAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow
            });
            await _db.SaveChangesAsync(ct);
            return new IngestResult(false, existing.Id, "duplicate");
        }

        var lead = new Lead
        {
            FullName = CleanText(dto.FullName) ?? "Unknown",
            Phone = phone,
            Email = CleanEmail(dto.Email),
            City = CleanText(dto.City),
            Project = CleanText(dto.Project),
            BHK = CleanBhk(dto.BHK),
            LookingFor = CleanTitle(dto.LookingFor),
            AdditionalRequirements = CleanText(dto.AdditionalRequirements),
            Price = ParsePrice(dto.PriceRaw),
            Source = dto.Source,
            PrimarySource = dto.Source,
            Status = "New",
            Priority = "Medium",
            CreatedAt = dto.SourceCreatedAt?.ToUniversalTime() ?? DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        _db.Leads.Add(lead);
        await _db.SaveChangesAsync(ct);

        _db.LeadSourceLogs.Add(new LeadSourceLog
        {
            LeadId = lead.Id, Source = dto.Source,
            ExternalId = dto.ExternalId, RawPayload = dto.RawPayload,
            ReceivedAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow
        });
        await _db.SaveChangesAsync(ct);

        await _activity.LogAsync(
            entity: "Lead", action: "Imported",
            title: lead.FullName,
            detail: $"Source: {dto.Source} · Phone: {lead.Phone}",
            url: $"/Leads?search={lead.Phone}", entityId: lead.Id);

        try
        {
            await _notify.PushAsync(new Notification
            {
                UserName = null,
                Category = NotificationCategory.Lead,
                Type = NotificationType.Created,
                Title = $"New lead from {dto.Source}: {lead.FullName}",
                Message = $"{lead.Phone} · {lead.City ?? "-"}",
                Url = $"/Leads?search={lead.Phone}",
                EntityId = lead.Id, EntityType = "Lead",
                ActorName = dto.Source, Priority = 1
            });
        }
        catch (Exception ex) { _log.LogWarning(ex, "notify failed"); }

        return new IngestResult(true, lead.Id, null);
    }

    // ── Cleaning helpers ─────────────────────────────────
    private static string CleanPhone(string? p)
    {
        var digits = new string((p ?? "").Where(char.IsDigit).ToArray());
        return digits.Length > 10 ? digits[^10..] : digits;
    }

    private static string? CleanText(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var t = s.Replace("\\", "").Trim();
        return string.IsNullOrWhiteSpace(t) ? null : t;
    }

    private static string? CleanEmail(string? s)
    {
        var t = CleanText(s);
        return t?.ToLowerInvariant();
    }

    private static string? CleanBhk(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var t = s.Replace(".0", "").Trim();
        return string.IsNullOrEmpty(t) ? null : $"{t} BHK";
    }

    private static string? CleanTitle(string? s)
    {
        var t = CleanText(s);
        if (t == null) return null;
        return char.ToUpperInvariant(t[0]) + t[1..].ToLowerInvariant();
    }

    private static decimal? ParsePrice(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var s = raw.Replace(",", "").Replace(" ", "").Replace(".0", "").Trim().ToLowerInvariant();
        decimal mult = 1;
        if (s.EndsWith("cr")) { mult = 10_000_000; s = s[..^2]; }
        else if (s.EndsWith("l")) { mult = 100_000; s = s[..^1]; }
        else if (s.EndsWith("k")) { mult = 1_000; s = s[..^1]; }
        return decimal.TryParse(s, out var v) ? v * mult : null;
    }
}