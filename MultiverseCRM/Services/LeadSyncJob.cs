using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MultiverseCRM.Data;
using MultiverseCRM.Models;
using MultiverseCRM.Services;
using MultiverseCRM.Services.Options;

namespace MultiverseCRM.Services;

public class LeadSyncJob : BackgroundService, ILeadSyncJob
{
    private readonly IServiceScopeFactory _scope;
    private readonly IOptions<LeadSourceOptions> _opt;
    private readonly ILogger<LeadSyncJob> _log;

    public LeadSyncJob(
        IServiceScopeFactory scope,
        IOptions<LeadSourceOptions> opt,
        ILogger<LeadSyncJob> log)
    { _scope = scope; _opt = opt; _log = log; }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        // Startup pe 30s wait — app warm up
        await Task.Delay(TimeSpan.FromSeconds(30), ct);

        var interval = TimeSpan.FromMinutes(
            Math.Max(1, _opt.Value.GoogleSheet.PollIntervalMinutes));

        while (!ct.IsCancellationRequested)
        {
            try { await RunOnceAsync(ct); }
            catch (Exception ex) { _log.LogError(ex, "LeadSync cycle failed"); }
            await Task.Delay(interval, ct);
        }
    }

    public async Task<SyncSummary> RunOnceAsync(CancellationToken ct = default)
    {
        var started = DateTime.UtcNow;
        using var scope = _scope.CreateScope();
        var adapters = scope.ServiceProvider.GetServices<ILeadSourceAdapter>().ToList();
        var ingest = scope.ServiceProvider.GetRequiredService<ILeadIngestionService>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        int fetched = 0, created = 0, skipped = 0, errors = 0, ran = 0;

        foreach (var adapter in adapters)
        {
            if (!adapter.IsEnabled) continue;
            ran++;
            try
            {
                var dtos = await adapter.FetchAsync(ct);
                fetched += dtos.Count;

                if (dtos.Count > 0)
                {
                    var results = await ingest.IngestBatchAsync(dtos, ct);
                    created += results.Count(r => r.Created);
                    skipped += results.Count(r => !r.Created && r.Reason == "duplicate");
                    errors += results.Count(r => !r.Created && r.Reason != "duplicate");

                    await adapter.MarkProcessedAsync(dtos, ct);
                }

                await UpdateStateAsync(db, adapter.SourceName, fetched: dtos.Count,
                    created: created, skipped: skipped, errors: errors, error: null, ct);
            }
            catch (Exception ex)
            {
                _log.LogError(ex, "Adapter {Src} failed", adapter.SourceName);
                await UpdateStateAsync(db, adapter.SourceName, 0, 0, 0, 1, ex.Message, ct);
            }
        }

        return new SyncSummary(ran, fetched, created, skipped, errors,
            DateTime.UtcNow - started);
    }

    private static async Task UpdateStateAsync(
        AppDbContext db, string source,
        int fetched, int created, int skipped, int errors,
        string? error, CancellationToken ct)
    {
        var state = await db.LeadSourceSyncStates
            .FirstOrDefaultAsync(s => s.Source == source, ct);
        if (state == null)
        {
            state = new LeadSourceSyncState { Source = source };
            db.LeadSourceSyncStates.Add(state);
        }
        state.LastSyncAt = DateTime.UtcNow;
        state.TotalFetched += fetched;
        state.TotalCreated += created;
        state.TotalSkipped += skipped;
        state.TotalErrors += errors;
        if (error != null)
        {
            state.LastError = error;
            state.LastErrorAt = DateTime.UtcNow;
        }
        await db.SaveChangesAsync(ct);
    }
}