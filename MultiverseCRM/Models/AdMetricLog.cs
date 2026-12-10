using System.ComponentModel.DataAnnotations;

namespace MultiverseCRM.Models;

public class AdMetricLog : ITenantEntity
{
    public int Id { get; set; }
    public int TenantId { get; set; }

    public int AdItemId { get; set; }
    public AdItem AdItem { get; set; } = null!;

    public DateTime MetricDate { get; set; } // UTC Date (yyyy-MM-dd)
    public decimal Spend { get; set; }
    public int Impressions { get; set; }
    public int Clicks { get; set; }
    public int PlatformLeads { get; set; }

    [MaxLength(40)]
    public string Source { get; set; } = "Manual"; // Manual, CSV, MetaSync, GoogleSync

    [MaxLength(120)]
    public string? RecordedBy { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}