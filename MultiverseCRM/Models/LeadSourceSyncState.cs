namespace MultiverseCRM.Models;

public class LeadSourceSyncState
{
    public int Id { get; set; }
    public string Source { get; set; } = "";           // unique
    public DateTime? LastSyncAt { get; set; }
    public string? LastError { get; set; }
    public DateTime? LastErrorAt { get; set; }
    public int TotalFetched { get; set; }
    public int TotalCreated { get; set; }
    public int TotalSkipped { get; set; }
    public int TotalErrors { get; set; }
    public bool IsEnabled { get; set; } = true;
}