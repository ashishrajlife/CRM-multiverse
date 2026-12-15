using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MultiverseCRM.Data;
using MultiverseCRM.Middleware;
using MultiverseCRM.Models;
using MultiverseCRM.Services;
using MultiverseCRM.ViewModels;
using System.Security.Claims;

namespace MultiverseCRM.Controllers;

[Authorize]
[RequirePermission("users.manage")]
public class UsersController : Controller
{
    private readonly AppDbContext _context;
    private readonly ITenantProvider _tenant;
    private readonly IPlanLimitService _limits;

    public UsersController(AppDbContext context, ITenantProvider tenant, IPlanLimitService limits)
    {
        _context = context;
        _tenant = tenant;
        _limits = limits;
    }
    private bool IsAdmin() =>
    User.FindFirst("IsSuperAdmin")?.Value == "true"
    || User.FindAll("permission").Any(c => c.Value == "users.manage");

    // ─── Index ──────────────────────────────────────────
    public async Task<IActionResult> Index()
    {
        if (!IsAdmin()) return Forbid();
        if (!_tenant.HasTenant) return RedirectToAction("Login", "Account");

        var tenant = await _context.Tenants
            .IgnoreQueryFilters()
            .Include(t => t.Plan)
            .FirstOrDefaultAsync(t => t.Id == _tenant.TenantId);

        if (tenant == null) return NotFound();

        var users = await _context.Users
            .Include(u => u.Role)
            .OrderBy(u => u.RoleId).ThenBy(u => u.Username)
            .ToListAsync();

        var plan = tenant.Plan;
        var currentCount = users.Count;

        ViewBag.Tenant = tenant;
        ViewBag.Plan = plan;
        ViewBag.CurrentCount = currentCount;
        ViewBag.MaxUsers = plan?.MaxUsers ?? 0;
        ViewBag.CanAddMore = currentCount < (plan?.MaxUsers ?? 0);

        return View(users);
    }

    // ─── Add (GET) ──────────────────────────────────────
    [HttpGet]
    public async Task<IActionResult> Add()
    {
        if (!IsAdmin()) return Forbid();
        if (!_tenant.HasTenant) return Forbid();

        // Plan limit check
        var tenant = await _context.Tenants.IgnoreQueryFilters()
            .Include(t => t.Plan)
            .FirstOrDefaultAsync(t => t.Id == _tenant.TenantId);

        if (tenant == null) return NotFound();

        // Plan validation
        if (tenant.Plan == null)
        {
            TempData["Toast"] = "Tenant plan not configured. Contact administrator.";
            TempData["ToastTone"] = "danger";
            return RedirectToAction(nameof(Index));
        }

        var currentCount = await _context.Users.CountAsync();
        var limit = await _limits.CheckUsersAsync();
        if (limit.Reached)
        {
            TempData["LimitReached"] = limit.Message;
            return RedirectToAction(nameof(Index));
        }

        // Defensive: Admin role ka level 1 aur scope All ensure karein
        var roles = await _context.Roles
            .Where(r => r.TenantId == _tenant.TenantId && r.Name != "SuperAdmin")
            .OrderBy(r => r.Id)
            .ToListAsync();

        var adminRole = roles.FirstOrDefault(r =>
            string.Equals(r.Name, "Admin", StringComparison.OrdinalIgnoreCase));
        if (adminRole != null && (adminRole.Level != 1 || adminRole.DataScope != "All"))
        {
            adminRole.Level = 1;
            adminRole.DataScope = "All";
            await _context.SaveChangesAsync();
        }

        var vm = new AddUserViewModel
        {
            AvailableRoles = roles
                .Select(r => new RoleOption
                {
                    Id = r.Id,
                    Name = r.Name,
                    Description = r.Description
                })
                .ToList()
        };

        return View(vm);
    }

    // ─── Add (POST) ─────────────────────────────────────
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Add(AddUserViewModel vm)
    {
        if (!IsAdmin()) return Forbid();
        if (!_tenant.HasTenant) return Forbid();

        // Plan limit check
        var limit = await _limits.CheckUsersAsync();
        if (limit.Reached)
        {
            TempData["LimitReached"] = limit.Message;
            return RedirectToAction(nameof(Index));
        }

        // Reload roles (tenant-specific)
        var roles = await _context.Roles
            .Where(r => r.TenantId == _tenant.TenantId && r.Name != "SuperAdmin")
            .OrderBy(r => r.Id)
            .ToListAsync();

        vm.AvailableRoles = roles
            .Select(r => new RoleOption
            {
                Id = r.Id,
                Name = r.Name,
                Description = r.Description
            })
            .ToList();

        // Duplicate username/email within tenant
        if (await _context.Users.AnyAsync(u => u.Username == vm.Username))
            ModelState.AddModelError(nameof(vm.Username), "Username already taken.");

        if (await _context.Users.AnyAsync(u => u.Email == vm.Email))
            ModelState.AddModelError(nameof(vm.Email), "Email already registered.");

        // Role validation
        var role = roles.FirstOrDefault(r => r.Id == vm.RoleId);
        if (role == null)
            ModelState.AddModelError(nameof(vm.RoleId), "Invalid role.");

        // Plan validation
        var tenant = await _context.Tenants.IgnoreQueryFilters()
            .Include(t => t.Plan)
            .FirstOrDefaultAsync(t => t.Id == _tenant.TenantId);

        if (tenant?.Plan == null)
        {
            ModelState.AddModelError("", "Tenant plan not configured. Contact administrator.");
            return View(vm);
        }

        var currentCount = await _context.Users.CountAsync();
        if (tenant.Plan != null && currentCount >= tenant.Plan.MaxUsers)
            ModelState.AddModelError("", $"Plan limit reached ({tenant.Plan.MaxUsers} users).");

        if (!ModelState.IsValid)
            return View(vm);

        // Defensive: Admin role ka level 1 aur scope All ensure karein
        if (role != null && string.Equals(role.Name, "Admin", StringComparison.OrdinalIgnoreCase)
            && (role.Level != 1 || role.DataScope != "All"))
        {
            role.Level = 1;
            role.DataScope = "All";
            await _context.SaveChangesAsync();
        }

        var user = new User
        {
            TenantId = _tenant.TenantId,
            Username = vm.Username.Trim(),
            Email = vm.Email.Trim(),
            PasswordHash = vm.Password,
            FullName = vm.FullName.Trim(),
            RoleId = vm.RoleId,
            IsActive = true,
            IsSuperAdmin = false,
            CreatedAt = DateTime.UtcNow
        };

        _context.Users.Add(user);
        await _context.SaveChangesAsync();

        TempData["Toast"] = $"User '{user.Username}' created successfully.";
        TempData["ToastTone"] = "success";
        return RedirectToAction(nameof(Index));
    }

    // ─── Edit (GET) ─────────────────────────────────────
    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        if (!IsAdmin()) return Forbid();
        if (!_tenant.HasTenant) return Forbid();

        var user = await _context.Users
            .Include(u => u.Role)
            .FirstOrDefaultAsync(u => u.Id == id);

        if (user == null) return NotFound();
        if (user.IsSuperAdmin) return Forbid();   // Super admin ko tenant admin edit nahi kar sakta

        ViewBag.User = user;
        ViewBag.AvailableRoles = await _context.Roles
            .Where(r => r.TenantId == _tenant.TenantId && r.Name != "SuperAdmin")
            .OrderBy(r => r.Id)
            .ToListAsync();

        return View();
    }

    // ─── Edit (POST) ────────────────────────────────────
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, string fullName, string email, 
        int roleId, string? newPassword, bool isActive)
    {
        if (!IsAdmin()) return Forbid();
        if (!_tenant.HasTenant) return Forbid();

        var user = await _context.Users.FirstOrDefaultAsync(u => u.Id == id);
        if (user == null) return NotFound();
        if (user.IsSuperAdmin) return Forbid();

        // Duplicate email check
        if (await _context.Users.AnyAsync(u => u.Email == email && u.Id != id))
        {
            TempData["Toast"] = "Email already registered.";
            TempData["ToastTone"] = "danger";
            return RedirectToAction(nameof(Edit), new { id });
        }

        // Role validation
        var role = await _context.Roles.FirstOrDefaultAsync(r =>
            r.Id == roleId && r.TenantId == _tenant.TenantId && r.Name != "SuperAdmin");
        if (role == null)
        {
            TempData["Toast"] = "Invalid role.";
            TempData["ToastTone"] = "danger";
            return RedirectToAction(nameof(Edit), new { id });
        }

        user.FullName = fullName.Trim();
        user.Email = email.Trim();
        user.RoleId = roleId;
        user.IsActive = isActive;

        if (!string.IsNullOrWhiteSpace(newPassword) && newPassword.Length >= 6)
            user.PasswordHash = newPassword;   // plain text (temporary)

        await _context.SaveChangesAsync();

        TempData["Toast"] = $"User '{user.Username}' updated.";
        TempData["ToastTone"] = "success";
        return RedirectToAction(nameof(Index));
    }

    // ─── Deactivate ─────────────────────────────────────
    [HttpPost]
    public async Task<IActionResult> Deactivate(int id)
    {
        if (!IsAdmin()) return Forbid();

        var user = await _context.Users.FirstOrDefaultAsync(u => u.Id == id);
        if (user == null) return NotFound();
        if (user.IsSuperAdmin) return Json(new { success = false, message = "Cannot deactivate Super Admin." });

        // Prevent self-deactivation
        var currentUserId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (currentUserId == id.ToString())
            return Json(new { success = false, message = "Cannot deactivate yourself." });

        user.IsActive = false;
        await _context.SaveChangesAsync();

        return Json(new { success = true, message = $"User '{user.Username}' deactivated." });
    }

    // ─── Activate ───────────────────────────────────────
    [HttpPost]
    public async Task<IActionResult> Activate(int id)
    {
        if (!IsAdmin()) return Forbid();

        var user = await _context.Users.FirstOrDefaultAsync(u => u.Id == id);
        if (user == null) return NotFound();

        user.IsActive = true;
        await _context.SaveChangesAsync();

        return Json(new { success = true, message = $"User '{user.Username}' activated." });
    }
}