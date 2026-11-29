namespace MultiverseCRM.Models;

public class LeadSourceLog
{
    public int Id { get; set; }
    public int LeadId { get; set; }
    public Lead? Lead { get; set; }

    public string Source { get; set; } = "";           // "Google Form", "99acres", etc.
    public string? ExternalId { get; set; }            // Sheet row hash / external lead ID
    public string? RawPayload { get; set; }            // Original JSON/CSV row (debug)
    public DateTime ReceivedAt { get; set; } = DateTime.UtcNow;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}