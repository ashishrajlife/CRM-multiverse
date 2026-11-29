namespace MultiverseCRM.Services;

public record SyncSummary(
    int AdaptersRun, int TotalFetched, int TotalCreated,
    int TotalSkipped, int TotalErrors, TimeSpan Duration);

public interface ILeadSyncJob
{
    Task<SyncSummary> RunOnceAsync(CancellationToken ct = default);
}