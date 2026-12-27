using System.ComponentModel.DataAnnotations;
using MultiverseCRM.Services;

namespace MultiverseCRM.Models;

public class AdAccount : ITenantEntity
{
    public int Id { get; set; }
    public int TenantId { get; set; }

    [Required, MaxLength(120)]
    public string AccountName { get; set; } = string.Empty;

    [Required, MaxLength(40)]
    public string Platform { get; set; } = "Meta Ads"; // Meta Ads, Google Ads, YouTube, LinkedIn, Other

    [MaxLength(120)]
    public string? ExternalAccountId { get; set; }

    [MaxLength(10)]
    public string Currency { get; set; } = "INR";

    public bool IsActive { get; set; } = true;
    public DateTime? LastSyncedAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<AdItem> Ads { get; set; } = new List<AdItem>();
    [MaxLength(64)]
    public string WebhookToken { get; set; } = WebhookTokenService.NewToken("acct");

    [MaxLength(200)]
    public string? LastSyncError { get; set; }
}