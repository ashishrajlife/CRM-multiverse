using System.ComponentModel.DataAnnotations;

namespace MultiverseCRM.Models;

public static class SiteVisitStatus
{
    public const string Scheduled = "Scheduled";
    public const string CheckedIn = "Checked In";
    public const string Completed = "Completed";
    public const string Cancelled = "Cancelled";
}

public class SiteVisit : ITenantEntity
{
    public int Id { get; set; }
    public int TenantId { get; set; }
    public Tenant? Tenant { get; set; } 

    public int UserId { get; set; }
    public User? User { get; set; }

    public int? LeadId { get; set; }
    public Lead? Lead { get; set; }

    public int? ProjectId { get; set; }
    public Project? Project { get; set; }

    [MaxLength(200)]
    public string? VisitorName { get; set; }

    [MaxLength(50)]
    public string? VisitorPhone { get; set; }

    [MaxLength(40)]
    public string Status { get; set; } = SiteVisitStatus.Scheduled;

    public DateTime ScheduledAtUtc { get; set; }
    public DateTime? CheckInAtUtc { get; set; }
    public DateTime? CheckOutAtUtc { get; set; }

    public decimal? Latitude { get; set; }
    public decimal? Longitude { get; set; }

    [MaxLength(350)]
    public string? LocationAddress { get; set; }

    public decimal? AccuracyMeters { get; set; }

    [MaxLength(500)]
    public string? SelfieUrl { get; set; }

    [MaxLength(100)]
    public string? DeviceInfo { get; set; }

    [MaxLength(1000)]
    public string? FeedbackNotes { get; set; }

    public int? PropertyId { get; set; }
    [MaxLength(500)] public string? DestinationName { get; set; }
    public decimal? DestinationLat { get; set; }
    public decimal? DestinationLng { get; set; }
    public int? ReachedDistanceM { get; set; }
    [MaxLength(300)] public string? ManualReason { get; set; }
    [MaxLength(300)] public string? CancelReason { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}