using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MultiverseCRM.Models;

[Table("AttendancePunches")]
public class AttendancePunch : ITenantEntity
{
    public int Id { get; set; }

    public int TenantId { get; set; }
    public Tenant Tenant { get; set; } = null!;

    public int UserId { get; set; }
    public User User { get; set; } = null!;

    [Required, MaxLength(100)]
    public string CompanySubdomain { get; set; } = "";

    [Required, MaxLength(100)]
    public string Username { get; set; } = "";

    [Required, MaxLength(20)]
    public string PunchType { get; set; } = ""; // "CheckIn" or "CheckOut"

    [Column(TypeName = "decimal(9,6)")]
    public decimal Latitude { get; set; }

    [Column(TypeName = "decimal(9,6)")]
    public decimal Longitude { get; set; }

    [MaxLength(350)]
public string? LocationAddress { get; set; }

    public double? AccuracyMeters { get; set; }

    [MaxLength(500)]
    public string? SelfieUrl { get; set; }

    [MaxLength(200)]
    public string? DeviceInfo { get; set; }

    public DateTime PunchedAtUtc { get; set; } = DateTime.UtcNow;
}