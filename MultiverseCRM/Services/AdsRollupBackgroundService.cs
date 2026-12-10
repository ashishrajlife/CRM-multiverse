using Microsoft.EntityFrameworkCore;
using MultiverseCRM.Data;

namespace MultiverseCRM.Services;

public class AdsRollupBackgroundService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<AdsRollupBackgroundService> _logger;

    public AdsRollupBackgroundService(IServiceScopeFactory scopeFactory, ILogger<AdsRollupBackgroundService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(30));

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ReconcileRollupsAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "AdsRollupBackgroundService failed during scheduled reconciliation.");
            }

            await timer.WaitForNextTickAsync(stoppingToken);
        }
    }

    private async Task ReconcileRollupsAsync(CancellationToken ct)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var logRollups = await db.AdMetricLogs
            .IgnoreQueryFilters()
            .GroupBy(m => new { m.TenantId, m.AdItemId })
            .Select(g => new
            {
                g.Key.TenantId,
                g.Key.AdItemId,
                Spend = g.Sum(x => x.Spend),
                Impressions = g.Sum(x => x.Impressions),
                Clicks = g.Sum(x => x.Clicks)
            })
            .ToListAsync(ct);

        if (logRollups.Count == 0) return;

        var adIds = logRollups.Select(r => r.AdItemId).Distinct().ToList();
        var ads = await db.AdItems
            .IgnoreQueryFilters()
            .Where(a => adIds.Contains(a.Id))
            .ToDictionaryAsync(a => (a.TenantId, a.Id), ct);

        var updated = 0;
        foreach (var r in logRollups)
        {
            if (!ads.TryGetValue((r.TenantId, r.AdItemId), out var ad)) continue;
            if (ad.TotalSpend != r.Spend || ad.Impressions != r.Impressions || ad.Clicks != r.Clicks)
            {
                ad.TotalSpend = r.Spend;
                ad.Impressions = r.Impressions;
                ad.Clicks = r.Clicks;
                ad.UpdatedAt = DateTime.UtcNow;
                updated++;
            }
        }

        if (updated > 0)
        {
            await db.SaveChangesAsync(ct);
            _logger.LogInformation("Reconciled {Count} ad metric rollups in background.", updated);
        }
    }
}