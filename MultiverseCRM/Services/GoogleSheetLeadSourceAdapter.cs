using Google.Apis.Auth.OAuth2;
using Google.Apis.Services;
using Google.Apis.Sheets.v4;
using Microsoft.Extensions.Options;
using MultiverseCRM.Services.Dtos;
using MultiverseCRM.Services;
using MultiverseCRM.Services.Options;
using System.Text;

namespace MultiverseCRM.Services;

public class GoogleSheetLeadSourceAdapter : ILeadSourceAdapter
{
    private readonly GoogleSheetOptions _opt;
    private readonly ISheetRowTracker _tracker;
    private readonly ILogger<GoogleSheetLeadSourceAdapter> _log;

    public GoogleSheetLeadSourceAdapter(
        IOptions<LeadSourceOptions> opt,
        ISheetRowTracker tracker,
        ILogger<GoogleSheetLeadSourceAdapter> log)
    {
        _opt = opt.Value.GoogleSheet;
        _tracker = tracker;
        _log = log;
    }

    public string SourceName => "Google Form";
  public bool IsEnabled => _opt.Enabled;

   
public async Task<IReadOnlyList<LeadIngestDto>> FetchAsync(CancellationToken ct)
{
    var results = new List<LeadIngestDto>();

    if (!IsEnabled)
        return results;

    if (_opt.Sheets == null || _opt.Sheets.Count == 0)
        throw new InvalidOperationException(
            "Google Sheets is enabled but no spreadsheet is configured.");

    // Load Service Account JSON from file or configuration
    var json = !string.IsNullOrWhiteSpace(_opt.ServiceAccountJsonPath)
        ? await File.ReadAllTextAsync(_opt.ServiceAccountJsonPath, ct)
        : _opt.ServiceAccountJson;

    if (string.IsNullOrWhiteSpace(json))
        throw new InvalidOperationException(
            "Google Service Account JSON is missing.");

    // Create Google credentials
    using var stream = new MemoryStream(
        Encoding.UTF8.GetBytes(json));

    var credential = GoogleCredential
        .FromStream(stream)
        .CreateScoped(SheetsService.Scope.SpreadsheetsReadonly);

    // Initialize Google Sheets API
    var svc = new SheetsService(new BaseClientService.Initializer
    {
        HttpClientInitializer = credential,
        ApplicationName = "MultiverseCRM"
    });

    foreach (var target in _opt.Sheets)
    {
        try
        {
            var response = await svc.Spreadsheets.Values
                .Get(target.SpreadsheetId, target.Range)
                .ExecuteAsync(ct);

            if (response.Values == null || response.Values.Count < 2)
                continue;

            var headers = response.Values[0]
                .Select(v => v?.ToString()?.Trim() ?? "")
                .ToList();

            int Idx(string key) =>
                target.ColumnMap.TryGetValue(key, out var column)
                    ? headers.FindIndex(h =>
                        string.Equals(
                            h,
                            column,
                            StringComparison.OrdinalIgnoreCase))
                    : -1;

            var iTime = Idx("Timestamp");
            var iName = Idx("FullName");
            var iPhone = Idx("Phone");
            var iEmail = Idx("Email");
            var iCity = Idx("City");
            var iBhk = Idx("BHK");
            var iLooking = Idx("LookingFor");
            var iReq = Idx("AdditionalRequirements");
            var iPrice = Idx("Price");

            if (iName < 0 || iPhone < 0)
            {
                throw new InvalidOperationException(
                    $"Required columns Full Name or Mobile Number missing in sheet '{target.Name}'. Headers found: {string.Join(", ", headers)}");
            }

            for (int r = 1; r < response.Values.Count; r++)
            {
                var row = response.Values[r];

                string Get(int index) =>
                    index >= 0 && index < row.Count
                        ? row[index]?.ToString()?.Trim() ?? ""
                        : "";

                var phone = Get(iPhone);

                if (string.IsNullOrWhiteSpace(phone))
                    continue;

                if (await _tracker.IsProcessedAsync(
                    target.SpreadsheetId,
                    r + 1,
                    phone,
                    ct))
                    continue;

                var rawTime = Get(iTime);

                DateTime? sourceTime = null;

                if (DateTime.TryParse(rawTime, out var dt))
                    sourceTime = dt;

                results.Add(new LeadIngestDto
                {
                    FullName = Get(iName),
                    Phone = phone,
                    Email = Get(iEmail),
                    City = Get(iCity),
                    BHK = Get(iBhk),
                    LookingFor = Get(iLooking),
                    AdditionalRequirements = Get(iReq),
                    PriceRaw = Get(iPrice),
                    Source = target.SourceName,
                    ExternalId = $"{target.SpreadsheetId}:{r + 1}",
                    SourceCreatedAt = sourceTime,

                    RawPayload = System.Text.Json.JsonSerializer.Serialize(
                        headers.Select((h, idx) => new
                        {
                            h,
                            v = idx < row.Count
                                ? row[idx]?.ToString()
                                : ""
                        }))
                });
            }
        }
        catch (Exception ex)
        {
            _log.LogError(
                ex,
                "Sheet fetch failed: {Name}",
                target.Name);

            throw;
        }
    }

    return results;
}

   
    public async Task MarkProcessedAsync(IEnumerable<LeadIngestDto> dtos, CancellationToken ct)
    {
        foreach (var dto in dtos)
        {
            if (string.IsNullOrEmpty(dto.ExternalId)) continue;
            var parts = dto.ExternalId.Split(':');
            if (parts.Length != 2) continue;
            if (!int.TryParse(parts[1], out var row)) continue;

            await _tracker.MarkProcessedAsync(parts[0], row, dto.Phone, ct);
        }
    }
}