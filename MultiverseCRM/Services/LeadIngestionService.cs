using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using MultiverseCRM.Data;
using MultiverseCRM.Models;

namespace MultiverseCRM.Services;

public class LeadIngestionService : ILeadIngestionService
{
    private readonly AppDbContext _db;
    private readonly INotificationService? _notifications;
    private readonly ILogger<LeadIngestionService> _logger;

    public LeadIngestionService(
        AppDbContext db,
        ILogger<LeadIngestionService> logger,
        INotificationService? notifications = null)
    {
        _db = db;
        _logger = logger;
        _notifications = notifications;
    }

   public async Task<LeadIngestionResult> IngestAsync(int tenantId, InboundLeadDto dto, CancellationToken ct = default)
    {
        var config = await _db.TenantIntegrationConfigs
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(c => c.TenantId == tenantId && c.Provider == dto.Provider, ct);

        if (config == null || !config.IsEnabled)
        {
            await WriteLogAsync(tenantId, dto, null, "Ignored", "Integration is disabled or not configured.", ct);
            return new LeadIngestionResult(false, "Ignored", null, "Integration disabled");
        }

        // Idempotency: prevent double creation on webhook retries
        if (!string.IsNullOrWhiteSpace(dto.ExternalLeadId))
        {
            var alreadyLogged = await _db.IntegrationInboundLogs
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(l =>
                    l.TenantId == tenantId &&
                    l.Provider == dto.Provider &&
                    l.ExternalLeadId == dto.ExternalLeadId &&
                    l.ProcessingStatus == "Processed", ct);

            if (alreadyLogged != null)
            {
                return new LeadIngestionResult(true, "Duplicate", alreadyLogged.CreatedLeadId, "Already processed ExternalLeadId");
            }
        }

        var cleanPhone = NormalizePhone(dto.Phone);
        if (string.IsNullOrWhiteSpace(cleanPhone) || cleanPhone.Length < 10)
        {
            await WriteLogAsync(tenantId, dto, null, "Failed", $"Invalid phone number: '{dto.Phone}'", ct);
            return new LeadIngestionResult(false, "Failed", null, "Invalid phone number");
        }

        var fullName = string.IsNullOrWhiteSpace(dto.FullName)
            ? $"{dto.Provider} Lead ({cleanPhone})"
            : dto.FullName.Trim();

        // Check existing lead within the same tenant
        var candidates = await _db.Leads
            .IgnoreQueryFilters()
            .Where(l => l.TenantId == tenantId && l.Phone != null)
            .OrderByDescending(l => l.Id)
            .Take(200)
            .ToListAsync(ct);

        var existingLead = candidates.FirstOrDefault(l => NormalizePhone(l.Phone) == cleanPhone);
        if (existingLead == null)
        {
            existingLead = await _db.Leads
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(l => l.TenantId == tenantId && l.Phone == dto.Phone.Trim(), ct);
        }

        var now = DateTime.UtcNow;
        var todayIst = IstTime.ToIst(now).Date;

        if (existingLead != null)
        {
            existingLead.Duplicate = true;
            existingLead.DuplicateAt = now;
            existingLead.ReengagedCount += 1;
            existingLead.UpdatedAt = now;

            var reengageNote = $"Re-enquired via {dto.Provider}" +
                               (string.IsNullOrWhiteSpace(dto.Remark) ? "" : $" — {dto.Remark.Trim()}");

            existingLead.LatestRemark = reengageNote;
            existingLead.RemarkDate = todayIst;
            if (!string.IsNullOrWhiteSpace(config.DefaultStaff))
                existingLead.RemarkAssignedTo = config.DefaultStaff;

            var pendingFollowUp = await _db.FollowUps
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(f =>
                    f.TenantId == tenantId &&
                    f.LeadId == existingLead.Id &&
                    f.Status == FollowUpStatus.Pending, ct);

            if (pendingFollowUp != null)
            {
                pendingFollowUp.DueDate = todayIst;
                pendingFollowUp.Remark = reengageNote;
                pendingFollowUp.AssignedTo = config.DefaultStaff ?? existingLead.Staff;
                pendingFollowUp.UpdatedAt = now;
            }
            else
            {
                _db.FollowUps.Add(new FollowUp
                {
                    TenantId = tenantId,
                    LeadId = existingLead.Id,
                    DueDate = todayIst,
                    Remark = reengageNote,
                    AssignedTo = config.DefaultStaff ?? existingLead.Staff,
                    Status = FollowUpStatus.Pending,
                    CreatedAt = now,
                    CreatedBy = dto.Provider
                });
            }

            await _db.SaveChangesAsync(ct);
            await WriteLogAsync(tenantId, dto, existingLead.Id, "Duplicate", "Matched existing lead; marked re-engaged.", ct);

            return new LeadIngestionResult(true, "Duplicate", existingLead.Id, "Existing lead updated");
        }

        var sourceLabel = dto.Provider switch
        {
            IntegrationProviders.NinetyNineAcres => "99acres",
            IntegrationProviders.Housing => "Housing.com",
            IntegrationProviders.MagicBricks => "MagicBricks",
            IntegrationProviders.NoBroker => "NoBroker",
            IntegrationProviders.Olx => "OLX",
            _ => dto.Provider
        };

        var remarkText = string.IsNullOrWhiteSpace(dto.Remark)
            ? $"New lead from {sourceLabel}"
            : dto.Remark.Trim();

        var lead = new Lead
        {
            TenantId = tenantId,
            FullName = fullName,
            Phone = cleanPhone,
            AltPhone = NormalizePhone(dto.AltPhone),
            Email = string.IsNullOrWhiteSpace(dto.Email) ? null : dto.Email.Trim(),
            Source = sourceLabel,
            PrimarySource = sourceLabel,
            Status = string.IsNullOrWhiteSpace(config.DefaultStatus) ? "Fresh Lead" : config.DefaultStatus,
            Priority = string.IsNullOrWhiteSpace(config.DefaultPriority) ? "Medium" : config.DefaultPriority,
            Staff = config.DefaultStaff,
            Project = dto.Project,
            ProjectId = dto.ProjectId ?? config.DefaultProjectId,
            ListingType = dto.ListingType,
            PropertyType = dto.PropertyType,
            BHK = dto.BHK,
            Location = dto.Location,
            City = dto.City,
            Price = dto.Price,
            LatestRemark = remarkText,
            RemarkDate = todayIst,
            Tags = config.DefaultTags,
            PageId = dto.PageId,
            FormId = dto.FormId,
            AdId = dto.AdId,
            Campaign = dto.Campaign,
            AdSet = dto.AdSet,
            CreatedAt = now,
            UpdatedAt = now
        };

        _db.Leads.Add(lead);

        _db.FollowUps.Add(new FollowUp
        {
            TenantId = tenantId,
            Lead = lead,
            DueDate = todayIst,
            Remark = remarkText,
            AssignedTo = config.DefaultStaff,
            Status = FollowUpStatus.Pending,
            CreatedAt = now,
            CreatedBy = sourceLabel
        });

        config.LastSyncedAt = now;
        config.LastError = null;
        config.UpdatedAt = now;

        await _db.SaveChangesAsync(ct);

        await WriteLogAsync(tenantId, dto, lead.Id, "Processed", null, ct);

        if (_notifications != null)
        {
            try
            {
                var notif = new Notification
                {
                    UserName = string.IsNullOrWhiteSpace(config.DefaultStaff) ? null : config.DefaultStaff,
                    Title = $"New {sourceLabel} Lead",
                    Message = $"{lead.FullName} ({lead.Phone})",
                    Url = "/Leads/Index",
                    EntityId = lead.Id,
                    EntityType = "Lead",
                    ActorName = sourceLabel,
                    DedupeKey = $"lead_ingested:{dto.Provider}:{lead.Id}"
                };
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Notification dispatch failed for ingested Lead {LeadId}", lead.Id);
            }
        }

        return new LeadIngestionResult(true, "Processed", lead.Id, "Lead created");
    }

    private async Task WriteLogAsync(
        int tenantId,
        InboundLeadDto dto,
        int? createdLeadId,
        string status,
        string? error,
        CancellationToken ct)
    {
        var log = new IntegrationInboundLog
        {
            TenantId = tenantId,
            Provider = dto.Provider,
            ExternalLeadId = dto.ExternalLeadId,
            CreatedLeadId = createdLeadId,
            ProcessingStatus = status,
            ErrorMessage = error,
            RawPayload = string.IsNullOrWhiteSpace(dto.RawPayload) ? "{}" : dto.RawPayload,
            ReceivedAt = DateTime.UtcNow
        };

        _db.IntegrationInboundLogs.Add(log);
        await _db.SaveChangesAsync(ct);
    }

    private static string NormalizePhone(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var digits = Regex.Replace(raw, @"\D", "");
        if (digits.Length > 10)
            digits = digits[^10..];
        return digits;
    }
}