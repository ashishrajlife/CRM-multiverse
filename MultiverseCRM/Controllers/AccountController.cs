using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MultiverseCRM.Data;
using MultiverseCRM.Models;
using MultiverseCRM.Services;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;

namespace MultiverseCRM.Controllers;

public class AccountController : Controller
{
    private readonly AppDbContext _context;
    private readonly ITenantProvider _tenant;

    public AccountController(AppDbContext context, ITenantProvider tenant)
    {
        _context = context;
        _tenant = tenant;
    }

    [HttpGet]
    public IActionResult Login()
    {
        if (User.Identity?.IsAuthenticated == true)
            return RedirectToAction("Index", "Dashboard");
        return View();
    }

    [HttpPost]
    public async Task<IActionResult> Login(string company, string username, string password)
    {
        var tenant = await _context.Tenants.IgnoreQueryFilters()
            .FirstOrDefaultAsync(t => t.Subdomain == company.ToLower().Trim() && t.IsActive);

        if (tenant == null)
            return Json(new { success = false, message = "Company not found." });

        _tenant.SetTenant(tenant.Id, tenant.Subdomain);

        var user = await _context.Users
            .IgnoreQueryFilters()
            .Include(u => u.Role)
            .FirstOrDefaultAsync(u => u.TenantId == tenant.Id
                                && u.Username == username
                                && u.IsActive);

        if (user == null || user.PasswordHash != password)
            return Json(new { success = false, message = "Invalid username or password." });

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(ClaimTypes.Name, user.Username),
            new("FullName", user.FullName),
            new("TenantId", user.TenantId.ToString()),
            new("TenantName", tenant.Name),
            new("IsSuperAdmin", user.IsSuperAdmin.ToString().ToLower()),
            new(ClaimTypes.Role, user.Role?.Name ?? "User"),
            new Claim("UserId", user.Id.ToString()),
            new Claim("CompanyName", tenant?.Name ?? ""),
        };

        var roleName = user.Role?.Name ?? "";

        int hierarchyLevel;
        if (string.Equals(roleName, "Admin", StringComparison.OrdinalIgnoreCase))
        {
            hierarchyLevel = 1;
        }
        else if (user.Role?.Level > 0)
        {
            hierarchyLevel = user.Role.Level;
        }
        else
        {
            hierarchyLevel = RoleTemplates.Templates.TryGetValue(roleName, out var tpl)
                ? tpl.Level
                : 3;
        }

        var dataScope = !string.IsNullOrWhiteSpace(user.Role?.DataScope)
            ? user.Role!.DataScope
            : (RoleTemplates.Templates.TryGetValue(roleName, out var t2) ? t2.DataScope : "Own");

        if (string.Equals(roleName, "Admin", StringComparison.OrdinalIgnoreCase))
        {
            dataScope = "All";
        }

        claims.Add(new Claim("HierarchyLevel", hierarchyLevel.ToString()));
        claims.Add(new Claim("DataScope", dataScope));

        // ═══ Permissions claims: role permissions ∪ user extra permissions ═══
        if (!user.IsSuperAdmin)
        {
            var rolePermissions = await _context.RolePermissions
                .Where(rp => rp.RoleId == user.RoleId)
                .Include(rp => rp.Permission)
                .Select(rp => rp.Permission.Key)
                .ToListAsync();

            var userPermissions = await _context.UserPermissions
                .Where(up => up.UserId == user.Id)
                .Include(up => up.Permission)
                .Select(up => up.Permission.Key)
                .ToListAsync();

            var allPermissions = rolePermissions
                .Concat(userPermissions)
                .Distinct(StringComparer.OrdinalIgnoreCase);

            foreach (var perm in allPermissions)
                claims.Add(new Claim("permission", perm));
        }

        await HttpContext.SignInAsync(
            "MyCookieAuth",
            new ClaimsPrincipal(new ClaimsIdentity(claims, "MyCookieAuth")));

        user.LastLoginAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        if (!user.IsSuperAdmin)
            TempData["ShowPlanWarning"] = "1";

        var redirectUrl = user.IsSuperAdmin
            ? Url.Action("Index", "SuperAdmin")
            : Url.Action("Index", "Dashboard");

        return Json(new
        {
            success = true,
            redirectUrl = redirectUrl,
            fullName = user.FullName,
            tenantName = tenant.Name,
            role = user.Role?.Name ?? "User"
        });
    }

    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync("MyCookieAuth");
        TempData["ToastTone"] = "success";
        return RedirectToAction("Login", "Account");
    }

    [Authorize]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public IActionResult RequestUpgrade()
    {
        return Json(new { success = true });
    }

    [HttpGet]
    public IActionResult AccessDenied()
    {
        return View();
    }

    [Authorize]
    [HttpGet]
    public IActionResult DebugClaims()
    {
        var claims = User.Claims.Select(c => new { c.Type, c.Value }).ToList();
        return Json(claims);
    }
}