using MultiverseCRM.Services.Dtos;

namespace MultiverseCRM.Services;

public interface ILeadSourceAdapter
{
    string SourceName { get; }
    bool IsEnabled { get; }

    Task<IReadOnlyList<LeadIngestDto>> FetchAsync(CancellationToken ct);
    Task MarkProcessedAsync(IEnumerable<LeadIngestDto> dtos, CancellationToken ct);
}