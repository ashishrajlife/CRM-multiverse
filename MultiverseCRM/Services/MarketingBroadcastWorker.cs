using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MultiverseCRM.Data;
using MultiverseCRM.Models;

namespace MultiverseCRM.Services;

public sealed class MarketingBroadcastWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly BroadcastSettings _settings;
    private readonly ILogger<MarketingBroadcastWorker> _logger;

    public MarketingBroadcastWorker(
        IServiceScopeFactory scopeFactory,
        IOptions<BroadcastSettings> settings,
        ILogger<MarketingBroadcastWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _settings = settings.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("MarketingBroadcastWorker started (DevMode={DevMode}, BatchSize={BatchSize}).",
            _settings.DevMode, _settings.BatchSize);

        while (!stoppingToken.IsCancellationRequested)
        {
            var processedAny = false;

            try
            {
                processedAny = await ProcessNextBatchAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in MarketingBroadcastWorker loop.");
            }

            if (!processedAny)
            {
                await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
            }
            else if (_settings.BatchDelayMs > 0)
            {
                await Task.Delay(_settings.BatchDelayMs, stoppingToken);
            }
        }
    }

    private async Task<bool> ProcessNextBatchAsync(CancellationToken ct)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var job = await db.MarketingBroadcastJobs
            .IgnoreQueryFilters()
            .Where(j => j.Status == "Queued" || j.Status == "Processing")
            .OrderBy(j => j.Status == "Processing" ? 0 : 1)
            .ThenBy(j => j.Id)
            .FirstOrDefaultAsync(ct);

        if (job == null)
            return false;

        if (job.Status == "Queued")
        {
            job.Status = "Processing";
            job.StartedAtUtc ??= DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
        }

        var batchSize = Math.Clamp(_settings.BatchSize, 10, 500);

        var batchLogs = await db.MarketingBroadcastLogs
            .IgnoreQueryFilters()
            .Where(l => l.JobId == job.Id && l.DeliveryStatus == "Pending")
            .OrderBy(l => l.Id)
            .Take(batchSize)
            .ToListAsync(ct);

        if (batchLogs.Count == 0)
        {
            var counts = await db.MarketingBroadcastLogs
                .IgnoreQueryFilters()
                .Where(l => l.JobId == job.Id)
                .GroupBy(l => l.DeliveryStatus)
                .Select(g => new { Status = g.Key, Count = g.Count() })
                .ToListAsync(ct);

            job.SentCount = counts.FirstOrDefault(x => x.Status == "Sent")?.Count ?? 0;
            job.FailedCount = counts.FirstOrDefault(x => x.Status == "Failed")?.Count ?? 0;
            job.SkippedCount = counts.FirstOrDefault(x => x.Status == "Skipped")?.Count ?? 0;
            job.ProcessedCount = job.SentCount + job.FailedCount + job.SkippedCount;
            job.Status = "Completed";
            job.CompletedAtUtc = DateTime.UtcNow;

            await db.SaveChangesAsync(ct);
            return true;
        }

        var now = DateTime.UtcNow;
        int sentInBatch = 0;
        int skippedInBatch = 0;
        int failedInBatch = 0;

        foreach (var log in batchLogs)
        {
            if (string.IsNullOrWhiteSpace(log.RecipientAddress))
            {
                log.DeliveryStatus = "Skipped";
                log.ErrorMessage = "Missing contact address (phone/email).";
                log.SentAtUtc = now;
                skippedInBatch++;
                continue;
            }

            if (_settings.DevMode)
            {
                // Dev simulation: marks queued leads as Sent with a local mock reference ID
                log.DeliveryStatus = "Sent";
                log.ProviderRef = $"DEV-{job.Channel.ToUpperInvariant()[0]}-{log.Id}";
                log.SentAtUtc = now;
                sentInBatch++;
            }
            else
            {
                // Plug real gateway/SMTP provider here when moving out of DevMode
                log.DeliveryStatus = "Failed";
                log.ErrorMessage = "Live provider gateway not configured (DevMode=false).";
                log.SentAtUtc = now;
                failedInBatch++;
            }
        }

        job.SentCount += sentInBatch;
        job.SkippedCount += skippedInBatch;
        job.FailedCount += failedInBatch;
        job.ProcessedCount = job.SentCount + job.SkippedCount + job.FailedCount;

        await db.SaveChangesAsync(ct);
        return true;
    }
}