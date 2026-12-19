using System.ComponentModel.DataAnnotations;

namespace MultiverseCRM.Models;

public class CallLog : ITenantEntity
{
    public int Id { get; set; }
    public int TenantId { get; set; }

    public int LeadId { get; set; }
    public Lead? Lead { get; set; }

    [Required, MaxLength(128)]
    public string UserId { get; set; } = string.Empty;

    [Required, MaxLength(120)]
    public string CallerName { get; set; } = string.Empty;

    [Required, MaxLength(32)]
    public string PhoneDialed { get; set; } = string.Empty;

    [MaxLength(16)]
    public string Direction { get; set; } = "Outbound";

    [MaxLength(32)]
    public string Outcome { get; set; } = "Connected";

    public int DurationSeconds { get; set; }
    public string? Notes { get; set; }
    public DateTime? NextFollowUpAt { get; set; }

    public DateTime StartedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}