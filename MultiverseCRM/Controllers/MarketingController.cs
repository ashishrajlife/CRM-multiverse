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
    private readonly IWebHostEnvironment _env;

    public MarketingController(AppDbContext context, IWebHostEnvironment env)
    {
        _context = context;
        _env = env;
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
        public int TotalWonLeads { get; set; }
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

        if (string.Equals(tab, "broadcast", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToAction(nameof(Broadcast), new
            {
                templateId,
                projectId,
                leadStatus,
                page,
                pageSize
            });
        }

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

        var wonLeadIds = await _context.Deals
            .IgnoreQueryFilters()
            .Where(d => d.TenantId == tenantId
                     && d.LeadId.HasValue
                     && (d.Status == "Won" || d.Status == "Closed Won" || d.Stage == "Won" || d.Stage == "Closed Won" || d.Stage == "Booking"))
            .Select(d => d.LeadId!.Value)
            .Distinct()
            .ToListAsync();

        var wonLeadIdSet = wonLeadIds.ToHashSet();

        var campaignLeadsList = await _context.Leads
            .IgnoreQueryFilters()
            .Where(l => l.TenantId == tenantId && l.CampaignId.HasValue && campaignIds.Contains(l.CampaignId.Value))
            .Select(l => new { l.Id, l.CampaignId, l.Status })
            .ToListAsync();

        static bool IsSiteVisitStatus(string? s) =>
            !string.IsNullOrWhiteSpace(s) &&
            (s.Equals("Visit Completed", StringComparison.OrdinalIgnoreCase) ||
             s.Equals("Site Visit", StringComparison.OrdinalIgnoreCase) ||
             s.Equals("Site Visited", StringComparison.OrdinalIgnoreCase));

        static bool IsWonLeadStatus(string? s) =>
            !string.IsNullOrWhiteSpace(s) &&
            (s.Equals("Booked", StringComparison.OrdinalIgnoreCase) ||
             s.Equals("Converted", StringComparison.OrdinalIgnoreCase) ||
             s.Equals("Won", StringComparison.OrdinalIgnoreCase) ||
             s.Equals("Closed Won", StringComparison.OrdinalIgnoreCase));

            var leadStatsByCampaign = campaignLeadsList
                .GroupBy(l => l.CampaignId!.Value)
                .ToDictionary(
                    g => g.Key,
                    g => new
                    {
                        CampaignId = g.Key,
                        TotalLeads = g.Count(),
                        SiteVisits = g.Count(x => IsSiteVisitStatus(x.Status)),
                        WonLeads = g.Count(x => string.Equals(x.Status?.Trim(), LeadStatus.Converted, StringComparison.OrdinalIgnoreCase))
                    });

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
        var totalWonAll = allCampaignRows.Sum(c => c.WonLeads);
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

       var dbStatuses = await _context.Leads
            .IgnoreQueryFilters()
            .Where(l => l.TenantId == tenantId && l.Status != null && l.Status != "")
            .Select(l => l.Status!)
            .Distinct()
            .ToListAsync();

        var leadStatuses = dbStatuses
            .Append(LeadStatus.Converted)
            .Select(s => s.Trim())
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(s => s)
            .ToList();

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
            TotalWonLeads = totalWonAll,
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
            WebhookToken = WebhookTokenService.NewCampaignToken(),   // ← updated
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
    public async Task<IActionResult> RotateCampaignWebhookToken(int id)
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
            return RedirectToAction(nameof(Index), new { tab = "webhooks" });
        }

        campaign.WebhookToken = WebhookTokenService.NewCampaignToken();
        campaign.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        TempData["Success"] = $"Webhook URL rotated for '{campaign.Name}'. Purana URL invalid ho gaya.";
        return RedirectToAction(nameof(Index), new { tab = "webhooks" });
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

        return RedirectToAction(nameof(Broadcast));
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

    public class BroadcastPageVm
    {
        public string TenantName { get; set; } = "";
        public List<TemplateRowVm> Templates { get; set; } = new();
        public List<Project> Projects { get; set; } = new();
        public List<string> LeadStatuses { get; set; } = new();

        public int? SelectedTemplateId { get; set; }
        public int? SelectedProjectId { get; set; }
        public string? SelectedLeadStatus { get; set; }

        public int MatchedLeadsCount { get; set; }
        public List<BroadcastPreviewItemVm> PreviewLeads { get; set; } = new();
        public int Page { get; set; } = 1;
        public int PageSize { get; set; } = 10;
        public int TotalCount { get; set; }

        public List<MarketingBroadcastJob> RecentJobs { get; set; } = new();
    }

    public class TemplateWithMediaVm : TemplateRowVm
    {
        public string? MediaKind { get; set; }
        public string? MediaFileName { get; set; }
        public string? MediaUrl { get; set; }
    }

    [HttpGet]
    public async Task<IActionResult> Broadcast(
        int? templateId = null,
        int? projectId = null,
        string? leadStatus = null,
        int page = 1,
        int pageSize = 10,
        CancellationToken ct = default)
    {
        var tenantIdClaim = User.FindFirstValue("TenantId");
        if (!int.TryParse(tenantIdClaim, out int tenantId) || tenantId <= 0)
            return Forbid();

        var allowedSizes = new[] { 10, 25, 50, 100 };
        pageSize = allowedSizes.Contains(pageSize) ? pageSize : 10;
        page = Math.Max(1, page);

        var tenant = await _context.Tenants
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(t => t.Id == tenantId, ct);

        var projects = await _context.Projects
            .IgnoreQueryFilters()
            .Where(p => p.TenantId == tenantId)
            .OrderBy(p => p.Name)
            .ToListAsync(ct);

        var rawTemplates = await _context.MarketingTemplates
            .IgnoreQueryFilters()
            .Where(t => t.TenantId == tenantId && t.IsActive)
            .OrderByDescending(t => t.Id)
            .ToListAsync(ct);

        var tplIds = rawTemplates.Select(t => t.Id).ToList();
        var mediaMap = await _context.MarketingTemplateMedias
            .IgnoreQueryFilters()
            .Where(m => m.TenantId == tenantId && tplIds.Contains(m.MarketingTemplateId))
            .OrderByDescending(m => m.Id)
            .ToListAsync(ct);

        var latestMediaByTpl = mediaMap
            .GroupBy(m => m.MarketingTemplateId)
            .ToDictionary(g => g.Key, g => g.First());

        var templates = rawTemplates.Select(t =>
        {
            latestMediaByTpl.TryGetValue(t.Id, out var med);
            return new TemplateWithMediaVm
            {
                Id = t.Id,
                Name = t.Name,
                Channel = t.Channel,
                Subject = t.Subject,
                Body = t.Body,
                MediaKind = med?.MediaKind,
                MediaFileName = med?.FileName,
                MediaUrl = med?.RelativeUrl
            };
        }).ToList();

       var dbStatuses = await _context.Leads
            .IgnoreQueryFilters()
            .Where(l => l.TenantId == tenantId && l.Status != null && l.Status != "")
            .Select(l => l.Status!)
            .Distinct()
            .ToListAsync(ct);

        var leadStatuses = dbStatuses
            .Append(LeadStatus.Converted)
            .Select(s => s.Trim())
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(s => s)
            .ToList();

        var leadsQuery = BuildBroadcastLeadsQuery(tenantId, projectId, leadStatus, projects);
        var totalMatched = await leadsQuery.CountAsync(ct);

        var totalPages = Math.Max(1, (int)Math.Ceiling(totalMatched / (double)pageSize));
        var safePage = Math.Min(page, totalPages);

        var selectedTpl = templates.FirstOrDefault(t => t.Id == templateId);
        var selectedProject = projectId.HasValue ? projects.FirstOrDefault(p => p.Id == projectId.Value) : null;
        var defaultProjectName = selectedProject?.Name ?? "our project";
        var bodyTemplate = selectedTpl?.Body ?? "";

        var previewLeads = new List<BroadcastPreviewItemVm>();
        if (templateId.HasValue)
        {
            var slice = await leadsQuery
                .OrderByDescending(l => l.Id)
                .Skip((safePage - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync(ct);

            previewLeads = slice.Select(l =>
            {
                var projLabel = !string.IsNullOrWhiteSpace(l.Project) ? l.Project : defaultProjectName;
                var rendered = RenderTemplateBody(bodyTemplate, l.FullName, projLabel);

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

        var recentJobs = await _context.MarketingBroadcastJobs
            .IgnoreQueryFilters()
            .Where(j => j.TenantId == tenantId)
            .OrderByDescending(j => j.Id)
            .Take(8)
            .ToListAsync(ct);

        var vm = new BroadcastPageVm
        {
            TenantName = tenant?.Name ?? "Workspace",
            Templates = templates.Cast<TemplateRowVm>().ToList(),
            Projects = projects,
            LeadStatuses = leadStatuses,
            SelectedTemplateId = templateId,
            SelectedProjectId = projectId,
            SelectedLeadStatus = leadStatus,
            MatchedLeadsCount = totalMatched,
            PreviewLeads = previewLeads,
            Page = safePage,
            PageSize = pageSize,
            TotalCount = totalMatched,
            RecentJobs = recentJobs
        };

        ViewData["TemplatesWithMedia"] = templates;
        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateTemplateWithMedia(
        string name,
        string channel,
        string? subject,
        string body,
        IFormFile? attachment,
        CancellationToken ct = default)
    {
        var tenantIdClaim = User.FindFirstValue("TenantId");
        if (!int.TryParse(tenantIdClaim, out int tenantId) || tenantId <= 0)
            return Forbid();

        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(body))
        {
            TempData["Error"] = "Template name and message body are required.";
            return RedirectToAction(nameof(Broadcast));
        }

        var tpl = new MarketingTemplate
        {
            TenantId = tenantId,
            Name = name.Trim(),
            Channel = string.IsNullOrWhiteSpace(channel) ? "WhatsApp" : channel.Trim(),
            Subject = string.IsNullOrWhiteSpace(subject) ? null : subject.Trim(),
            Body = body, // Preserve exact user spacing/formatting
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };

        _context.MarketingTemplates.Add(tpl);
        await _context.SaveChangesAsync(ct);

        if (attachment != null && attachment.Length > 0)
        {
            const long maxBytes = 10 * 1024 * 1024; // 10 MB
            if (attachment.Length > maxBytes)
            {
                TempData["Error"] = "Template saved, but attachment exceeds 10 MB limit.";
                return RedirectToAction(nameof(Broadcast));
            }

            var ext = Path.GetExtension(attachment.FileName).ToLowerInvariant();
            var imgExts = new[] { ".jpg", ".jpeg", ".png", ".webp", ".gif" };
            var docExts = new[] { ".pdf", ".doc", ".docx", ".xls", ".xlsx", ".csv", ".txt" };

            string mediaKind;
            if (imgExts.Contains(ext))
                mediaKind = "Image";
            else if (docExts.Contains(ext))
                mediaKind = "Document";
            else
            {
                TempData["Error"] = "Template saved, but unsupported file type was skipped.";
                return RedirectToAction(nameof(Broadcast));
            }

            var folderRel = $"/uploads/marketing/{tenantId}";
            var folderAbs = Path.Combine(_env.WebRootPath ?? Path.Combine(Directory.GetCurrentDirectory(), "wwwroot"), "uploads", "marketing", tenantId.ToString());
            Directory.CreateDirectory(folderAbs);

            var safeFileName = $"{Guid.NewGuid():N}{ext}";
            var fullPath = Path.Combine(folderAbs, safeFileName);

            await using (var fs = new FileStream(fullPath, FileMode.Create))
            {
                await attachment.CopyToAsync(fs, ct);
            }

            _context.MarketingTemplateMedias.Add(new MarketingTemplateMedia
            {
                TenantId = tenantId,
                MarketingTemplateId = tpl.Id,
                MediaKind = mediaKind,
                FileName = Path.GetFileName(attachment.FileName),
                RelativeUrl = $"{folderRel}/{safeFileName}",
                FileSizeBytes = attachment.Length,
                CreatedAtUtc = DateTime.UtcNow
            });

            await _context.SaveChangesAsync(ct);
        }

        TempData["Success"] = "Template saved and ready for preview & broadcast.";
        return RedirectToAction(nameof(Broadcast), new { templateId = tpl.Id });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateTemplateWithMedia(
        int id,
        string name,
        string channel,
        string? subject,
        string body,
        IFormFile? attachment,
        bool removeExistingMedia = false,
        CancellationToken ct = default)
    {
        var tenantIdClaim = User.FindFirstValue("TenantId");
        if (!int.TryParse(tenantIdClaim, out int tenantId) || tenantId <= 0)
            return Forbid();

        if (id <= 0 || string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(body))
        {
            TempData["Error"] = "Template name and message body are required.";
            return RedirectToAction(nameof(Broadcast));
        }

        var tpl = await _context.MarketingTemplates
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(t => t.Id == id && t.TenantId == tenantId && t.IsActive, ct);

        if (tpl == null)
        {
            TempData["Error"] = "Template not found.";
            return RedirectToAction(nameof(Broadcast));
        }

        tpl.Name = name.Trim();
        tpl.Channel = string.IsNullOrWhiteSpace(channel) ? "WhatsApp" : channel.Trim();
        tpl.Subject = string.IsNullOrWhiteSpace(subject) ? null : subject.Trim();
        tpl.Body = body; // Preserve exact user spacing/formatting

        var existingMediaList = await _context.MarketingTemplateMedias
            .IgnoreQueryFilters()
            .Where(m => m.TenantId == tenantId && m.MarketingTemplateId == tpl.Id)
            .ToListAsync(ct);

        if (removeExistingMedia && existingMediaList.Count > 0)
        {
            _context.MarketingTemplateMedias.RemoveRange(existingMediaList);
        }

        if (attachment != null && attachment.Length > 0)
        {
            const long maxBytes = 10 * 1024 * 1024; // 10 MB
            if (attachment.Length > maxBytes)
            {
                await _context.SaveChangesAsync(ct);
                TempData["Error"] = "Template updated, but attachment exceeds 10 MB limit.";
                return RedirectToAction(nameof(Broadcast), new { templateId = tpl.Id });
            }

            var ext = Path.GetExtension(attachment.FileName).ToLowerInvariant();
            var imgExts = new[] { ".jpg", ".jpeg", ".png", ".webp", ".gif" };
            var docExts = new[] { ".pdf", ".doc", ".docx", ".xls", ".xlsx", ".csv", ".txt" };

            string mediaKind;
            if (imgExts.Contains(ext))
                mediaKind = "Image";
            else if (docExts.Contains(ext))
                mediaKind = "Document";
            else
            {
                await _context.SaveChangesAsync(ct);
                TempData["Error"] = "Template updated, but unsupported file type was skipped.";
                return RedirectToAction(nameof(Broadcast), new { templateId = tpl.Id });
            }

            if (existingMediaList.Count > 0)
                _context.MarketingTemplateMedias.RemoveRange(existingMediaList);

            var folderRel = $"/uploads/marketing/{tenantId}";
            var folderAbs = Path.Combine(
                _env.WebRootPath ?? Path.Combine(Directory.GetCurrentDirectory(), "wwwroot"),
                "uploads", "marketing", tenantId.ToString());
            Directory.CreateDirectory(folderAbs);

            var safeFileName = $"{Guid.NewGuid():N}{ext}";
            var fullPath = Path.Combine(folderAbs, safeFileName);

            await using (var fs = new FileStream(fullPath, FileMode.Create))
            {
                await attachment.CopyToAsync(fs, ct);
            }

            _context.MarketingTemplateMedias.Add(new MarketingTemplateMedia
            {
                TenantId = tenantId,
                MarketingTemplateId = tpl.Id,
                MediaKind = mediaKind,
                FileName = Path.GetFileName(attachment.FileName),
                RelativeUrl = $"{folderRel}/{safeFileName}",
                FileSizeBytes = attachment.Length,
                CreatedAtUtc = DateTime.UtcNow
            });
        }

        await _context.SaveChangesAsync(ct);
        TempData["Success"] = $"Template '{tpl.Name}' updated.";
        return RedirectToAction(nameof(Broadcast), new { templateId = tpl.Id });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> StartBulkBroadcast(
        int templateId,
        int? projectId,
        string? leadStatus,
        string? selectedLeadIds = null,
        int? maxLeads = null,
        CancellationToken ct = default)
    {
        var tenantIdClaim = User.FindFirstValue("TenantId");
        if (!int.TryParse(tenantIdClaim, out int tenantId) || tenantId <= 0)
            return Forbid();

        var tpl = await _context.MarketingTemplates
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(t => t.Id == templateId && t.TenantId == tenantId && t.IsActive, ct);

        if (tpl == null)
        {
            TempData["Error"] = "Please select a valid active template.";
            return RedirectToAction(nameof(Broadcast));
        }

        var media = await _context.MarketingTemplateMedias
            .IgnoreQueryFilters()
            .Where(m => m.TenantId == tenantId && m.MarketingTemplateId == tpl.Id)
            .OrderByDescending(m => m.Id)
            .FirstOrDefaultAsync(ct);

        var projects = await _context.Projects
            .IgnoreQueryFilters()
            .Where(p => p.TenantId == tenantId)
            .ToListAsync(ct);

        var selectedProject = projectId.HasValue ? projects.FirstOrDefault(p => p.Id == projectId.Value) : null;
        var defaultProjectName = selectedProject?.Name ?? "our project";

        var parsedIds = (selectedLeadIds ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => int.TryParse(s, out var id) ? id : 0)
            .Where(id => id > 0)
            .Distinct()
            .ToList();

        var query = BuildBroadcastLeadsQuery(tenantId, projectId, leadStatus, projects);

        if (parsedIds.Count > 0)
        {
            query = query.Where(l => parsedIds.Contains(l.Id));
        }

        query = query.OrderByDescending(l => l.Id);

        if (maxLeads.HasValue && maxLeads.Value > 0)
            query = query.Take(Math.Min(maxLeads.Value, 50000));

        var leads = await query.Select(l => new
        {
            l.Id,
            l.FullName,
            l.Phone,
            l.Email,
            l.Project
        }).ToListAsync(ct);

        if (leads.Count == 0)
        {
            TempData["Error"] = "No leads matched the selected broadcast criteria.";
            return RedirectToAction(nameof(Broadcast), new { templateId, projectId, leadStatus });
        }

        var job = new MarketingBroadcastJob
        {
            TenantId = tenantId,
            TemplateId = tpl.Id,
            TemplateName = tpl.Name,
            Channel = tpl.Channel,
            Subject = tpl.Subject,
            MessageBody = tpl.Body,
            MediaKind = media?.MediaKind,
            MediaFileName = media?.FileName,
            MediaUrl = media?.RelativeUrl,
            ProjectId = projectId,
            LeadStatusFilter = leadStatus,
            Status = "Queued",
            TotalCount = leads.Count,
            CreatedBy = User.Identity?.Name ?? "User",
            CreatedAtUtc = DateTime.UtcNow
        };

        _context.MarketingBroadcastJobs.Add(job);
        await _context.SaveChangesAsync(ct);

        var isEmail = string.Equals(tpl.Channel, "Email", StringComparison.OrdinalIgnoreCase);

        const int insertChunkSize = 500;
        for (int i = 0; i < leads.Count; i += insertChunkSize)
        {
            var chunk = leads.Skip(i).Take(insertChunkSize).Select(l =>
            {
                var projLabel = !string.IsNullOrWhiteSpace(l.Project) ? l.Project : defaultProjectName;
                var rendered = RenderTemplateBody(tpl.Body, l.FullName, projLabel);
                var address = isEmail ? (l.Email ?? "").Trim() : (l.Phone ?? "").Trim();

                return new MarketingBroadcastLog
                {
                    JobId = job.Id,
                    TenantId = tenantId,
                    LeadId = l.Id,
                    LeadName = l.FullName ?? "Lead",
                    RecipientAddress = address,
                    RenderedMessage = rendered,
                    DeliveryStatus = "Pending"
                };
            }).ToList();

            _context.MarketingBroadcastLogs.AddRange(chunk);
            await _context.SaveChangesAsync(ct);
        }

        var modeLabel = parsedIds.Count > 0 ? $"{leads.Count:N0} selected leads" : $"{leads.Count:N0} matched leads";
        TempData["Success"] = $"Broadcast job #{job.Id} queued for {modeLabel}. Background worker is processing in batches.";
        return RedirectToAction(nameof(Broadcast), new { templateId, projectId, leadStatus });
    }

    [HttpGet]
    public async Task<IActionResult> ExportExcel(
        int templateId,
        int? projectId = null,
        string? leadStatus = null,
        CancellationToken ct = default)
    {
        var tenantIdClaim = User.FindFirstValue("TenantId");
        if (!int.TryParse(tenantIdClaim, out int tenantId) || tenantId <= 0)
            return Forbid();

        var tpl = await _context.MarketingTemplates
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(t => t.Id == templateId && t.TenantId == tenantId && t.IsActive, ct);

        if (tpl == null)
            return BadRequest("Invalid template.");

        var projects = await _context.Projects
            .IgnoreQueryFilters()
            .Where(p => p.TenantId == tenantId)
            .ToListAsync(ct);

        var selectedProject = projectId.HasValue ? projects.FirstOrDefault(p => p.Id == projectId.Value) : null;
        var defaultProjectName = selectedProject?.Name ?? "our project";

        var leads = await BuildBroadcastLeadsQuery(tenantId, projectId, leadStatus, projects)
            .OrderByDescending(l => l.Id)
            .Select(l => new { l.Id, l.FullName, l.Phone, l.Email, l.Status, l.Project })
            .ToListAsync(ct);

        static string XmlEsc(string? s) => System.Security.SecurityElement.Escape(s ?? "") ?? "";

        var rowsXml = new System.Text.StringBuilder();
        var headers = new[] { "LeadId", "Name", "Phone", "Email", "Status", "Channel", "PersonalizedMessage" };
        rowsXml.Append("<row>");
        foreach (var h in headers)
            rowsXml.Append($"<c t=\"inlineStr\"><is><t>{XmlEsc(h)}</t></is></c>");
        rowsXml.Append("</row>");

        foreach (var l in leads)
        {
            var projLabel = !string.IsNullOrWhiteSpace(l.Project) ? l.Project : defaultProjectName;
            var msg = RenderTemplateBody(tpl.Body, l.FullName, projLabel);
            var vals = new[] { l.Id.ToString(), l.FullName, l.Phone, l.Email, l.Status, tpl.Channel, msg };
            rowsXml.Append("<row>");
            foreach (var v in vals)
                rowsXml.Append($"<c t=\"inlineStr\"><is><t xml:space=\"preserve\">{XmlEsc(v)}</t></is></c>");
            rowsXml.Append("</row>");
        }

        var sheetXml = $"""
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
  <sheetData>{rowsXml}</sheetData>
</worksheet>
""";

        var workbookXml = """
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
  <sheets><sheet name="BroadcastLeads" sheetId="1" r:id="rId1"/></sheets>
</workbook>
""";

        var workbookRelsXml = """
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>
</Relationships>
""";

        var rootRelsXml = """
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>
</Relationships>
""";

        var contentTypesXml = """
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Types xmlns="http://schemas.openxmlformats.org/package/2006/package/ctypes">
  <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
  <Default Extension="xml" ContentType="application/xml"/>
  <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
  <Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
</Types>
""";

        using var ms = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        {
            void AddEntry(string path, string content)
            {
                var entry = zip.CreateEntry(path, System.IO.Compression.CompressionLevel.Fastest);
                using var sw = new StreamWriter(entry.Open(), System.Text.Encoding.UTF8);
                sw.Write(content);
            }

            AddEntry("[Content_Types].xml", contentTypesXml);
            AddEntry("_rels/.rels", rootRelsXml);
            AddEntry("xl/workbook.xml", workbookXml);
            AddEntry("xl/_rels/workbook.xml.rels", workbookRelsXml);
            AddEntry("xl/worksheets/sheet1.xml", sheetXml);
        }

        return File(
            ms.ToArray(),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            $"broadcast_{tpl.Channel.ToLowerInvariant()}_{DateTime.UtcNow:yyyyMMddHHmm}.xlsx");
    }

    [HttpGet]
    public async Task<IActionResult> BroadcastJobStatus(int jobId, CancellationToken ct = default)
    {
        var tenantIdClaim = User.FindFirstValue("TenantId");
        if (!int.TryParse(tenantIdClaim, out int tenantId) || tenantId <= 0)
            return Forbid();

        var job = await _context.MarketingBroadcastJobs
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(j => j.Id == jobId && j.TenantId == tenantId, ct);

        if (job == null)
            return NotFound();

        var pct = job.TotalCount > 0
            ? Math.Round((double)job.ProcessedCount * 100.0 / job.TotalCount, 1)
            : 0.0;

        return Json(new
        {
            job.Id,
            job.Status,
            job.TotalCount,
            job.ProcessedCount,
            job.SentCount,
            job.FailedCount,
            job.SkippedCount,
            percent = pct
        });
    }

    private IQueryable<Lead> BuildBroadcastLeadsQuery(int tenantId, int? projectId, string? leadStatus, List<Project> projects)
    {
        var query = _context.Leads
            .IgnoreQueryFilters()
            .Where(l => l.TenantId == tenantId);

        if (projectId.HasValue && projectId.Value > 0)
        {
            var projName = projects.FirstOrDefault(p => p.Id == projectId.Value)?.Name;
            query = query.Where(l =>
                l.ProjectId == projectId.Value ||
                (projName != null && l.Project != null && l.Project.Contains(projName)));
        }

        if (!string.IsNullOrWhiteSpace(leadStatus))
        {
            query = query.Where(l => l.Status == leadStatus);
        }

        return query;
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteCampaign(int id)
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

        // Check if campaign has leads — agar leads hain to soft delete (Status = "Deleted")
        var hasLeads = await _context.Leads
            .IgnoreQueryFilters()
            .AnyAsync(l => l.TenantId == tenantId && l.CampaignId == campaign.Id);

        if (hasLeads)
        {
            // Soft delete — leads preserve rahenge, campaign "Deleted" status mein
            campaign.Status = "Deleted";
            campaign.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();

            TempData["Success"] = $"Campaign '{campaign.Name}' archived (soft-deleted). Lead history preserved.";
        }
        else
        {
            // Hard delete — koi lead nahi hai, to campaign remove kar do
            _context.MarketingCampaigns.Remove(campaign);
            await _context.SaveChangesAsync();

            TempData["Success"] = $"Campaign '{campaign.Name}' deleted permanently.";
        }

        return RedirectToAction(nameof(Index), new { tab = "campaigns" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RestoreCampaign(int id)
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

        if (!string.Equals(campaign.Status, "Deleted", StringComparison.OrdinalIgnoreCase))
        {
            TempData["Error"] = "Campaign is not archived.";
            return RedirectToAction(nameof(Index), new { tab = "campaigns" });
        }

        campaign.Status = "Active";
        campaign.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        TempData["Success"] = $"Campaign '{campaign.Name}' restored to Active.";
        return RedirectToAction(nameof(Index), new { tab = "campaigns" });
    }

    private static string RenderTemplateBody(string templateBody, string? fullName, string projectName)
    {
        return (templateBody ?? "")
            .Replace("{{Name}}", string.IsNullOrWhiteSpace(fullName) ? "there" : fullName.Trim(), StringComparison.OrdinalIgnoreCase)
            .Replace("{{Project}}", string.IsNullOrWhiteSpace(projectName) ? "our project" : projectName.Trim(), StringComparison.OrdinalIgnoreCase);
    }
}