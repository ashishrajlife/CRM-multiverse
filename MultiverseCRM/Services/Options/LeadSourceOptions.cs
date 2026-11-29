namespace MultiverseCRM.Services.Options;

public class LeadSourceOptions
{
    public const string SectionName = "LeadSources";
    public GoogleSheetOptions GoogleSheet { get; set; } = new();
}

public class GoogleSheetOptions
{
    public bool Enabled { get; set; } = true;
    public int PollIntervalMinutes { get; set; } = 15;
    public string ServiceAccountJson { get; set; } = "";
    public string? ServiceAccountJsonPath { get; set; }
    public List<GoogleSheetTarget> Sheets { get; set; } = new();
}

public class GoogleSheetTarget
{
    public string Name { get; set; } = "";
    public string SpreadsheetId { get; set; } = "";
    public string Range { get; set; } = "";
    public string SourceName { get; set; } = "Google Form";
    public Dictionary<string, string> ColumnMap { get; set; } = new();
}