using System.ComponentModel.DataAnnotations;

namespace MultiverseCRM.Models;

public class MarketingTemplate : ITenantEntity
{
    public int Id { get; set; }
    public int TenantId { get; set; }

    [Required, MaxLength(120)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(30)]
    public string Channel { get; set; } = "WhatsApp"; // WhatsApp, Email, SMS

    [MaxLength(200)]
    public string? Subject { get; set; }

    [Required, MaxLength(2000)]
    public string Body { get; set; } = string.Empty;

    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}