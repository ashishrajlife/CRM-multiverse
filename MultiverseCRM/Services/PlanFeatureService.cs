
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MultiverseCRM.Data;

namespace MultiverseCRM.Services;

public class PlanFeatureService : IPlanFeatureService
{
    private readonly AppDbContext _context;
    private readonly ITenantProvider _tenant;

    public PlanFeatureService(
        AppDbContext context,
        ITenantProvider tenant)
    {
        _context = context;
        _tenant = tenant;
    }

    public async Task<Dictionary<string, bool>> GetFeaturesAsync()
    {
        var tenant = await _context.Tenants.IgnoreQueryFilters()
            .Include(t => t.Plan)
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == _tenant.TenantId);

        var json = tenant?.Plan?.FeaturesJson;

        // NULL/empty = SuperPlan ya "all features" plan
        if (string.IsNullOrWhiteSpace(json))
        {
            return new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase)
            {
                ["Integrations"] = true,
                ["Marketing"] = true,
                ["Ads"] = true,
                ["Attendance"] = true,
                ["Financial"] = true,
                ["CallBook"] = true
            };
        }

        try
        {
            var parsed = JsonSerializer.Deserialize<Dictionary<string, bool>>(json);
            return parsed != null
                ? new Dictionary<string, bool>(parsed, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        }
        catch (JsonException)
        {
            // Corrupt JSON = sab band (safe default)
            return new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        }
    }
}
