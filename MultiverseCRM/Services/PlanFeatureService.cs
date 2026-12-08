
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
        var tenantId = _tenant.TenantId;

        if (tenantId <= 0)
            return new Dictionary<string, bool>();

        var json = await _context.Tenants
            .Where(t => t.Id == tenantId)
            .Select(t => t.Plan != null ? t.Plan.FeaturesJson : null)
            .FirstOrDefaultAsync();

        if (string.IsNullOrWhiteSpace(json))
            return new Dictionary<string, bool>();

        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, bool>>(json)
                   ?? new Dictionary<string, bool>();
        }
        catch (JsonException)
        {
            return new Dictionary<string, bool>();
        }
    }
}
