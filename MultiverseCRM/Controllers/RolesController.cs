using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MultiverseCRM.Data;
using MultiverseCRM.Middleware;
using MultiverseCRM.Models;
using MultiverseCRM.Services;
using MultiverseCRM.ViewModels;

namespace MultiverseCRM.Controllers;

[Authorize]
[RequirePermission("users.manage")]
public class RolesController : Controller
{
    private readonly AppDbContext _context;
    private readonly ITenantProvider _tenant;

    public RolesController(AppDbContext context, ITenantProvider tenant)
    {
        _context = context;
        _tenant = tenant;
    }

    // ─── Permission groups (registry-based, sync) ───────────────
    private static List<PermissionGroup> GetPermissionGroups()
    {
        var grouped = PermissionRegistry.GroupedByModule();
        var groups = new List<PermissionGroup>();

        // Module order follow karo (ModuleRegistry.All ki order)
        foreach (var m in PermissionRegistry.Modules)
        {
            if (!grouped.Contains(m.Key)) continue;
            groups.Add(new PermissionGroup
            {
                Module = m.Key,
                Label = m.Label,
                Permissions = grouped[m.Key]
                    .Select(p => new PermissionOption
                    {
                        Key = p.Key,
                        Description = p.Description
                    })
                    .ToList()
            });
        }

        // "Admin" module ModuleRegistry mein nahi hai — alag se add
        var adminDefs = PermissionRegistry.All
            .Where(p => p.Module.Equals("Admin", StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (adminDefs.Count > 0)
        {
            groups.Add(new PermissionGroup
            {
                Module = "Admin",
                Label = "Admin & Settings",
                Permissions = adminDefs
                    .Select(p => new PermissionOption
                    {
                        Key = p.Key,
                        Description = p.Description
                    })
                    .ToList()
            });
        }

        return groups;
    }

    // ─── Index ──────────────────────────────────────────────────
    public async Task<IActionResult> Index()
    {
        if (!_tenant.HasTenant) return RedirectToAction("Login", "Account");

        var roles = await _context.Roles
            .Include(r => r.Permissions)
            .ThenInclude(rp => rp.Permission)
            .OrderBy(r => r.Id)
            .ToListAsync();

        return View(roles);
    }

    // ─── Add (GET) ──────────────────────────────────────────────
    [HttpGet]
    public IActionResult Add()
    {
        if (!_tenant.HasTenant) return Forbid();

        var vm = new RoleEditViewModel
        {
            PermissionGroups = GetPermissionGroups()
        };
        return View(vm);
    }

    // ─── Add (POST) ─────────────────────────────────────────────
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Add(RoleEditViewModel vm)
    {
        if (!_tenant.HasTenant) return Forbid();

        vm.PermissionGroups = GetPermissionGroups();

        var name = (vm.Name ?? "").Trim();
        if (string.IsNullOrWhiteSpace(name))
            ModelState.AddModelError(nameof(vm.Name), "Role name is required.");

        if (name.Length > 50)
            ModelState.AddModelError(nameof(vm.Name), "Role name is too long (max 50 chars).");

        if (name.Equals("Admin", StringComparison.OrdinalIgnoreCase))
            ModelState.AddModelError(nameof(vm.Name), "Admin role already exists and cannot be duplicated.");

        if (await _context.Roles.AnyAsync(r => r.Name.ToLower() == name.ToLower()))
            ModelState.AddModelError(nameof(vm.Name), "A role with this name already exists.");

        var allKeys = PermissionRegistry.All
            .Select(p => p.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var perms = (vm.Permissions ?? new List<string>())
            .Where(k => allKeys.Contains(k))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (!ModelState.IsValid)
        {
            vm.Permissions = perms;
            return View(vm);
        }

        var role = new Role
        {
            TenantId = _tenant.TenantId,
            Name = name,
            Description = string.IsNullOrWhiteSpace(vm.Description) ? null : vm.Description.Trim(),
            DataScope = "Own",
            IsSystem = false
        };
        _context.Roles.Add(role);
        await _context.SaveChangesAsync();

        var permMap = await _context.Permissions.ToDictionaryAsync(p => p.Key, p => p.Id);
        foreach (var key in perms)
        {
            if (permMap.TryGetValue(key, out var pid))
                _context.RolePermissions.Add(new RolePermission { RoleId = role.Id, PermissionId = pid });
        }
        await _context.SaveChangesAsync();

        TempData["Toast"] = $"Role '{role.Name}' created.";
        TempData["ToastTone"] = "success";
        return RedirectToAction(nameof(Index));
    }

    // ─── Edit (GET) ─────────────────────────────────────────────
    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        if (!_tenant.HasTenant) return Forbid();

        var role = await _context.Roles
            .Include(r => r.Permissions)
            .ThenInclude(rp => rp.Permission)
            .FirstOrDefaultAsync(r => r.Id == id);
        if (role == null) return NotFound();

        if (role.IsSystem || role.Name.Equals("Admin", StringComparison.OrdinalIgnoreCase))
        {
            TempData["Toast"] = "Admin role cannot be edited.";
            TempData["ToastTone"] = "danger";
            return RedirectToAction(nameof(Index));
        }

        var vm = new RoleEditViewModel
        {
            Id = role.Id,
            Name = role.Name,
            Description = role.Description,
            IsSystem = role.IsSystem,
            Permissions = role.Permissions
                .Where(rp => rp.Permission != null)
                .Select(rp => rp.Permission.Key)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList(),
            PermissionGroups = GetPermissionGroups()
        };
        return View(vm);
    }

    // ─── Edit (POST) ────────────────────────────────────────────
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, RoleEditViewModel vm)
    {
        if (!_tenant.HasTenant) return Forbid();

        vm.PermissionGroups = GetPermissionGroups();

        var role = await _context.Roles
            .Include(r => r.Permissions)
            .FirstOrDefaultAsync(r => r.Id == id);
        if (role == null) return NotFound();

        if (role.IsSystem || role.Name.Equals("Admin", StringComparison.OrdinalIgnoreCase))
        {
            TempData["Toast"] = "Admin role cannot be edited.";
            TempData["ToastTone"] = "danger";
            return RedirectToAction(nameof(Index));
        }

        var name = (vm.Name ?? "").Trim();
        if (string.IsNullOrWhiteSpace(name))
            ModelState.AddModelError(nameof(vm.Name), "Role name is required.");

        if (name.Length > 50)
            ModelState.AddModelError(nameof(vm.Name), "Role name is too long (max 50 chars).");

        if (name.Equals("Admin", StringComparison.OrdinalIgnoreCase))
            ModelState.AddModelError(nameof(vm.Name), "Role cannot be renamed to Admin.");

        if (await _context.Roles.AnyAsync(r => r.Id != id && r.Name.ToLower() == name.ToLower()))
            ModelState.AddModelError(nameof(vm.Name), "A role with this name already exists.");

        var allKeys = PermissionRegistry.All
            .Select(p => p.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var perms = (vm.Permissions ?? new List<string>())
            .Where(k => allKeys.Contains(k))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (!ModelState.IsValid)
        {
            vm.Id = id;
            vm.Name = name;
            vm.Permissions = perms;
            vm.IsSystem = role.IsSystem;
            return View(vm);
        }

        role.Name = name;
        role.Description = string.IsNullOrWhiteSpace(vm.Description) ? null : vm.Description.Trim();

        var permMap = await _context.Permissions.ToDictionaryAsync(p => p.Key, p => p.Id);
        var desiredPermIds = perms
            .Where(k => permMap.ContainsKey(k))
            .Select(k => permMap[k])
            .ToHashSet();

        var existingPermIds = role.Permissions
            .Select(rp => rp.PermissionId)
            .ToHashSet();

        foreach (var rp in role.Permissions.Where(rp => !desiredPermIds.Contains(rp.PermissionId)).ToList())
            _context.RolePermissions.Remove(rp);

        foreach (var pid in desiredPermIds.Where(pid => !existingPermIds.Contains(pid)))
            _context.RolePermissions.Add(new RolePermission { RoleId = role.Id, PermissionId = pid });

        await _context.SaveChangesAsync();

        TempData["Toast"] = $"Role '{role.Name}' updated.";
        TempData["ToastTone"] = "success";
        return RedirectToAction(nameof(Index));
    }

    // ─── Delete ─────────────────────────────────────────────────
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        if (!_tenant.HasTenant) return Forbid();

        var role = await _context.Roles.FirstOrDefaultAsync(r => r.Id == id);
        if (role == null) return Json(new { success = false, message = "Role not found." });

        if (role.IsSystem || role.Name.Equals("Admin", StringComparison.OrdinalIgnoreCase))
            return Json(new { success = false, message = "Admin role cannot be deleted." });

        var assigned = await _context.Users.CountAsync(u => u.RoleId == id);
        if (assigned > 0)
            return Json(new { success = false, message = $"{assigned} user(s) are assigned to this role. Reassign them first." });

        _context.Roles.Remove(role);
        await _context.SaveChangesAsync();

        return Json(new { success = true, message = $"Role '{role.Name}' deleted." });
    }
}