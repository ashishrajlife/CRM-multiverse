using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MultiverseCRM.Data;
using MultiverseCRM.Models;
using MultiverseCRM.Services;

namespace MultiverseCRM.Controllers;

[Authorize]
public class MarketingController : Controller
{
    private readonly AppDbContext _context;

    public MarketingController(AppDbContext context)
    {
        _context = context;
    }

    public class CampaignRowVm
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public string Channel { get; set; } = "";
        public string ProjectName { get; set; } = "All Projects";
        public decimal Budget { get; set; }
        public string Status { get; set; } = "Active";
        public string WebhookToken { get; set; } = "";
        public string WebhookUrl { get; set; } = "";
        public int TotalLeads { get; set; }
        public int SiteVisits { get; set; }
        public int WonLeads { get; set; }
        public decimal CostPerLead => TotalLeads > 0 ? Math.Round(Budget / TotalLeads, 2) : 0m;
        public string DateRange { get; set; } = "";
    }

    public class TemplateRowVm
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public string Channel { get; set; } = "WhatsApp";
        public string? Subject { get; set; }
        public string Body { get; set; } = "";
    }

    public class BroadcastPreviewItemVm
    {
        public int LeadId { get; set; }
        public string FullName { get; set; } = "";
        public string Phone { get; set; } = "";
        public string? Email { get; set; }
        public string Status { get; set; } = "";
        public string RenderedMessage { get; set; } = "";
        public string WhatsAppUrl { get; set; } = "";
        public string MailtoUrl { get; set; } = "";
    }

    public class MarketingDashboardVm
    {
        public string TenantName { get; set; } = "";
        public string ActiveTab { get; set; } = "campaigns"; // "campaigns" | "webhooks" | "broadcast"

        public int ActiveCampaignsCount { get; set; }
        public decimal TotalBudget { get; set; }
        public int TotalMarketingLeads { get; set; }
        public decimal AvgCostPerLead { get; set; }

        // Campaigns (Server-Paged)
        public List<CampaignRowVm> Campaigns { get; set; } = new();
        public int CampaignPage { get; set; } = 1;
        public int CampaignPageSize { get; set; } = 10;
        public int CampaignTotalCount { get; set; }

        // Webhooks
        public List<CampaignRowVm> WebhookCampaigns { get; set; } = new();

        // Templates & Broadcast (Server-Paged)
        public List<TemplateRowVm> Templates { get; set; } = new();
        public List<Project> Projects { get; set; } = new();
        public List<string> LeadStatuses { get; set; } = new();

        public int? BroadcastTemplateId { get; set; }
        public int? BroadcastProjectId { get; set; }
        public string? BroadcastLeadStatus { get; set; }

        public List<BroadcastPreviewItemVm> BroadcastTargets { get; set; } = new();
        public int BroadcastPage { get; set; } = 1;
        public int BroadcastPageSize { get; set; } = 10;
        public int BroadcastTotalCount { get; set; }
    }

    [HttpGet]
    public async Task<IActionResult> Index(
        string tab = "campaigns",
        int page = 1,
        int pageSize = 10,
        int? templateId = null,
        int? projectId = null,
        string? leadStatus = null)
    {
        var tenantIdClaim = User.FindFirstValue("TenantId");
        if (!int.TryParse(tenantIdClaim, out int tenantId) || tenantId <= 0)
            return Forbid();

        var allowedSizes = new[] { 10, 25, 50, 100 };
        pageSize = allowedSizes.Contains(pageSize) ? pageSize : 10;
        page = Math.Max(1, page);

        tab = tab?.ToLowerInvariant() switch
        {
            "webhooks" => "webhooks",
            "broadcast" => "broadcast",
            _ => "campaigns"
        };

        var tenant = await _context.Tenants
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(t => t.Id == tenantId);

        var campaignsRaw = await _context.MarketingCampaigns
            .IgnoreQueryFilters()
            .Include(c => c.ProjectEntity)
            .Where(c => c.TenantId == tenantId)
            .OrderByDescending(c => c.Id)
            .ToListAsync();

        var campaignIds = campaignsRaw.Select(c => c.Id).ToList();

        var leadStatsByCampaign = await _context.Leads
            .IgnoreQueryFilters()
            .Where(l => l.TenantId == tenantId && l.CampaignId.HasValue && campaignIds.Contains(l.CampaignId.Value))
            .GroupBy(l => l.CampaignId!.Value)
            .Select(g => new
            {
                CampaignId = g.Key,
                TotalLeads = g.Count(),
                SiteVisits = g.Count(l => l.Status == "Site Visit" || l.Status == "Site Visited"),
                WonLeads = g.Count(l => l.Status == "Won" || l.Status == "Booked" || l.Status == "Closed Won")
            })
            .ToDictionaryAsync(x => x.CampaignId);

        string BuildDateRange(DateTime? start, DateTime? end)
        {
            if (start.HasValue && end.HasValue)
                return $"{start.Value:dd MMM yyyy} – {end.Value:dd MMM yyyy}";
            if (start.HasValue)
                return $"From {start.Value:dd MMM yyyy}";
            if (end.HasValue)
                return $"Until {end.Value:dd MMM yyyy}";
            return "Ongoing";
        }

        string BuildWebhookUrl(string token) =>
            string.IsNullOrWhiteSpace(token)
                ? ""
                : Url.Action("Capture", "MarketingWebhook", new { token }, Request.Scheme) ?? "";

        var allCampaignRows = campaignsRaw.Select(c =>
        {
            leadStatsByCampaign.TryGetValue(c.Id, out var stats);
            var totalLeads = stats?.TotalLeads ?? 0;

            return new CampaignRowVm
            {
                Id = c.Id,
                Name = c.Name,
                Channel = c.Channel,
                ProjectName = c.ProjectEntity?.Name ?? "All Projects",
                Budget = c.Budget,
                Status = c.Status,
                WebhookToken = c.WebhookToken,
                WebhookUrl = BuildWebhookUrl(c.WebhookToken),
                TotalLeads = totalLeads,
                SiteVisits = stats?.SiteVisits ?? 0,
                WonLeads = stats?.WonLeads ?? 0,
                DateRange = BuildDateRange(c.StartDate, c.EndDate)
            };
        }).ToList();

        // KPIs across all tenant campaigns
        var activeCount = allCampaignRows.Count(c => string.Equals(c.Status, "Active", StringComparison.OrdinalIgnoreCase));
        var totalBudget = allCampaignRows.Sum(c => c.Budget);
        var totalLeadsAll = allCampaignRows.Sum(c => c.TotalLeads);
        var avgCpl = totalLeadsAll > 0 ? Math.Round(totalBudget / totalLeadsAll, 2) : 0m;

        // 1. Campaigns server-side paging
        var campaignTotal = allCampaignRows.Count;
        var campaignTotalPages = Math.Max(1, (int)Math.Ceiling(campaignTotal / (double)pageSize));
        var safeCampaignPage = Math.Min(page, campaignTotalPages);
        var pagedCampaigns = allCampaignRows
            .Skip((safeCampaignPage - 1) * pageSize)
            .Take(pageSize)
            .ToList();

        // Projects & Templates
        var projects = await _context.Projects
            .IgnoreQueryFilters()
            .Where(p => p.TenantId == tenantId)
            .OrderBy(p => p.Name)
            .ToListAsync();

        var templates = await _context.MarketingTemplates
            .IgnoreQueryFilters()
            .Where(t => t.TenantId == tenantId && t.IsActive)
            .OrderByDescending(t => t.Id)
            .Select(t => new TemplateRowVm
            {
                Id = t.Id,
                Name = t.Name,
                Channel = t.Channel,
                Subject = t.Subject,
                Body = t.Body
            })
            .ToListAsync();

        var leadStatuses = await _context.Leads
            .IgnoreQueryFilters()
            .Where(l => l.TenantId == tenantId && l.Status != null && l.Status != "")
            .Select(l => l.Status!)
            .Distinct()
            .OrderBy(s => s)
            .ToListAsync();

        // 2. Broadcast targets server-side paging
        var pagedTargets = new List<BroadcastPreviewItemVm>();
        var broadcastTotal = 0;
        var safeBroadcastPage = page;

        if (templateId.HasValue)
        {
            var selectedTpl = templates.FirstOrDefault(t => t.Id == templateId.Value);
            var selectedProject = projectId.HasValue
                ? projects.FirstOrDefault(p => p.Id == projectId.Value)
                : null;

            var leadsQuery = _context.Leads
                .IgnoreQueryFilters()
                .Where(l => l.TenantId == tenantId && l.Phone != null && l.Phone != "");

            if (projectId.HasValue && projectId.Value > 0)
            {
                var projName = selectedProject?.Name;
                leadsQuery = leadsQuery.Where(l =>
                    l.ProjectId == projectId.Value ||
                    (projName != null && l.Project != null && l.Project.Contains(projName)));
            }

            if (!string.IsNullOrWhiteSpace(leadStatus))
            {
                leadsQuery = leadsQuery.Where(l => l.Status == leadStatus);
            }

            leadsQuery = leadsQuery.OrderByDescending(l => l.Id);

            broadcastTotal = await leadsQuery.CountAsync();
            var broadcastTotalPages = Math.Max(1, (int)Math.Ceiling(broadcastTotal / (double)pageSize));
            safeBroadcastPage = Math.Min(page, broadcastTotalPages);

            var leadsPage = await leadsQuery
                .Skip((safeBroadcastPage - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync();

            var bodyTemplate = selectedTpl?.Body ?? "";
            var defaultProjectName = selectedProject?.Name ?? "our project";

            pagedTargets = leadsPage.Select(l =>
            {
                var projLabel = !string.IsNullOrWhiteSpace(l.Project) ? l.Project : defaultProjectName;
                var rendered = bodyTemplate
                    .Replace("{{Name}}", l.FullName ?? "there", StringComparison.OrdinalIgnoreCase)
                    .Replace("{{Project}}", projLabel, StringComparison.OrdinalIgnoreCase);

                var digitsOnly = new string((l.Phone ?? "").Where(char.IsDigit).ToArray());
                if (digitsOnly.Length == 10)
                    digitsOnly = "91" + digitsOnly;

                var waUrl = $"https://wa.me/{digitsOnly}?text={Uri.EscapeDataString(rendered)}";
                var subjectText = Uri.EscapeDataString(!string.IsNullOrWhiteSpace(selectedTpl?.Subject)
                    ? selectedTpl!.Subject!
                    : (!string.IsNullOrWhiteSpace(selectedTpl?.Name) ? selectedTpl!.Name! : "Property Update"));

                var mailtoUrl = !string.IsNullOrWhiteSpace(l.Email)
                    ? $"mailto:{Uri.EscapeDataString(l.Email.Trim())}?subject={subjectText}&body={Uri.EscapeDataString(rendered)}"
                    : "";

                return new BroadcastPreviewItemVm
                {
                    LeadId = l.Id,
                    FullName = l.FullName ?? "Lead",
                    Phone = l.Phone ?? "",
                    Email = l.Email,
                    Status = l.Status ?? "-",
                    RenderedMessage = rendered,
                    WhatsAppUrl = waUrl,
                    MailtoUrl = mailtoUrl
                };
            }).ToList();
        }

        var vm = new MarketingDashboardVm
        {
            TenantName = tenant?.Name ?? "Workspace",
            ActiveTab = tab,
            ActiveCampaignsCount = activeCount,
            TotalBudget = totalBudget,
            TotalMarketingLeads = totalLeadsAll,
            AvgCostPerLead = avgCpl,

            Campaigns = pagedCampaigns,
            CampaignPage = safeCampaignPage,
            CampaignPageSize = pageSize,
            CampaignTotalCount = campaignTotal,

            WebhookCampaigns = allCampaignRows,

            Templates = templates,
            Projects = projects,
            LeadStatuses = leadStatuses,

            BroadcastTemplateId = templateId,
            BroadcastProjectId = projectId,
            BroadcastLeadStatus = leadStatus,

            BroadcastTargets = pagedTargets,
            BroadcastPage = safeBroadcastPage,
            BroadcastPageSize = pageSize,
            BroadcastTotalCount = broadcastTotal
        };

        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateCampaign(
        string name,
        string channel,
        int? projectId,
        decimal budget,
        DateTime? startDate,
        DateTime? endDate)
    {
        var tenantIdClaim = User.FindFirstValue("TenantId");
        if (!int.TryParse(tenantIdClaim, out int tenantId) || tenantId <= 0)
            return Forbid();

        if (string.IsNullOrWhiteSpace(name))
        {
            TempData["Error"] = "Campaign name is required.";
            return RedirectToAction(nameof(Index), new { tab = "campaigns" });
        }

        var campaign = new MarketingCampaign
        {
            TenantId = tenantId,
            Name = name.Trim(),
            Channel = string.IsNullOrWhiteSpace(channel) ? "Website" : channel.Trim(),
            ProjectId = projectId.HasValue && projectId.Value > 0 ? projectId.Value : null,
            Budget = Math.Max(0, budget),
            StartDate = startDate,
            EndDate = endDate,
            Status = "Active",
            WebhookToken = Guid.NewGuid().ToString("N"),
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        _context.MarketingCampaigns.Add(campaign);
        await _context.SaveChangesAsync();

        TempData["Success"] = $"Campaign '{campaign.Name}' created with a live webhook URL.";
        return RedirectToAction(nameof(Index), new { tab = "campaigns" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleCampaignStatus(int id)
    {
        var tenantIdClaim = User.FindFirstValue("TenantId");
        if (!int.TryParse(tenantIdClaim, out int tenantId) || tenantId <= 0)
            return Forbid();

        var campaign = await _context.MarketingCampaigns
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(c => c.Id == id && c.TenantId == tenantId);

        if (campaign == null)
        {
            TempData["Error"] = "Campaign not found.";
            return RedirectToAction(nameof(Index), new { tab = "campaigns" });
        }

        campaign.Status = string.Equals(campaign.Status, "Active", StringComparison.OrdinalIgnoreCase)
            ? "Paused"
            : "Active";
        campaign.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync();
        TempData["Success"] = $"Campaign '{campaign.Name}' is now {campaign.Status}.";
        return RedirectToAction(nameof(Index), new { tab = "campaigns" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SendTestLead(int id, CancellationToken ct = default)
    {
        var tenantIdClaim = User.FindFirstValue("TenantId");
        if (!int.TryParse(tenantIdClaim, out int tenantId) || tenantId <= 0)
            return Forbid();

        var campaign = await _context.MarketingCampaigns
            .IgnoreQueryFilters()
            .Include(c => c.ProjectEntity)
            .FirstOrDefaultAsync(c => c.Id == id && c.TenantId == tenantId, ct);

        if (campaign == null)
        {
            TempData["Error"] = "Campaign not found.";
            return RedirectToAction(nameof(Index), new { tab = "webhooks" });
        }

        var randomSuffix = Random.Shared.Next(1000, 9999);
        var phone = $"98{Random.Shared.Next(10000000, 99999999)}";
        var fullName = $"Test Lead {randomSuffix}";
        var nowUtc = DateTime.UtcNow;

        DateTime todayIst;
        try
        {
            var ist = TimeZoneInfo.FindSystemTimeZoneById("India Standard Time");
            todayIst = TimeZoneInfo.ConvertTimeFromUtc(nowUtc, ist).Date;
        }
        catch
        {
            todayIst = nowUtc.AddHours(5.5).Date;
        }

        var defaultStaff = await _context.Users
            .IgnoreQueryFilters()
            .Where(u => u.TenantId == tenantId && !string.IsNullOrWhiteSpace(u.FullName))
            .OrderBy(u => u.Id)
            .Select(u => u.FullName)
            .FirstOrDefaultAsync(ct);

        var remarkText = $"Generated via Marketing Webhook Test button ({campaign.Name})";

        var testLead = new Lead
        {
            TenantId = tenantId,
            CampaignId = campaign.Id,
            Campaign = campaign.Name,
            Source = "facebook",
            PrimarySource = "Marketing Webhook Test",
            ProjectId = campaign.ProjectId,
            Project = campaign.ProjectEntity?.Name,
            FullName = fullName,
            Phone = phone,
            Email = $"testlead{randomSuffix}@example.com",
            City = campaign.ProjectEntity?.City ?? "Raipur",
            BHK = "3BHK",
            PropertyType = "Apartment",
            MaxPrice = 500000,
            Staff = defaultStaff,
            Status = "Fresh Lead",
            LatestRemark = remarkText,
            RemarkDate = nowUtc,
            CreatedAt = nowUtc,
            UpdatedAt = nowUtc
        };

        _context.Leads.Add(testLead);
        await _context.SaveChangesAsync(ct);

        _context.FollowUps.Add(new FollowUp
        {
            LeadId = testLead.Id,
            DueDate = todayIst,
            Remark = remarkText,
            AssignedTo = defaultStaff,
            Status = FollowUpStatus.Pending,
            CreatedAt = nowUtc,
            CreatedBy = "Marketing Test"
        });

        await _context.SaveChangesAsync(ct);

        TempData["Success"] = $"Test lead '{testLead.FullName}' created under '{campaign.Name}' and synced to Follow-Ups.";
        return RedirectToAction(nameof(Index), new { tab = "webhooks" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateTemplate(string name, string channel, string? subject, string body)
    {
        var tenantIdClaim = User.FindFirstValue("TenantId");
        if (!int.TryParse(tenantIdClaim, out int tenantId) || tenantId <= 0)
            return Forbid();

        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(body))
        {
            TempData["Error"] = "Template name and message body are required.";
            return RedirectToAction(nameof(Index), new { tab = "broadcast" });
        }

        _context.MarketingTemplates.Add(new MarketingTemplate
        {
            TenantId = tenantId,
            Name = name.Trim(),
            Channel = string.IsNullOrWhiteSpace(channel) ? "WhatsApp" : channel.Trim(),
            Subject = string.IsNullOrWhiteSpace(subject) ? null : subject.Trim(),
            Body = body.Trim(),
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        });

        await _context.SaveChangesAsync();
        TempData["Success"] = "Message template saved.";
        return RedirectToAction(nameof(Index), new { tab = "broadcast" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteTemplate(int id)
    {
        var tenantIdClaim = User.FindFirstValue("TenantId");
        if (!int.TryParse(tenantIdClaim, out int tenantId) || tenantId <= 0)
            return Forbid();

        var tpl = await _context.MarketingTemplates
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(t => t.Id == id && t.TenantId == tenantId);

        if (tpl != null)
        {
            tpl.IsActive = false;
            await _context.SaveChangesAsync();
            TempData["Success"] = "Template removed.";
        }

        return RedirectToAction(nameof(Index), new { tab = "broadcast" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateTemplate(int id, string name, string channel, string? subject, string body)
    {
        var tenantIdClaim = User.FindFirstValue("TenantId");
        if (!int.TryParse(tenantIdClaim, out int tenantId) || tenantId <= 0)
            return Forbid();

        var tpl = await _context.MarketingTemplates
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(t => t.Id == id && t.TenantId == tenantId);

        if (tpl == null)
        {
            TempData["Error"] = "Template not found.";
            return RedirectToAction(nameof(Index), new { tab = "broadcast" });
        }

        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(body))
        {
            TempData["Error"] = "Template name and message body are required.";
            return RedirectToAction(nameof(Index), new { tab = "broadcast" });
        }

        tpl.Name = name.Trim();
        tpl.Channel = string.IsNullOrWhiteSpace(channel) ? "WhatsApp" : channel.Trim();
        tpl.Subject = string.IsNullOrWhiteSpace(subject) ? null : subject.Trim();
        tpl.Body = body.Trim();

        await _context.SaveChangesAsync();
        TempData["Success"] = "Template updated.";
        return RedirectToAction(nameof(Index), new { tab = "broadcast" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteManyTemplates(string ids)
    {
        var tenantIdClaim = User.FindFirstValue("TenantId");
        if (!int.TryParse(tenantIdClaim, out int tenantId) || tenantId <= 0)
            return Forbid();

        var idList = (ids ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => int.TryParse(s, out var v) ? v : 0)
            .Where(v => v > 0)
            .Distinct()
            .ToList();

        if (!idList.Any())
        {
            TempData["Error"] = "Select at least one template.";
            return RedirectToAction(nameof(Index), new { tab = "broadcast" });
        }

        var matching = await _context.MarketingTemplates
            .IgnoreQueryFilters()
            .Where(t => t.TenantId == tenantId && idList.Contains(t.Id))
            .ToListAsync();

        foreach (var tpl in matching)
            tpl.IsActive = false;

        await _context.SaveChangesAsync();
        TempData["Success"] = $"{matching.Count} template(s) removed.";
        return RedirectToAction(nameof(Index), new { tab = "broadcast" });
    }
}