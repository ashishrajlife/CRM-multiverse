using MultiverseCRM.Services.Dtos;

namespace MultiverseCRM.Services;

public interface ILeadIngestionService
{
    Task<IngestResult> IngestAsync(LeadIngestDto dto, CancellationToken ct = default);
    Task<IReadOnlyList<IngestResult>> IngestBatchAsync(
        IEnumerable<LeadIngestDto> dtos, CancellationToken ct = default);
}