using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MultiverseCRM.Data;
using MultiverseCRM.Models;
using MultiverseCRM.Services;
using System.Security.Claims;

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
            new(ClaimTypes.Role, user.Role?.Name ?? "User")
        };

        await HttpContext.SignInAsync(
            "MyCookieAuth",
            new ClaimsPrincipal(new ClaimsIdentity(claims, "MyCookieAuth")));

        user.LastLoginAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        var redirectUrl = user.IsSuperAdmin 
            ? Url.Action("Index", "SuperAdmin") 
            : Url.Action("Index", "Dashboard");

        return Json(new { success = true, redirectUrl = redirectUrl });
    }

    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync("MyCookieAuth");
        TempData["Toast"] = "You have been signed out.";
        TempData["ToastTone"] = "success";
        return RedirectToAction("Login", "Account");
    }
}