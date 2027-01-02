using MultiverseCRM.Models;

namespace MultiverseCRM.Services;

public interface IFollowUpImportExportService
{
    byte[] Export(IEnumerable<FollowUp> followUps);
    Task<FollowUpParseResult> ParseAsync(Stream stream, string fileName, CancellationToken ct = default);
}

public sealed class FollowUpParseResult
{
    public List<FollowUpImportRow> Rows { get; set; } = new();
    public List<string> FileErrors { get; set; } = new();
}

public sealed class FollowUpImportRow
{
    public int RowNumber { get; set; }
    public string Phone { get; set; } = "";
    public DateTime? DueDate { get; set; }
    public string? Remark { get; set; }
    public string? AssignedTo { get; set; }
    public string Status { get; set; } = FollowUpStatus.Pending;
    public List<string> Errors { get; set; } = new();
    public Dictionary<string, object> LeadValues { get; } = new();
    public bool IsValid => Errors.Count == 0;
}
