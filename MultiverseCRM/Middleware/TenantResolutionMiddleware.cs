using Microsoft.EntityFrameworkCore;
using MultiverseCRM.Data;
using MultiverseCRM.Services;

namespace MultiverseCRM.Middleware;

public class TenantResolutionMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<TenantResolutionMiddleware> _logger;

    public TenantResolutionMiddleware(RequestDelegate next, ILogger<TenantResolutionMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context, AppDbContext db, ITenantProvider tenantProvider)
    {
        // Strategy 1: authenticated user ke claim se tenant lo
        if (context.User.Identity?.IsAuthenticated == true)
        {
            var tid = context.User.FindFirst("TenantId")?.Value;
            var sub = context.User.FindFirst("TenantSubdomain")?.Value;
            if (int.TryParse(tid, out var id) && id > 0)
            {
                tenantProvider.SetTenant(id, sub ?? "");
                await _next(context);
                return;
            }
        }

        // Strategy 2: subdomain se resolve karo (login/signup ke liye)
        var host = context.Request.Host.Host; // acme.multiversecrm.com
        var subdomain = host.Split('.').FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(subdomain) &&
            subdomain != "www" && subdomain != "localhost" && subdomain != "multiversecrm")
        {
            var tenant = await db.Tenants.AsNoTracking()
                .FirstOrDefaultAsync(t => t.Subdomain == subdomain && t.IsActive);

            if (tenant != null)
            {
                tenantProvider.SetTenant(tenant.Id, tenant.Subdomain);
                context.Items["Tenant"] = tenant; // view/controllers ke liye
            }
        }

        await _next(context);
    }
}