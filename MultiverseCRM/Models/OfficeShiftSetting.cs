using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MultiverseCRM.Models;

[Table("OfficeShiftSettings")]
public class OfficeShiftSetting : ITenantEntity
{
    public int Id { get; set; }

    public int TenantId { get; set; }
    public Tenant Tenant { get; set; } = null!;

    // Null = Tenant/Office default timing; Non-null = Specific employee override
    public int? UserId { get; set; }
    public User? User { get; set; }

    [MaxLength(100)]
    public string ShiftName { get; set; } = "Standard Office Shift";

    public TimeSpan OfficeInTimeIst { get; set; } = new(9, 30, 0);
    public TimeSpan OfficeOutTimeIst { get; set; } = new(18, 30, 0);

    // Grace minutes after OfficeInTimeIst before marking Late In
    public int GraceMinutes { get; set; } = 15;

    public bool IsActive { get; set; } = true;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}