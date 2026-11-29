namespace MultiverseCRM.Services.Dtos;

public class LeadIngestDto
{
    public string FullName { get; set; } = "";
    public string Phone { get; set; } = "";
    public string? Email { get; set; }
    public string? City { get; set; }
    public string? Project { get; set; }
    public string? BHK { get; set; }
    public string? LookingFor { get; set; }
    public string? AdditionalRequirements { get; set; }
    public string? PriceRaw { get; set; }

    // Source tracking
    public string Source { get; set; } = "";
    public string? ExternalId { get; set; }
    public string? RawPayload { get; set; }
    public DateTime? SourceCreatedAt { get; set; }
}