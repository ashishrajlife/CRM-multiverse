using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MultiverseCRM.Models;

public class Deal : ITenantEntity
{
    public int Id { get; set; }
    public int TenantId { get; set; }

    public int? LeadId { get; set; }
    public Lead? Lead { get; set; }

    [MaxLength(64)]
    public string Stage { get; set; } = "New";

    [MaxLength(256)] public string? Project { get; set; }
    [MaxLength(32)]  public string? BHK { get; set; }
    [MaxLength(128)] public string? Location { get; set; }
    [MaxLength(128)] public string? City { get; set; }
    public decimal? AreaSqft { get; set; }

    [Column(TypeName = "decimal(18,2)")] public decimal Value { get; set; }
    [Column(TypeName = "decimal(18,2)")] public decimal? BookingAmount { get; set; }
    [Column(TypeName = "decimal(18,2)")] public decimal? ReceivedAmount { get; set; }
    public DateTime? ExpectedCloseDate { get; set; }
    public DateTime? ClosedAt { get; set; }

    [MaxLength(32)]  public string Status { get; set; } = "Open";
    [MaxLength(512)] public string? LostReason { get; set; }

    [MaxLength(128)] public string? OwnerUserName { get; set; }
    [MaxLength(128)] public string? OwnerDisplayName { get; set; }

    // ═══ NEW: Creator ═══
    [MaxLength(128)] public string? CreatedByUserName { get; set; }
    [MaxLength(200)] public string? CreatedByDisplayName { get; set; }

    [MaxLength(512)] public string? Notes { get; set; }
    [MaxLength(256)] public string? Tags { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public Property? Property { get; set; }
    public int? ProjectId { get; set; }
    public Project? ProjectEntity { get; set; }
    public int? PropertyId { get; set; }
    public Property? PropertyEntity { get; set; }

   [MaxLength(20)]
    public string ApprovalStatus { get; set; } = "Pending";
    [MaxLength(200)] public string? ApprovedBy { get; set; }
    public DateTime? ApprovedAt { get; set; }
    [MaxLength(500)] public string? RejectionReason { get; set; }
    [MaxLength(200)] public string? ManagerApprovedBy { get; set; }
    public DateTime? ManagerApprovedAt { get; set; }
    [MaxLength(200)] public string? BrokerName { get; set; }
    [MaxLength(20)] public string? BrokerMobile { get; set; }
    [Column(TypeName = "decimal(5,2)")] public decimal? BrokerPercent { get; set; }
    [Column(TypeName = "decimal(18,2)")] public decimal? BrokerAmount { get; set; }
    public ICollection<DealProject> DealProjects { get; set; } = new List<DealProject>();
    public ICollection<DealProperty> DealProperties { get; set; } = new List<DealProperty>();
}

public class DealProject
{
    public int Id { get; set; }
    public int DealId { get; set; }
    public Deal Deal { get; set; } = null!;
    public int ProjectId { get; set; }
    public Project Project { get; set; } = null!;
}

public class DealProperty
{
    public int Id { get; set; }
    public int DealId { get; set; }
    public Deal Deal { get; set; } = null!;
    public int PropertyId { get; set; }
    public Property Property { get; set; } = null!;
}