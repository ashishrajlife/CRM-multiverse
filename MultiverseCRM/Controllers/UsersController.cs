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
[RequireAnyPermission("users.view", "users.manage")]
public class UsersController : Controller
{
    private readonly AppDbContext _context;
    private readonly ITenantProvider _tenant;
    private readonly IPlanLimitService _limits;
    private readonly ITeamScopeService _teamScope;

    public UsersController(
        AppDbContext context,
        ITenantProvider tenant,
        IPlanLimitService limits,
        ITeamScopeService teamScope)
    {
        _context = context;
        _tenant = tenant;
        _limits = limits;
        _teamScope = teamScope;
    }

    // ─── Permission helpers ─────────────────────────────
    private bool CanManageUsers() =>
        User.FindFirst("IsSuperAdmin")?.Value == "true"
        || User.FindAll("permission").Any(c => c.Value == "users.manage");

    private bool CanViewUsers() =>
        CanManageUsers()
        || User.FindAll("permission").Any(c => c.Value == "users.view");

    private bool IsAdminUser =>
    User.FindFirst("IsSuperAdmin")?.Value == "true"
    || string.Equals(User.FindFirst(ClaimTypes.Role)?.Value, "Admin", StringComparison.OrdinalIgnoreCase)
    || string.Equals(User.FindFirst(ClaimTypes.Role)?.Value, "TenantAdmin", StringComparison.OrdinalIgnoreCase);

    // ─── Index ──────────────────────────────────────────
    [RequireAnyPermission("users.view", "users.manage")]
    public async Task<IActionResult> Index()
    {
        if (!CanViewUsers()) return Forbid();
        if (!_tenant.HasTenant) return RedirectToAction("Login", "Account");

        var tenant = await _context.Tenants
            .IgnoreQueryFilters()
            .Include(t => t.Plan)
            .FirstOrDefaultAsync(t => t.Id == _tenant.TenantId);

        if (tenant == null) return NotFound();

        var usersQuery = _context.Users
        .Include(u => u.Role)
        .AsQueryable();

    // ═══ Team scope filter — Manager sirf apni team ke users ═══
    if (!IsAdminUser)
    {
        var visibleIds = await _teamScope.GetVisibleUserIdsAsync();
        usersQuery = usersQuery.Where(u => visibleIds.Contains(u.Id));
    }

    var users = await usersQuery
        .OrderBy(u => u.RoleId).ThenBy(u => u.Username)
        .ToListAsync();

        var plan = tenant.Plan;
        var currentCount = users.Count;

        ViewBag.Tenant = tenant;
        ViewBag.Plan = plan;
        ViewBag.AllUsers = users; 
        ViewBag.CurrentCount = currentCount;
        ViewBag.MaxUsers = plan?.MaxUsers ?? 0;
        ViewBag.CanAddMore = currentCount < (plan?.MaxUsers ?? 0);
        ViewBag.CanManage = CanManageUsers();   // view ke liye

        return View(users);
    }

    // ─── Add (GET) ──────────────────────────────────────
    [HttpGet]
[RequirePermission("users.manage")]
public async Task<IActionResult> Add()
{
    if (!CanManageUsers()) return Forbid();
    if (!_tenant.HasTenant) return Forbid();

    var tenant = await _context.Tenants.IgnoreQueryFilters()
        .Include(t => t.Plan)
        .FirstOrDefaultAsync(t => t.Id == _tenant.TenantId);

    if (tenant == null) return NotFound();

    if (tenant.Plan == null)
    {
        TempData["Toast"] = "Tenant plan not configured. Contact administrator.";
        TempData["ToastTone"] = "danger";
        return RedirectToAction(nameof(Index));
    }

    var limit = await _limits.CheckUsersAsync();
    if (limit.Reached)
    {
        TempData["LimitReached"] = limit.Message;
        return RedirectToAction(nameof(Index));
    }

    var roles = await _context.Roles
        .Where(r => r.TenantId == _tenant.TenantId && r.Name != "SuperAdmin")
        .OrderBy(r => r.Id)
        .ToListAsync();

            // ═══ Manager dropdown — eligible users (Admin + Manager roles) ═══
    ViewBag.AvailableManagers = await _context.Users
        .Where(u => u.TenantId == _tenant.TenantId
                    && u.IsActive
                    && u.Role.Name != "SuperAdmin")
        .OrderBy(u => u.FullName)
        .Select(u => new
        {
            u.Id,
            Label = u.FullName + " (@" + u.Username + ") — " + u.Role.Name
        })
        .ToListAsync();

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
[RequirePermission("users.manage")]
public async Task<IActionResult> Add(AddUserViewModel vm)
{
    if (!CanManageUsers()) return Forbid();
    if (!_tenant.HasTenant) return Forbid();

    var limit = await _limits.CheckUsersAsync();
    if (limit.Reached)
    {
        TempData["LimitReached"] = limit.Message;
        return RedirectToAction(nameof(Index));
    }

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

        
    // ═══ Manager dropdown — validation fail pe re-load ═══
    ViewBag.AvailableManagers = await _context.Users
        .Where(u => u.TenantId == _tenant.TenantId
                    && u.IsActive
                    && u.Role.Name != "SuperAdmin")
        .OrderBy(u => u.FullName)
        .Select(u => new
        {
            u.Id,
            Label = u.FullName + " (@" + u.Username + ") — " + u.Role.Name
        })
        .ToListAsync();

    if (await _context.Users.AnyAsync(u => u.Username == vm.Username))
        ModelState.AddModelError(nameof(vm.Username), "Username already taken.");

    if (await _context.Users.AnyAsync(u => u.Email == vm.Email))
        ModelState.AddModelError(nameof(vm.Email), "Email already registered.");

    var role = roles.FirstOrDefault(r => r.Id == vm.RoleId);
    if (role == null)
        ModelState.AddModelError(nameof(vm.RoleId), "Invalid role.");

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

    // ═══ ReportsToUserId validation ═══
    if (vm.ReportsToUserId.HasValue && vm.ReportsToUserId.Value > 0)
    {
        var managerExists = await _context.Users
            .AnyAsync(u => u.Id == vm.ReportsToUserId.Value
                && u.TenantId == _tenant.TenantId
                && u.IsActive
                && u.Role.Name != "SuperAdmin");

        if (!managerExists)
            ModelState.AddModelError(nameof(vm.ReportsToUserId), "Selected manager is invalid.");
    }

    if (!ModelState.IsValid)
        return View(vm);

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
        ReportsToUserId = vm.ReportsToUserId, 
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
    [RequireAnyPermission("users.view", "users.manage")]
    public async Task<IActionResult> Edit(int id)
    {
        if (!CanViewUsers()) return Forbid();
        if (!_tenant.HasTenant) return Forbid();

        var user = await _context.Users
            .Include(u => u.Role)
            .FirstOrDefaultAsync(u => u.Id == id);

        if (user == null) return NotFound();
        if (user.IsSuperAdmin) return Forbid();

        ViewBag.User = user;
        ViewBag.AvailableRoles = await _context.Roles
            .Where(r => r.TenantId == _tenant.TenantId && r.Name != "SuperAdmin")
            .OrderBy(r => r.Id)
            .ToListAsync();

        // ═══ Manager dropdown — eligible users (Admin + Manager roles) ═══
        ViewBag.AvailableManagers = await _context.Users
            .Where(u => u.TenantId == _tenant.TenantId
                        && u.IsActive
                        && u.Id != id
                        && u.Role.Name != "SuperAdmin")
            .OrderBy(u => u.FullName)
            .Select(u => new {
                u.Id,
                Label = u.FullName + " (@" + u.Username + ") — " + u.Role.Name
            })
            .ToListAsync();

        ViewBag.CanManage = CanManageUsers();

        return View();
    }


    // ─── Edit (POST) ────────────────────────────────────
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequirePermission("users.manage")]
    public async Task<IActionResult> Edit(int id, string fullName, string email,
        int roleId, string? newPassword, bool isActive, int? reportsToUserId)
    {
        if (!CanManageUsers()) return Forbid();
        if (!_tenant.HasTenant) return Forbid();

        var user = await _context.Users.FirstOrDefaultAsync(u => u.Id == id);
        if (user == null) return NotFound();
        if (user.IsSuperAdmin) return Forbid();

        if (await _context.Users.AnyAsync(u => u.Email == email && u.Id != id))
        {
            TempData["Toast"] = "Email already registered.";
            TempData["ToastTone"] = "danger";
            return RedirectToAction(nameof(Edit), new { id });
        }

        var role = await _context.Roles.FirstOrDefaultAsync(r =>
            r.Id == roleId && r.TenantId == _tenant.TenantId && r.Name != "SuperAdmin");
        if (role == null)
        {
            TempData["Toast"] = "Invalid role.";
            TempData["ToastTone"] = "danger";
            return RedirectToAction(nameof(Edit), new { id });
        }

        // ═══ ReportsToUserId update ═══
        if (reportsToUserId.HasValue && reportsToUserId.Value > 0)
        {
            // Validate: manager exists in same tenant, active, not self
            var manager = await _context.Users
                .FirstOrDefaultAsync(u => u.Id == reportsToUserId.Value
                    && u.TenantId == _tenant.TenantId
                    && u.IsActive
                    && u.Id != id);

            if (manager == null)
            {
                TempData["Toast"] = "Invalid manager selected.";
                TempData["ToastTone"] = "danger";
                return RedirectToAction(nameof(Edit), new { id });
            }

            // ═══ Cycle check — manager is not below this user ═══
            if (await CreatesReportingCycleAsync(user.Id, manager.Id))
            {
                TempData["Toast"] = "Cannot set manager — would create a reporting cycle.";
                TempData["ToastTone"] = "danger";
                return RedirectToAction(nameof(Edit), new { id });
            }

            user.ReportsToUserId = manager.Id;
        }
        else
        {
            user.ReportsToUserId = null;
        }

        user.FullName = fullName.Trim();
        user.Email = email.Trim();
        user.RoleId = roleId;
        user.IsActive = isActive;

        if (!string.IsNullOrWhiteSpace(newPassword) && newPassword.Length >= 6)
            user.PasswordHash = newPassword;

        await _context.SaveChangesAsync();

        TempData["Toast"] = $"User '{user.Username}' updated.";
        TempData["ToastTone"] = "success";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Checks if setting user's manager to managerId would create a cycle.</summary>
    private async Task<bool> CreatesReportingCycleAsync(int userId, int managerId)
    {
        if (userId == managerId) return true;

        var map = await _context.Users
            .Where(u => u.TenantId == _tenant.TenantId)
            .Select(u => new { u.Id, u.ReportsToUserId })
            .ToDictionaryAsync(x => x.Id, x => x.ReportsToUserId);

        var visited = new HashSet<int>();
        var current = managerId;

        while (visited.Add(current))
        {
            if (current == userId) return true;
            if (!map.TryGetValue(current, out var parent) || parent is null)
                return false;
            current = parent.Value;
        }
        return false;
    }

    // ─── Deactivate ─────────────────────────────────────
    [HttpPost]
    [RequirePermission("users.manage")]
    public async Task<IActionResult> Deactivate(int id)
    {
        if (!CanManageUsers()) return Forbid();

        var user = await _context.Users.FirstOrDefaultAsync(u => u.Id == id);
        if (user == null) return NotFound();
        if (user.IsSuperAdmin) return Json(new { success = false, message = "Cannot deactivate Super Admin." });

        var currentUserId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (currentUserId == id.ToString())
            return Json(new { success = false, message = "Cannot deactivate yourself." });

        user.IsActive = false;
        await _context.SaveChangesAsync();

        return Json(new { success = true, message = $"User '{user.Username}' deactivated." });
    }

    // ─── Activate ───────────────────────────────────────
    [HttpPost]
    [RequirePermission("users.manage")]
    public async Task<IActionResult> Activate(int id)
    {
        if (!CanManageUsers()) return Forbid();

        var user = await _context.Users.FirstOrDefaultAsync(u => u.Id == id);
        if (user == null) return NotFound();

        user.IsActive = true;
        await _context.SaveChangesAsync();

        return Json(new { success = true, message = $"User '{user.Username}' activated." });
    }
}