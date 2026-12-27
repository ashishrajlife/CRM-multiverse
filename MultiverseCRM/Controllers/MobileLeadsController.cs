using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MultiverseCRM.Data;
using MultiverseCRM.Middleware;
using MultiverseCRM.Models;
using MultiverseCRM.Services;

namespace MultiverseCRM.Controllers;

public record LeadInput(string FullName, string Phone, string? Email, string? Source, int? ProjectId,
    decimal? Price, string Priority, string Status, string? Staff, string? Remark, DateTime? FollowUpAt);

[ApiController]
[Route("api/mobile/leads")]
[Authorize(AuthenticationSchemes = "MobileJwt")]
[RequireModule("Leads")]
[RequirePermission("leads.view")]
public class MobileLeadsController : ControllerBase
{
    private readonly AppDbContext _context;
    private readonly ILookupService _lookups;
    private readonly IActivityLogger _activity;
    private readonly IPlanLimitService _limits;
    private readonly INotificationService _notifications;
    private readonly ILeadImportExportService _files;

    public MobileLeadsController(AppDbContext context, ILookupService lookups, IActivityLogger activity,
        IPlanLimitService limits, INotificationService notifications, ILeadImportExportService files)
    {
        _files = files;
        _context = context;
        _lookups = lookups;
        _activity = activity;
        _limits = limits;
        _notifications = notifications;
    }

    private record Member(int Id, string Name);
    private bool All => User.FindFirst("DataScope")?.Value == "All";
    private string Me => User.FindFirst("FullName")?.Value ?? "";

    // Admin = everyone, otherwise me + people who report to me
    private Task<List<Member>> MembersAsync()
    {
        var myId = int.Parse(User.FindFirst("UserId")!.Value);
        var tenantId = int.Parse(User.FindFirst("TenantId")!.Value);
        var all = All;
        return _context.Users.AsNoTracking()
            .Where(u => u.TenantId == tenantId && u.IsActive && !u.IsSuperAdmin &&
                        (all || u.Id == myId || u.ReportsToUserId == myId))
            .OrderBy(u => u.FullName)
            .Select(u => new Member(u.Id, u.FullName))
            .ToListAsync();
    }

    private IQueryable<Lead> Visible(List<Member> members, int userId)
    {
        var names = members.Where(m => userId == 0 || m.Id == userId).Select(m => m.Name).ToList();
        var everything = All && userId == 0;
        return _context.Leads.Where(l => everything || names.Contains(l.Staff!));
    }

    [HttpGet]
    public async Task<IActionResult> List(string? search, string? status, int userId, int page = 1)
    {
        var members = await MembersAsync();
        var query = Visible(members, userId).AsNoTracking();

        if (!string.IsNullOrWhiteSpace(search))
            query = query.Where(l => l.FullName.Contains(search) || l.Phone.Contains(search));
        if (!string.IsNullOrWhiteSpace(status) && status != "All")
            query = query.Where(l => l.Status == status);

        return Ok(new
        {
            Total = await query.CountAsync(),
            Leads = await query.OrderByDescending(l => l.CreatedAt).Skip((Math.Max(page, 1) - 1) * 12).Take(12).Select(l => new
            {
                l.Id, l.FullName, l.Phone, l.Email, l.Source, l.ProjectId, l.Price,
                l.Priority, l.Status, l.Staff, l.LatestRemark, l.RemarkDate
            }).ToListAsync()
        });
    }

    // dropdown values for filters and the form
    [HttpGet("options")]
    public async Task<IActionResult> Options([FromServices] IPermissionService permissions)
    {
        var tenantId = int.Parse(User.FindFirst("TenantId")!.Value);

        // configured statuses + any status already used on a lead
        var configured = await _context.LookupOptions.IgnoreQueryFilters().AsNoTracking()
            .Where(x => x.Category == "Status" && x.IsActive && (x.TenantId == 0 || x.TenantId == tenantId))
            .OrderBy(x => x.SortOrder).Select(x => x.Value).ToListAsync();
        var used = await _context.Leads.AsNoTracking().Select(l => l.Status).Distinct().ToListAsync();

        return Ok(new
        {
            CanCreate = permissions.HasPermission(User, "leads.create"),
            Users = await MembersAsync(),
            Staff = await StaffAsync(),
            Statuses = configured.Concat(used).Where(s => !string.IsNullOrWhiteSpace(s))
                .Distinct(StringComparer.OrdinalIgnoreCase),
            Sources = (await _lookups.GetAsync("Source")).Select(s => s.Value),
            Projects = await _context.Projects.AsNoTracking().OrderBy(p => p.Name)
                .Select(p => new { p.Id, p.Name }).ToListAsync()
        });
    }

    private Task<List<Member>> StaffAsync()
    {
        var tenantId = int.Parse(User.FindFirst("TenantId")!.Value);
        return _context.Users.AsNoTracking()
            .Where(u => u.TenantId == tenantId && u.IsActive && !u.IsSuperAdmin)
            .OrderBy(u => u.FullName)
            .Select(u => new Member(u.Id, u.FullName))
            .ToListAsync();
    }

    [HttpGet("export")]
    public async Task<IActionResult> Export(string? search, string? status, int userId)
    {
        var query = Visible(await MembersAsync(), userId).AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
            query = query.Where(l => l.FullName.Contains(search) || l.Phone.Contains(search));
        if (!string.IsNullOrWhiteSpace(status) && status != "All")
            query = query.Where(l => l.Status == status);

        var bytes = _files.Export(await query.OrderByDescending(l => l.CreatedAt).ToListAsync());
        return File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "leads.xlsx");
    }

    [HttpPost("import")]
    [RequestSizeLimit(20_000_000)]
    [RequirePermission("leads.create")]
    public async Task<IActionResult> Import(IFormFile file)
    {
        var limit = await _limits.CheckLeadsAsync();
        if (limit.Reached) return BadRequest(new { message = limit.Message });

        using var stream = file.OpenReadStream();
        var parsed = await _files.ParseAsync(stream, file.FileName);
        if (parsed.FileErrors.Any())
            return BadRequest(new { message = string.Join(" | ", parsed.FileErrors) });

        var phones = parsed.Rows.Select(r => r.Lead.Phone).ToList();
        var seen = (await _context.Leads.Where(l => phones.Contains(l.Phone))
            .Select(l => l.Phone).ToListAsync()).ToHashSet();
        var inserted = 0;

        foreach (var row in parsed.Rows)
        {
            if (!row.IsValid || inserted >= limit.Max - limit.Current || !seen.Add(row.Lead.Phone)) continue;
            var lead = row.Lead;
            if (!All && string.IsNullOrWhiteSpace(lead.Staff)) lead.Staff = Me;
            lead.RemarkDate ??= DateTime.UtcNow.AddMinutes(330).AddDays(2);
            _context.Leads.Add(lead);
            _context.FollowUps.Add(new FollowUp
            {
                Lead = lead, DueDate = lead.RemarkDate.Value.Date, Remark = lead.LatestRemark,
                AssignedTo = lead.RemarkAssignedTo ?? lead.Staff, Status = FollowUpStatus.Pending,
                CreatedAt = DateTime.UtcNow, CreatedBy = Me
            });
            inserted++;
        }

        await _context.SaveChangesAsync();
        return Ok(new { Inserted = inserted, Skipped = parsed.Rows.Count() - inserted });
    }

    // id = 0 creates a new lead
    [HttpPost("{id:int}")]
    [RequirePermission("leads.create")]
    public async Task<IActionResult> Save(int id, LeadInput input)
    {
        var isNew = id == 0;
        HttpContext.RequestServices.GetRequiredService<ITenantProvider>()
            .SetTenant(int.Parse(User.FindFirst("TenantId")!.Value), "");
        if (isNew)
        {
            var limit = await _limits.CheckLeadsAsync();
            if (limit.Reached) return BadRequest(new { message = limit.Message });
        }

        var members = await MembersAsync();
        var lead = isNew ? new Lead() : await Visible(members, 0).FirstOrDefaultAsync(l => l.Id == id);
        if (lead == null) return NotFound(new { message = "Lead not found." });

        var digits = new string(input.Phone.Where(char.IsDigit).ToArray());
        var phone = digits.Length > 10 ? digits[^10..] : digits;

        if (string.IsNullOrWhiteSpace(input.FullName))
            return BadRequest(new { message = "Name is required." });
        if (phone.Length != 10)
            return BadRequest(new { message = "Enter a valid 10-digit phone number." });
        if (await _context.Leads.AnyAsync(l => l.Phone == phone && l.Id != id))
            return BadRequest(new { message = "A lead with this phone already exists." });

        var oldStaff = lead.Staff;
        var staff = string.IsNullOrWhiteSpace(input.Staff) ? (All ? null : Me) : input.Staff;
        if (staff != oldStaff && staff != null && !(await StaffAsync()).Any(m => m.Name == staff))
            return BadRequest(new { message = "You cannot assign to this user." });

        lead.FullName = input.FullName.Trim();
        lead.Phone = phone;
        lead.Email = input.Email;
        lead.Source = input.Source;
        lead.Price = input.Price;
        lead.Priority = input.Priority;
        lead.Status = input.Status;
        lead.Staff = staff;
        lead.LatestRemark = input.Remark;
        lead.UpdatedAt = DateTime.UtcNow;

        if (input.ProjectId is int projectId && projectId != lead.ProjectId)
        {
            var project = await _context.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == projectId);
            if (project != null) { lead.ProjectId = project.Id; lead.Project = project.Name; }
        }

        var converted = lead.Status == LeadStatus.Converted;
        lead.RemarkDate = converted ? null : input.FollowUpAt ?? DateTime.UtcNow.AddMinutes(330);
        if (isNew) _context.Leads.Add(lead);

        var open = isNew ? new List<FollowUp>() : await _context.FollowUps
            .Where(f => f.LeadId == id && f.Status != FollowUpStatus.Done).ToListAsync();

        foreach (var f in open)
        {
            if (converted) { f.Status = FollowUpStatus.Done; f.CompletedAt = DateTime.UtcNow; }
            else { f.DueDate = lead.RemarkDate!.Value.Date; f.Remark = input.Remark; f.AssignedTo = staff; }
            f.UpdatedAt = DateTime.UtcNow;
        }

        if (!converted && open.Count == 0)
            _context.FollowUps.Add(new FollowUp
            {
                Lead = lead, DueDate = lead.RemarkDate!.Value.Date, Remark = input.Remark,
                AssignedTo = staff, Status = FollowUpStatus.Pending,
                CreatedAt = DateTime.UtcNow, CreatedBy = Me
            });

        await _context.SaveChangesAsync();
        await _activity.LogAsync(entity: "Lead", action: isNew ? "Created" : "Updated", title: lead.FullName,
            detail: $"Phone: {lead.Phone} · Status: {lead.Status} (mobile)", url: "/Leads", entityId: lead.Id);

        if (staff != null && staff != oldStaff)
            await _notifications.PushAsync(new Notification
            {
                UserName = staff, Category = NotificationCategory.Lead, Type = NotificationType.Assigned,
                Title = $"Lead assigned: {lead.FullName}", Message = $"{lead.Phone} · {lead.Status}",
                Url = $"/Leads?search={lead.Phone}", EntityId = lead.Id, EntityType = "Lead",
                ActorName = Me, Priority = 1
            });

        return Ok();
    }
}