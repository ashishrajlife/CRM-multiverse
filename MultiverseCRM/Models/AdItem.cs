using System.ComponentModel.DataAnnotations;

namespace MultiverseCRM.Models;

public class AdItem : ITenantEntity
{
    public int Id { get; set; }
    public int TenantId { get; set; }

    public int? AdAccountId { get; set; }
    public AdAccount? AdAccount { get; set; }

    public int? ProjectId { get; set; }
    public Project? Project { get; set; }

    [Required, MaxLength(150)]
    public string AdName { get; set; } = string.Empty;

    [Required, MaxLength(40)]
    public string Platform { get; set; } = "Meta Ads";

    [MaxLength(120)]
    public string? AdSetName { get; set; }

    // Matches Lead.AdId for automatic lead attribution
    [MaxLength(100)]
    public string? ExternalAdId { get; set; }

    [MaxLength(30)]
    public string Status { get; set; } = "Active"; // Active, Paused, Draft

    public decimal DailyBudget { get; set; }
    public decimal TotalSpend { get; set; }
    public int Impressions { get; set; }
    public int Clicks { get; set; }

    [MaxLength(250)]
    public string? CreativeUrl { get; set; }

    [MaxLength(500)]
    public string? Notes { get; set; }

    public DateTime? StartDate { get; set; }
    public DateTime? EndDate { get; set; }
    public string WebhookToken { get; set; } = string.Empty;
    public DateTime? LastWebhookSyncAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}