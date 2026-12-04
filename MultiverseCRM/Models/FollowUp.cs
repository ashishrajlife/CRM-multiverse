using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MultiverseCRM.Models;

public static class FollowUpStatus
{
    public const string Pending = "Pending";
    public const string Done = "Done";
}

public class FollowUp : ITenantEntity
{
    public int Id { get; set; }
    public int TenantId { get; set; }

    public int LeadId { get; set; }
    public Lead Lead { get; set; } = null!;

    [Column(TypeName = "date")]
    public DateTime DueDate { get; set; }

    [MaxLength(1000)]
    public string? Remark { get; set; }

    [Required, MaxLength(10)]
    public string Status { get; set; } = FollowUpStatus.Pending;

    [MaxLength(50)]
    public string? AssignedTo { get; set; }

    public DateTime? CompletedAt { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [MaxLength(100)]
    public string? CreatedBy { get; set; }

    public DateTime? UpdatedAt { get; set; }
}