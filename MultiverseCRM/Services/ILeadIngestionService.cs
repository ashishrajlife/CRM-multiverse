using MultiverseCRM.Models;

namespace MultiverseCRM.Services;

public class InboundLeadDto
{
    public string Provider { get; set; } = string.Empty; // Housing | NinetyNineAcres | Meta | WhatsApp
    public string? ExternalLeadId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public string? AltPhone { get; set; }
    public string? Email { get; set; }

    // Property / Requirement fields
    public string? Project { get; set; }
    public int? ProjectId { get; set; }
    public string? ListingType { get; set; }
    public string? PropertyType { get; set; }
    public string? BHK { get; set; }
    public string? Location { get; set; }
    public string? City { get; set; }
    public decimal? Price { get; set; }
    public string? Remark { get; set; }

    // Meta / Ad tracking fields
    public string? PageId { get; set; }
    public string? FormId { get; set; }
    public string? AdId { get; set; }
    public string? Campaign { get; set; }
    public string? AdSet { get; set; }

    public string RawPayload { get; set; } = "{}";
}

public record LeadIngestionResult(
    bool Success,
    string Status, // Processed | Duplicate | Ignored | Failed
    int? LeadId,
    string? Message = null
);

public interface ILeadIngestionService
{
    Task<LeadIngestionResult> IngestAsync(int tenantId, InboundLeadDto dto, CancellationToken ct = default);
}