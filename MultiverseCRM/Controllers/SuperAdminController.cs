using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MultiverseCRM.Data;
using MultiverseCRM.Models;
using MultiverseCRM.Services;
using MultiverseCRM.ViewModels;

namespace MultiverseCRM.Controllers;

[Authorize]
public class SuperAdminController : Controller
{
    private readonly AppDbContext _context;
    private const string DeletePassword = "1234";

    public SuperAdminController(AppDbContext context) => _context = context;

    private bool IsSuperAdmin() =>
        User.FindFirst("IsSuperAdmin")?.Value == "true";

    private static List<RoleTemplateOption> GetRoleOptions() => RoleTemplates.Templates
        .Select(x => new RoleTemplateOption { Name = x.Key, Description = x.Value.Description })
        .OrderBy(x => x.Name == "Admin" ? 0 : 1)
        .ThenBy(x => x.Name)
        .ToList();

    private async Task<List<PlanOption>> GetPlanOptionsAsync() =>
        await _context.Plans
            .Where(p => p.Id != 1005 && p.IsActive)
            .OrderBy(p => p.SortOrder)
            .Select(p => new PlanOption
            {
                Id = p.Id,
                Name = p.Name,
                Price = p.Price,
                MaxUsers = p.MaxUsers,
                MaxLeads = p.MaxLeads
            })
            .ToListAsync();

    // ─── Dashboard with filters ────────────────────────
    public async Task<IActionResult> Index(
        string? search,
        int? planId,
        string? status,
        int page = 1)
    {
        if (!IsSuperAdmin()) return Forbid();

        if (page < 1) page = 1;
        const int pageSize = 10;

        var query = _context.Tenants
            .IgnoreQueryFilters()
            .Include(t => t.Plan)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLower();
            query = query.Where(t =>
                t.Name.ToLower().Contains(s) ||
                t.Subdomain.ToLower().Contains(s) ||
                (t.ContactEmail != null && t.ContactEmail.ToLower().Contains(s)));
        }

        if (planId.HasValue && planId > 0)
            query = query.Where(t => t.PlanId == planId.Value);

        if (status == "active")
            query = query.Where(t => t.IsActive);
        else if (status == "inactive")
            query = query.Where(t => !t.IsActive);

        var totalCount = await query.CountAsync();

        var tenants = await query
            .OrderByDescending(t => t.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        var tenantIds = tenants.Select(t => t.Id).ToList();

        var userCounts = await _context.Users.IgnoreQueryFilters()
            .Where(u => tenantIds.Contains(u.TenantId))
            .GroupBy(u => u.TenantId)
            .Select(g => new { TenantId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.TenantId, x => x.Count);

        var leadCounts = await _context.Leads.IgnoreQueryFilters()
            .Where(l => tenantIds.Contains(l.TenantId))
            .GroupBy(l => l.TenantId)
            .Select(g => new { TenantId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.TenantId, x => x.Count);

        var dealCounts = await _context.Deals.IgnoreQueryFilters()
            .Where(d => tenantIds.Contains(d.TenantId))
            .GroupBy(d => d.TenantId)
            .Select(g => new { TenantId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.TenantId, x => x.Count);

        var allTenants = await _context.Tenants.IgnoreQueryFilters()
            .Include(t => t.Plan)
            .ToListAsync();

        ViewBag.TotalTenants = allTenants.Count;
        ViewBag.ActiveTenants = allTenants.Count(t => t.IsActive);
        ViewBag.TotalUsers = await _context.Users.IgnoreQueryFilters().CountAsync();
        ViewBag.TotalLeads = await _context.Leads.IgnoreQueryFilters().CountAsync();
        ViewBag.TrialsExpiring = allTenants.Count(t =>
            t.TrialEndsAt.HasValue &&
            t.TrialEndsAt.Value > DateTime.UtcNow &&
            t.TrialEndsAt.Value <= DateTime.UtcNow.AddDays(7));
        ViewBag.MRR = allTenants.Where(t => t.IsActive).Sum(t => t.Plan?.Price ?? 0);

        ViewBag.Search = search;
        ViewBag.PlanId = planId;
        ViewBag.Status = status;
        ViewBag.Page = page;
        ViewBag.TotalPages = Math.Max(1, (int)Math.Ceiling(totalCount / (double)pageSize));
        ViewBag.Plans = await _context.Plans.Where(p => p.IsActive)
            .OrderBy(p => p.SortOrder).ToListAsync();

        ViewBag.UserCounts = userCounts;
        ViewBag.LeadCounts = leadCounts;
        ViewBag.DealCounts = dealCounts;

        return View(tenants);
    }

    // ─── Add Tenant (GET) ──────────────────────────────
    [HttpGet]
    public async Task<IActionResult> AddTenant()
    {
        if (!IsSuperAdmin()) return Forbid();

        var vm = new AddTenantViewModel
        {
            AvailableRoles = GetRoleOptions(),
            AvailablePlans = await GetPlanOptionsAsync()
        };

        return View(vm);
    }

    // ─── Add Tenant (POST) ─────────────────────────────
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddTenant(AddTenantViewModel vm)
    {
        if (!IsSuperAdmin()) return Forbid();

        vm.AvailableRoles = GetRoleOptions();
        vm.SelectedRoles = (vm.SelectedRoles ?? new List<string>())
            .Where(name => RoleTemplates.Templates.ContainsKey(name))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (!vm.SelectedRoles.Contains("Admin", StringComparer.OrdinalIgnoreCase))
            vm.SelectedRoles.Insert(0, "Admin");

        vm.AvailablePlans = await GetPlanOptionsAsync();

        var subLower = (vm.Subdomain ?? "").ToLower().Trim();
        if (await _context.Tenants.IgnoreQueryFilters().AnyAsync(t => t.Subdomain == subLower))
            ModelState.AddModelError(nameof(vm.Subdomain), "Subdomain already taken.");

        if (await _context.Users.IgnoreQueryFilters().AnyAsync(u => u.Email == vm.AdminEmail))
            ModelState.AddModelError(nameof(vm.AdminEmail), "Email already registered.");

        var plan = await _context.Plans.FindAsync(vm.PlanId);
        if (plan == null)
            ModelState.AddModelError(nameof(vm.PlanId), "Invalid plan.");

        if (!ModelState.IsValid)
            return View(vm);

        await using var tx = await _context.Database.BeginTransactionAsync();
        try
        {
            var start = IstTime.NowUtcMinute();

            var tenant = new Tenant
            {
                Name = vm.CompanyName.Trim(),
                Subdomain = subLower,
                PlanId = vm.PlanId,
                IsActive = true,
                PlanStartedAt = start,
                TrialEndsAt = vm.TrialDays > 0 ? start.AddDays(vm.TrialDays) : null,
                CreatedAt = DateTime.UtcNow,
                ContactEmail = vm.AdminEmail.Trim(),
            };
            _context.Tenants.Add(tenant);
            await _context.SaveChangesAsync();

            LookupSeeder.Seed(_context, tenant.Id);

            var permMap = await _context.Permissions.ToDictionaryAsync(p => p.Key, p => p.Id);
            var createdRoles = new Dictionary<string, Role>();

            foreach (var roleName in vm.SelectedRoles.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!RoleTemplates.Templates.TryGetValue(roleName, out var template))
                    continue;

                // ═══ FIX: Level aur DataScope template se set karein ═══
                var role = new Role
                {
                    TenantId = tenant.Id,
                    Name = roleName,
                    Description = template.Description,
                    Level = template.Level,          // ← YAHAN fix (Admin=1, Manager=2, etc.)
                    DataScope = template.DataScope,  // ← YAHAN fix (Admin="All", etc.)
                    IsSystem = roleName == "Admin"
                };
                _context.Roles.Add(role);
                await _context.SaveChangesAsync();

                foreach (var permKey in template.Permissions)
                {
                    if (permMap.TryGetValue(permKey, out var permId))
                        _context.RolePermissions.Add(new RolePermission
                        {
                            RoleId = role.Id,
                            PermissionId = permId
                        });
                }
                createdRoles[roleName] = role;
            }
            await _context.SaveChangesAsync();

            var adminRole = createdRoles["Admin"];
            _context.Users.Add(new User
            {
                TenantId = tenant.Id,
                Username = vm.AdminUsername.Trim(),
                Email = vm.AdminEmail.Trim(),
                PasswordHash = vm.AdminPassword,
                FullName = vm.AdminFullName.Trim(),
                RoleId = adminRole.Id,
                IsActive = true,
                IsSuperAdmin = false,
                CreatedAt = DateTime.UtcNow
            });
            await _context.SaveChangesAsync();

            await tx.CommitAsync();

            TempData["Toast"] = $"Tenant '{tenant.Name}' created successfully!";
            TempData["ToastTone"] = "success";
            return RedirectToAction(nameof(Index));
        }
        catch (Exception ex)
        {
            await tx.RollbackAsync();
            ModelState.AddModelError("", "Failed to create tenant: " + ex.Message);
            return View(vm);
        }
    }
    // ─── View Details ──────────────────────────────────
    [HttpGet]
    public async Task<IActionResult> Details(int id)
    {
        if (!IsSuperAdmin()) return Forbid();

        var tenant = await _context.Tenants
            .IgnoreQueryFilters()
            .Include(t => t.Plan)
            .FirstOrDefaultAsync(t => t.Id == id);

        if (tenant == null) return NotFound();

        var roles = await _context.Roles.IgnoreQueryFilters()
        .Where(r => r.TenantId == id)
        .Select(r => new
        {
            r.Id,
            r.Name,
            r.Description,
            r.IsSystem,
            r.Level,
            r.DataScope,
            PermissionCount = r.Permissions.Count
        })
        .ToListAsync();

        var users = await _context.Users.IgnoreQueryFilters()
            .Where(u => u.TenantId == id)
            .Include(u => u.Role)
            .Select(u => new
            {
                u.Id,
                u.Username,
                u.Email,
                u.FullName,
                RoleName = u.Role.Name,
                u.IsActive,
                u.LastLoginAt,
                u.CreatedAt
            })
            .ToListAsync();

        ViewBag.Tenant = tenant;
        ViewBag.Roles = roles;
        ViewBag.Users = users;
        ViewBag.UserCount = users.Count;
        ViewBag.LeadCount = await _context.Leads.IgnoreQueryFilters().CountAsync(l => l.TenantId == id);
        ViewBag.DealCount = await _context.Deals.IgnoreQueryFilters().CountAsync(d => d.TenantId == id);
        ViewBag.ProjectCount = await _context.Projects.IgnoreQueryFilters().CountAsync(p => p.TenantId == id);

        return View();
    }

    // ─── Edit Tenant (GET) ─────────────────────────────
    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        if (!IsSuperAdmin()) return Forbid();

        var tenant = await _context.Tenants.IgnoreQueryFilters()
            .FirstOrDefaultAsync(t => t.Id == id);
        if (tenant == null) return NotFound();

        var roles = await _context.Roles.IgnoreQueryFilters()
            .Where(r => r.TenantId == id)
            .OrderBy(r => r.Id)
            .ToListAsync();

        var adminUser = await _context.Users.IgnoreQueryFilters()
            .Where(u => u.TenantId == id && u.Role.Name == "Admin" && !u.IsSuperAdmin)
            .OrderBy(u => u.Id)
            .FirstOrDefaultAsync();

        var vm = new EditTenantViewModel
        {
            Id = tenant.Id,
            CompanyName = tenant.Name,
            Subdomain = tenant.Subdomain,
            ContactEmail = tenant.ContactEmail,
            PlanId = tenant.PlanId,
            TrialEndsAt = IstTime.ToIst(tenant.TrialEndsAt),
            IsActive = tenant.IsActive,
            AdminFullName = adminUser?.FullName ?? "",
            AdminUsername = adminUser?.Username ?? "",
            AdminEmail = adminUser?.Email ?? tenant.ContactEmail ?? "",
            SelectedRoles = roles.Select(r => r.Name).ToList(),
            AvailableRoles = GetRoleOptions(),
            AvailablePlans = await GetPlanOptionsAsync()
        };

        return View(vm);
    }

    // ─── Edit Tenant (POST) ────────────────────────────
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(EditTenantViewModel vm)
    {
        if (!IsSuperAdmin()) return Forbid();

        vm.AvailableRoles = GetRoleOptions();
        vm.AvailablePlans = await GetPlanOptionsAsync();

        var tenant = await _context.Tenants.IgnoreQueryFilters()
            .FirstOrDefaultAsync(t => t.Id == vm.Id);
        if (tenant == null) return NotFound();

        vm.Subdomain = (vm.Subdomain ?? "").Trim().ToLowerInvariant();
        vm.CompanyName = (vm.CompanyName ?? "").Trim();
        vm.ContactEmail = vm.ContactEmail?.Trim();
        vm.AdminFullName = (vm.AdminFullName ?? "").Trim();
        vm.AdminUsername = (vm.AdminUsername ?? "").Trim();
        vm.AdminEmail = (vm.AdminEmail ?? "").Trim();
        vm.SelectedRoles = (vm.SelectedRoles ?? new List<string>())
            .Where(name => RoleTemplates.Templates.ContainsKey(name))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (!vm.SelectedRoles.Contains("Admin", StringComparer.OrdinalIgnoreCase))
            vm.SelectedRoles.Insert(0, "Admin");

        if (await _context.Tenants.IgnoreQueryFilters()
            .AnyAsync(t => t.Id != vm.Id && t.Subdomain == vm.Subdomain))
            ModelState.AddModelError(nameof(vm.Subdomain), "Subdomain already taken.");

        if (!ModelState.IsValid) return View(vm);

        var plan = await _context.Plans.FirstOrDefaultAsync(p => p.Id == vm.PlanId && p.IsActive);
        if (plan == null)
        {
            ModelState.AddModelError(nameof(vm.PlanId), "Please select a valid active plan.");
            return View(vm);
        }

        var userCount = await _context.Users.IgnoreQueryFilters()
            .CountAsync(u => u.TenantId == vm.Id);
        if (userCount > plan.MaxUsers)
        {
            ModelState.AddModelError(nameof(vm.PlanId), $"This tenant has {userCount} users; selected plan allows {plan.MaxUsers}.");
            return View(vm);
        }

        var planChanged = tenant.PlanId != vm.PlanId;
        var startUtc = planChanged
            ? IstTime.NowUtcMinute()
            : (tenant.PlanStartedAt ?? tenant.CreatedAt);

        DateTime? expiryUtc = vm.TrialEndsAt.HasValue
            ? IstTime.ExpiryFromDate(vm.TrialEndsAt.Value, startUtc)
            : null;

        if (expiryUtc.HasValue && expiryUtc.Value <= startUtc)
        {
            ModelState.AddModelError(nameof(vm.TrialEndsAt), "Expiry must be after the plan start time.");
            return View(vm);
        }

        var currentRoles = await _context.Roles.IgnoreQueryFilters()
            .Where(r => r.TenantId == vm.Id).ToListAsync();
        var selectedSet = vm.SelectedRoles.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var rolesToRemove = currentRoles.Where(r => !selectedSet.Contains(r.Name)).ToList();

        foreach (var role in rolesToRemove)
        {
            var assignedCount = await _context.Users.IgnoreQueryFilters()
                .CountAsync(u => u.TenantId == vm.Id && u.RoleId == role.Id);
            if (assignedCount > 0)
            {
                ModelState.AddModelError(nameof(vm.SelectedRoles),
                    $"Cannot disable '{role.Name}' because {assignedCount} user(s) are assigned to it. Reassign those users first.");
            }
        }
        if (!ModelState.IsValid) return View(vm);

        var adminRole = currentRoles.FirstOrDefault(r => r.Name == "Admin");
        if (adminRole == null)
        {
            ModelState.AddModelError(nameof(vm.SelectedRoles), "The mandatory Admin role is missing for this tenant.");
            return View(vm);
        }

        var adminUser = await _context.Users.IgnoreQueryFilters()
            .Where(u => u.TenantId == vm.Id && u.RoleId == adminRole.Id && !u.IsSuperAdmin)
            .OrderBy(u => u.Id).FirstOrDefaultAsync();

        if (adminUser == null)
        {
            ModelState.AddModelError(nameof(vm.AdminUsername), "Tenant Admin user could not be found.");
            return View(vm);
        }

        var usernameTaken = await _context.Users.IgnoreQueryFilters().AnyAsync(u =>
            u.TenantId == vm.Id && u.Id != adminUser.Id && u.Username == vm.AdminUsername);
        var emailTaken = await _context.Users.IgnoreQueryFilters().AnyAsync(u =>
            u.TenantId == vm.Id && u.Id != adminUser.Id && u.Email == vm.AdminEmail);
        if (usernameTaken) ModelState.AddModelError(nameof(vm.AdminUsername), "Username already exists in this tenant.");
        if (emailTaken) ModelState.AddModelError(nameof(vm.AdminEmail), "Email already exists in this tenant.");
        if (!ModelState.IsValid) return View(vm);

        await using var tx = await _context.Database.BeginTransactionAsync();
        try
        {
            tenant.Name = vm.CompanyName;
            tenant.Subdomain = vm.Subdomain;
            tenant.ContactEmail = vm.ContactEmail;
            tenant.PlanId = vm.PlanId;
            tenant.PlanStartedAt = startUtc;
            tenant.TrialEndsAt = expiryUtc;
            tenant.IsActive = vm.IsActive;

            adminUser.FullName = vm.AdminFullName;
            adminUser.Username = vm.AdminUsername;
            adminUser.Email = vm.AdminEmail;

            foreach (var role in rolesToRemove) _context.Roles.Remove(role);

            var permissions = await _context.Permissions.ToDictionaryAsync(p => p.Key, p => p.Id);
            foreach (var roleName in vm.SelectedRoles.Where(name => currentRoles.All(r => !r.Name.Equals(name, StringComparison.OrdinalIgnoreCase))))
            {
                var template = RoleTemplates.Templates[roleName];
               var newRole = new Role
                {
                    TenantId = vm.Id,
                    Name = roleName,
                    Description = template.Description,
                    Level = template.Level,
                    DataScope = template.DataScope,
                    IsSystem = roleName == "Admin"
                };
                _context.Roles.Add(newRole);
                await _context.SaveChangesAsync();
                foreach (var permissionKey in template.Permissions)
                {
                    if (permissions.TryGetValue(permissionKey, out var permissionId))
                        _context.RolePermissions.Add(new RolePermission { RoleId = newRole.Id, PermissionId = permissionId });
                }
            }

            await _context.SaveChangesAsync();
            await tx.CommitAsync();
            TempData["Toast"] = $"Tenant '{tenant.Name}' updated successfully.";
            TempData["ToastTone"] = "success";
            return RedirectToAction(nameof(Details), new { id = vm.Id });
        }
        catch (Exception ex)
        {
            await tx.RollbackAsync();
            ModelState.AddModelError("", "Unable to update tenant: " + ex.Message);
            return View(vm);
        }
    }

    // ─── Deactivate ────────────────────────────────────
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Deactivate(int id)
    {
        if (!IsSuperAdmin()) return Forbid();

        var tenant = await _context.Tenants.IgnoreQueryFilters()
            .FirstOrDefaultAsync(t => t.Id == id);
        if (tenant == null) return Json(new { success = false, message = "Tenant not found." });

        tenant.IsActive = false;
        await _context.SaveChangesAsync();

        return Json(new { success = true, message = $"'{tenant.Name}' deactivated." });
    }

    // ─── Activate ──────────────────────────────────────
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Activate(int id)
    {
        if (!IsSuperAdmin()) return Forbid();

        var tenant = await _context.Tenants.IgnoreQueryFilters()
            .FirstOrDefaultAsync(t => t.Id == id);
        if (tenant == null) return Json(new { success = false, message = "Tenant not found." });

        tenant.IsActive = true;
        await _context.SaveChangesAsync();

        return Json(new { success = true, message = $"'{tenant.Name}' activated." });
    }

    // ─── Delete (password protected: 1234) ─────────────
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id, string? password)
    {
        if (!IsSuperAdmin()) return Forbid();

        if ((password ?? "").Trim() != DeletePassword)
            return Json(new { success = false, field = "password", message = "Incorrect password." });

        var tenant = await _context.Tenants.IgnoreQueryFilters()
            .FirstOrDefaultAsync(t => t.Id == id);
        if (tenant == null)
            return Json(new { success = false, message = "Tenant not found." });

        var name = tenant.Name;

        await using var tx = await _context.Database.BeginTransactionAsync();
        try
        {
            var roleIds = await _context.Roles.IgnoreQueryFilters()
                .Where(r => r.TenantId == id)
                .Select(r => r.Id)
                .ToListAsync();

            await _context.Deals.IgnoreQueryFilters().Where(d => d.TenantId == id).ExecuteDeleteAsync();
            await _context.Leads.IgnoreQueryFilters().Where(l => l.TenantId == id).ExecuteDeleteAsync();
            await _context.Properties.IgnoreQueryFilters().Where(p => p.TenantId == id).ExecuteDeleteAsync();
            await _context.Projects.IgnoreQueryFilters().Where(p => p.TenantId == id).ExecuteDeleteAsync();
            await _context.Users.IgnoreQueryFilters().Where(u => u.TenantId == id).ExecuteDeleteAsync();
            await _context.RolePermissions.Where(rp => roleIds.Contains(rp.RoleId)).ExecuteDeleteAsync();
            await _context.Roles.IgnoreQueryFilters().Where(r => r.TenantId == id).ExecuteDeleteAsync();
            await _context.Tenants.IgnoreQueryFilters().Where(t => t.Id == id).ExecuteDeleteAsync();

            await tx.CommitAsync();

            return Json(new { success = true, message = $"'{name}' deleted." });
        }
        catch (Exception)
        {
            await tx.RollbackAsync();
            return Json(new
            {
                success = false,
                message = $"Could not delete '{name}' because it still has linked data. Deactivate it instead."
            });
        }
    }

       // ─── Sync Role Templates (One-time fix) ───────
        [HttpGet]
        public async Task<IActionResult> SyncRolePermissions()
        {
            if (!IsSuperAdmin()) return Forbid();

            int addedCount = 0;
            int rolesUpdated = 0;
            int levelFixedCount = 0;

            var allRoles = await _context.Roles.IgnoreQueryFilters().ToListAsync();
            var permMap = await _context.Permissions.ToDictionaryAsync(p => p.Key, p => p.Id);

            foreach (var role in allRoles)
            {
                if (!RoleTemplates.Templates.TryGetValue(role.Name, out var template))
                    continue;

                bool roleModified = false;

                // ═══ FIX: Level aur DataScope template se sync karein ═══
                if (role.Level != template.Level)
                {
                    role.Level = template.Level;
                    levelFixedCount++;
                    roleModified = true;
                }
                if (role.DataScope != template.DataScope)
                {
                    role.DataScope = template.DataScope;
                    roleModified = true;
                }

                // Permissions sync
                var existingPerms = await _context.RolePermissions
                    .Where(rp => rp.RoleId == role.Id)
                    .Select(rp => rp.PermissionId)
                    .ToListAsync();

                foreach (var permKey in template.Permissions)
                {
                    if (permMap.TryGetValue(permKey, out var permId) && !existingPerms.Contains(permId))
                    {
                        _context.RolePermissions.Add(new RolePermission
                        {
                            RoleId = role.Id,
                            PermissionId = permId
                        });
                        addedCount++;
                        roleModified = true;
                    }
                }

                if (roleModified) rolesUpdated++;
            }

            if (rolesUpdated > 0)
                await _context.SaveChangesAsync();

            return Json(new
            {
                success = true,
                message = $"Fixed! {levelFixedCount} role levels updated, {addedCount} new permissions added across {rolesUpdated} roles."
            });
        }
}