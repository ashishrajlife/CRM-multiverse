namespace MultiverseCRM.Services;

public interface ISheetRowTracker
{
    Task<bool> IsProcessedAsync(string spreadsheetId, int rowNumber, string phone, CancellationToken ct);
    Task MarkProcessedAsync(string spreadsheetId, int rowNumber, string phone, CancellationToken ct);
}