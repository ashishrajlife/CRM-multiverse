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

    private async Task<List<PermissionGroup>> GetPermissionGroupsAsync()
    {
        var perms = await _context.Permissions
            .OrderBy(p => p.Id)
            .Select(p => new PermissionOption { Key = p.Key, Description = p.Description })
            .ToListAsync();

        var moduleOrder = new (string Prefix, string Module, string Label)[]
        {
            ("leads.",      "leads",      "Leads"),
            ("deals.",      "deals",      "Deals"),
            ("projects.",   "projects",   "Projects"),
            ("quotations.", "quotations", "Quotations"),
            ("financial.",  "financial",  "Financial"),
            ("ads.",        "ads",        "Ads"),
        };

        var adminKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "users.manage", "settings.manage", "reports.view"
        };

        var groups = new List<PermissionGroup>();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (prefix, module, label) in moduleOrder)
        {
            var items = perms.Where(p => p.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList();
            if (items.Count == 0) continue;
            groups.Add(new PermissionGroup { Module = module, Label = label, Permissions = items });
            foreach (var i in items) used.Add(i.Key);
        }

        var adminItems = perms.Where(p => adminKeys.Contains(p.Key)).ToList();
        if (adminItems.Count > 0)
        {
            groups.Add(new PermissionGroup { Module = "admin", Label = "Admin & Settings", Permissions = adminItems });
            foreach (var i in adminItems) used.Add(i.Key);
        }

        var others = perms.Where(p => !used.Contains(p.Key)).ToList();
        if (others.Count > 0)
            groups.Add(new PermissionGroup { Module = "other", Label = "Other", Permissions = others });

        return groups;
    }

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

    [HttpGet]
    public async Task<IActionResult> Add()
    {
        if (!_tenant.HasTenant) return Forbid();

        var vm = new RoleEditViewModel
        {
            PermissionGroups = await GetPermissionGroupsAsync()
        };
        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Add(RoleEditViewModel vm)
    {
        if (!_tenant.HasTenant) return Forbid();

        vm.PermissionGroups = await GetPermissionGroupsAsync();

        var name = (vm.Name ?? "").Trim();
        if (string.IsNullOrWhiteSpace(name))
            ModelState.AddModelError(nameof(vm.Name), "Role name is required.");

        var allKeys = vm.PermissionGroups.SelectMany(g => g.Permissions).Select(p => p.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var perms = (vm.Permissions ?? new List<string>())
            .Where(k => allKeys.Contains(k))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (name.Length > 50)
            ModelState.AddModelError(nameof(vm.Name), "Role name is too long (max 50 chars).");

        if (name.Equals("Admin", StringComparison.OrdinalIgnoreCase))
            ModelState.AddModelError(nameof(vm.Name), "Admin role already exists and cannot be duplicated.");

        if (await _context.Roles.AnyAsync(r => r.Name.ToLower() == name.ToLower()))
            ModelState.AddModelError(nameof(vm.Name), "A role with this name already exists.");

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
            Level = 3,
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
            PermissionGroups = await GetPermissionGroupsAsync()
        };
        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, RoleEditViewModel vm)
    {
        if (!_tenant.HasTenant) return Forbid();

        vm.PermissionGroups = await GetPermissionGroupsAsync();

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

        var allKeys = vm.PermissionGroups.SelectMany(g => g.Permissions).Select(p => p.Key)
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
        var desiredPermIds = perms.Where(k => permMap.ContainsKey(k)).Select(k => permMap[k]).ToHashSet();
        var existingPermIds = role.Permissions.Select(rp => rp.PermissionId).ToHashSet();

        foreach (var rp in role.Permissions.Where(rp => !desiredPermIds.Contains(rp.PermissionId)).ToList())
            _context.RolePermissions.Remove(rp);

        foreach (var pid in desiredPermIds.Where(pid => !existingPermIds.Contains(pid)))
            _context.RolePermissions.Add(new RolePermission { RoleId = role.Id, PermissionId = pid });

        await _context.SaveChangesAsync();

        TempData["Toast"] = $"Role '{role.Name}' updated.";
        TempData["ToastTone"] = "success";
        return RedirectToAction(nameof(Index));
    }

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