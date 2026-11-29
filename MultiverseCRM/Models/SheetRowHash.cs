namespace MultiverseCRM.Models;

public class SheetRowHash
{
    public int Id { get; set; }
    public string Hash { get; set; } = "";             // SHA256 unique
    public string SpreadsheetId { get; set; } = "";
    public int RowNumber { get; set; }
    public string? Phone { get; set; }
    public DateTime SeenAt { get; set; } = DateTime.UtcNow;
}