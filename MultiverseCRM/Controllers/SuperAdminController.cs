using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MultiverseCRM.Data;

namespace MultiverseCRM.Controllers;

[Authorize]
public class SuperAdminController : Controller
{
    private readonly AppDbContext _context;

    public SuperAdminController(AppDbContext context) => _context = context;

    private bool IsSuperAdmin() =>
        User.FindFirst("IsSuperAdmin")?.Value == "true";

    public async Task<IActionResult> Index()
    {
        if (!IsSuperAdmin()) return Forbid();

        var tenants = await _context.Tenants
            .IgnoreQueryFilters()
            .OrderByDescending(t => t.CreatedAt)
            .ToListAsync();

        var stats = new List<dynamic>();
        foreach (var t in tenants)
        {
            stats.Add(new
            {
                Tenant = t,
                Users = await _context.Users.IgnoreQueryFilters().CountAsync(u => u.TenantId == t.Id),
                Leads = await _context.Leads.IgnoreQueryFilters().CountAsync(l => l.TenantId == t.Id),
                Deals = await _context.Deals.IgnoreQueryFilters().CountAsync(d => d.TenantId == t.Id),
                Projects = await _context.Projects.IgnoreQueryFilters().CountAsync(p => p.TenantId == t.Id),
            });
        }

        ViewBag.Stats = stats;
        return View();
    }
}