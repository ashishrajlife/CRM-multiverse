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
        if (tenantId <= 0 || string.IsNullOrWhiteSpace(dto.Provider))
            return new LeadIngestionResult(false, "Failed", null, "Invalid tenant or provider");

        var provider = dto.Provider.Trim();

        var config = await _db.TenantIntegrationConfigs
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(c => c.TenantId == tenantId && c.Provider == provider, ct);

        if (config == null || !config.IsEnabled)
        {
            await WriteLogAsync(tenantId, provider, dto, null, "Ignored", "Integration is disabled or not configured.", ct);
            return new LeadIngestionResult(false, "Ignored", null, "Integration disabled");
        }

        // Idempotency: prevent double creation on webhook retries
        if (!string.IsNullOrWhiteSpace(dto.ExternalLeadId))
        {
            var extId = dto.ExternalLeadId.Trim();
            var alreadyProcessed = await _db.IntegrationInboundLogs
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(l =>
                    l.TenantId == tenantId &&
                    l.Provider == provider &&
                    l.ExternalLeadId == extId &&
                    l.ProcessingStatus == "Processed", ct);

            if (alreadyProcessed != null)
            {
                return new LeadIngestionResult(true, "Duplicate", alreadyProcessed.CreatedLeadId, "Already processed ExternalLeadId");
            }
        }

        var cleanPhone = NormalizePhone(dto.Phone);
        if (string.IsNullOrWhiteSpace(cleanPhone) || cleanPhone.Length < 10)
        {
            await WriteLogAsync(tenantId, provider, dto, null, "Failed", $"Invalid phone number: '{dto.Phone}'", ct);
            return new LeadIngestionResult(false, "Failed", null, "Invalid phone number");
        }

        var sourceLabel = GetSourceLabel(provider);
        var fullName = string.IsNullOrWhiteSpace(dto.FullName)
            ? $"{sourceLabel} Lead ({cleanPhone})"
            : dto.FullName.Trim();

        var now = DateTime.UtcNow;
        var todayIst = IstTime.ToIst(now).Date;
        var cleanRemark = string.IsNullOrWhiteSpace(dto.Remark) ? null : dto.Remark.Trim();

        // Lookup existing lead within same tenant by clean phone
        var existingLead = await _db.Leads
            .IgnoreQueryFilters()
            .Where(l => l.TenantId == tenantId && l.Phone != null && (l.Phone == cleanPhone || l.Phone.EndsWith(cleanPhone)))
            .OrderByDescending(l => l.Id)
            .FirstOrDefaultAsync(ct);

        if (existingLead == null)
        {
            var recentLeads = await _db.Leads
                .IgnoreQueryFilters()
                .Where(l => l.TenantId == tenantId && l.Phone != null)
                .OrderByDescending(l => l.Id)
                .Take(500)
                .ToListAsync(ct);

            existingLead = recentLeads.FirstOrDefault(l => NormalizePhone(l.Phone) == cleanPhone);
        }

        if (existingLead != null)
        {
            existingLead.Duplicate = true;
            existingLead.DuplicateAt = now;
            existingLead.ReengagedCount += 1;
            existingLead.UpdatedAt = now;

            if (string.IsNullOrWhiteSpace(existingLead.Email) && !string.IsNullOrWhiteSpace(dto.Email))
                existingLead.Email = dto.Email.Trim();
            if (string.IsNullOrWhiteSpace(existingLead.City) && !string.IsNullOrWhiteSpace(dto.City))
                existingLead.City = dto.City.Trim();
            if (string.IsNullOrWhiteSpace(existingLead.Location) && !string.IsNullOrWhiteSpace(dto.Location))
                existingLead.Location = dto.Location.Trim();
            if (string.IsNullOrWhiteSpace(existingLead.BHK) && !string.IsNullOrWhiteSpace(dto.BHK))
                existingLead.BHK = dto.BHK.Trim();
            if (string.IsNullOrWhiteSpace(existingLead.PropertyType) && !string.IsNullOrWhiteSpace(dto.PropertyType))
                existingLead.PropertyType = dto.PropertyType.Trim();
            if (string.IsNullOrWhiteSpace(existingLead.Campaign) && !string.IsNullOrWhiteSpace(dto.Campaign))
                existingLead.Campaign = dto.Campaign.Trim();
            if (!existingLead.ProjectId.HasValue && (dto.ProjectId ?? config.DefaultProjectId).HasValue)
                existingLead.ProjectId = dto.ProjectId ?? config.DefaultProjectId;
            if (string.IsNullOrWhiteSpace(existingLead.Staff) && !string.IsNullOrWhiteSpace(config.DefaultStaff))
                existingLead.Staff = config.DefaultStaff.Trim();

            var reengageNote = $"Re-enquired via {sourceLabel}" + (cleanRemark != null ? $" — {cleanRemark}" : "");
            var assignedStaff = !string.IsNullOrWhiteSpace(config.DefaultStaff)
                ? config.DefaultStaff.Trim()
                : existingLead.Staff;

            existingLead.LatestRemark = reengageNote;
            existingLead.RemarkDate = todayIst;
            if (!string.IsNullOrWhiteSpace(assignedStaff))
                existingLead.RemarkAssignedTo = assignedStaff;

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
                pendingFollowUp.AssignedTo = assignedStaff ?? pendingFollowUp.AssignedTo;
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
                    AssignedTo = assignedStaff,
                    Status = FollowUpStatus.Pending,
                    CreatedAt = now,
                    CreatedBy = sourceLabel
                });
            }

            config.LastSyncedAt = now;
            config.LastError = null;
            config.UpdatedAt = now;

            await _db.SaveChangesAsync(ct);
            await WriteLogAsync(tenantId, provider, dto, existingLead.Id, "Duplicate", "Matched existing lead; marked re-engaged.", ct);

            return new LeadIngestionResult(true, "Duplicate", existingLead.Id, "Existing lead updated");
        }

        var remarkText = cleanRemark ?? $"New lead from {sourceLabel}";
        var defaultStatus = string.IsNullOrWhiteSpace(config.DefaultStatus) ? "Fresh Lead" : config.DefaultStatus.Trim();
        var defaultPriority = string.IsNullOrWhiteSpace(config.DefaultPriority) ? "Medium" : config.DefaultPriority.Trim();
        var defaultStaff = string.IsNullOrWhiteSpace(config.DefaultStaff) ? null : config.DefaultStaff.Trim();
        var cleanAltPhone = NormalizePhone(dto.AltPhone);

        var lead = new Lead
        {
            TenantId = tenantId,
            FullName = fullName,
            Phone = cleanPhone,
            AltPhone = string.IsNullOrWhiteSpace(cleanAltPhone) ? null : cleanAltPhone,
            Email = string.IsNullOrWhiteSpace(dto.Email) ? null : dto.Email.Trim(),
            Source = sourceLabel,
            PrimarySource = sourceLabel,
            Status = defaultStatus,
            Priority = defaultPriority,
            Staff = defaultStaff,
            Project = string.IsNullOrWhiteSpace(dto.Project) ? null : dto.Project.Trim(),
            ProjectId = dto.ProjectId ?? config.DefaultProjectId,
            ListingType = string.IsNullOrWhiteSpace(dto.ListingType) ? null : dto.ListingType.Trim(),
            PropertyType = string.IsNullOrWhiteSpace(dto.PropertyType) ? null : dto.PropertyType.Trim(),
            BHK = string.IsNullOrWhiteSpace(dto.BHK) ? null : dto.BHK.Trim(),
            Location = string.IsNullOrWhiteSpace(dto.Location) ? null : dto.Location.Trim(),
            City = string.IsNullOrWhiteSpace(dto.City) ? null : dto.City.Trim(),
            Price = dto.Price,
            LatestRemark = remarkText,
            RemarkDate = todayIst,
            RemarkAssignedTo = defaultStaff,
            Tags = string.IsNullOrWhiteSpace(config.DefaultTags) ? null : config.DefaultTags.Trim(),
            PageId = dto.PageId,
            FormId = dto.FormId,
            AdId = dto.AdId,
            Campaign = string.IsNullOrWhiteSpace(dto.Campaign) ? null : dto.Campaign.Trim(),
            AdSet = string.IsNullOrWhiteSpace(dto.AdSet) ? null : dto.AdSet.Trim(),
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
            AssignedTo = defaultStaff,
            Status = FollowUpStatus.Pending,
            CreatedAt = now,
            CreatedBy = sourceLabel
        });

        config.LastSyncedAt = now;
        config.LastError = null;
        config.UpdatedAt = now;

        await _db.SaveChangesAsync(ct);
        await WriteLogAsync(tenantId, provider, dto, lead.Id, "Processed", null, ct);

        if (_notifications != null)
        {
            try
            {
                // Agar INotificationService ka method naam alag ho (jaise CreateAsync / PushAsync / NotifyAsync), toh yahan adjust kar lena
                var notif = new Notification
                {
                    UserName = defaultStaff,
                    Title = $"New {sourceLabel} Lead",
                    Message = $"{lead.FullName} ({lead.Phone})",
                    Url = "/Leads/Index",
                    EntityId = lead.Id,
                    EntityType = "Lead",
                    ActorName = sourceLabel,
                    DedupeKey = $"lead_ingested:{provider}:{lead.Id}"
                };
                _ = notif;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Notification dispatch failed for ingested Lead {LeadId}", lead.Id);
            }
        }

        return new LeadIngestionResult(true, "Processed", lead.Id, "Lead created");
    }

    private static string GetSourceLabel(string provider) => provider switch
    {
        IntegrationProviders.NinetyNineAcres => "99acres",
        IntegrationProviders.Housing => "Housing.com",
        IntegrationProviders.MagicBricks => "MagicBricks",
        IntegrationProviders.NoBroker => "NoBroker",
        IntegrationProviders.Olx => "OLX",
        IntegrationProviders.Website => "Website",
        _ => provider
    };

    private async Task WriteLogAsync(
        int tenantId,
        string provider,
        InboundLeadDto dto,
        int? createdLeadId,
        string status,
        string? error,
        CancellationToken ct)
    {
        var log = new IntegrationInboundLog
        {
            TenantId = tenantId,
            Provider = provider,
            ExternalLeadId = string.IsNullOrWhiteSpace(dto.ExternalLeadId) ? null : dto.ExternalLeadId.Trim(),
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