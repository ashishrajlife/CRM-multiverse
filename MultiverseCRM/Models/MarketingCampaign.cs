using System.ComponentModel.DataAnnotations;
using MultiverseCRM.Services;

namespace MultiverseCRM.Models;

public class MarketingCampaign : ITenantEntity
{
    public int Id { get; set; }
    public int TenantId { get; set; }

    [Required, MaxLength(150)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(60)]
    public string Channel { get; set; } = "Website"; // Meta, Google, Website, Portal, WhatsApp, Offline

    public int? ProjectId { get; set; }
    public Project? ProjectEntity { get; set; }

    public decimal Budget { get; set; }
    public DateTime? StartDate { get; set; }
    public DateTime? EndDate { get; set; }

    [MaxLength(30)]
    public string Status { get; set; } = "Active"; // Active, Paused, Completed

    [Required, MaxLength(80)]
    public string WebhookToken { get; set; } = WebhookTokenService.NewCampaignToken();

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}