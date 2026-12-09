using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MultiverseCRM.Models;

public class Quotation : ITenantEntity
{
    public int Id { get; set; }
    public int TenantId { get; set; }

    // ═══ Lead (primary link — quotation ab Lead se banta hai) ═══
    public int LeadId { get; set; }
    public Lead Lead { get; set; } = null!;

    // ═══ Optional deal link (purana data / future use) ═══
    public int? DealId { get; set; }
    public Deal? Deal { get; set; }

    // ═══ Property details (quotation par hi save, deal ki zaroorat nahi) ═══
    [MaxLength(200)] public string? ProjectName { get; set; }
    [MaxLength(50)]  public string? UnitNumber { get; set; }
    [MaxLength(30)]  public string? PropertyType { get; set; }   // Apartment, Villa, Plot, Commercial...
    [MaxLength(20)]  public string? BHK { get; set; }
    [Column(TypeName = "decimal(18,2)")] public decimal? AreaSqft { get; set; }
    [MaxLength(300)] public string? Location { get; set; }

    [MaxLength(50)] public string QuotationNumber { get; set; } = "";
    public DateTime QuotationDate { get; set; } = DateTime.UtcNow;
    public DateTime? ValidUntil { get; set; }

    [Column(TypeName = "decimal(18,2)")] public decimal SubTotal { get; set; }
    [Column(TypeName = "decimal(5,2)")] public decimal TaxPercent { get; set; } = 5m;
    [Column(TypeName = "decimal(18,2)")] public decimal TaxAmount { get; set; }
    [Column(TypeName = "decimal(18,2)")] public decimal Discount { get; set; }
    [Column(TypeName = "decimal(18,2)")] public decimal GrandTotal { get; set; }

    [MaxLength(20)] public string Status { get; set; } = "Draft";
    // Draft, Sent, Accepted, Rejected, Expired, Cancelled

    [MaxLength(1000)] public string? Notes { get; set; }
    [MaxLength(2000)] public string? PaymentPlan { get; set; }
    [MaxLength(2000)] public string? TermsAndConditions { get; set; }

    // ═══ Approval workflow ═══
    [MaxLength(20)] public string ApprovalStatus { get; set; } = "Pending";
    [MaxLength(200)] public string? ApprovedBy { get; set; }
    public DateTime? ApprovedAt { get; set; }
    [MaxLength(500)] public string? RejectionReason { get; set; }

    // ═══ Audit ═══
    [MaxLength(128)] public string? CreatedByUserName { get; set; }
    [MaxLength(200)] public string? CreatedByDisplayName { get; set; }

    [MaxLength(200)] public string? ManagerApprovedBy { get; set; }
    public DateTime? ManagerApprovedAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<QuotationItem> Items { get; set; } = new List<QuotationItem>();

    [NotMapped]
    public bool IsExpired => ValidUntil.HasValue
        && ValidUntil.Value.Date < DateTime.UtcNow.Date
        && (Status == "Draft" || Status == "Sent");
}

public class QuotationItem
{
    public int Id { get; set; }
    public int QuotationId { get; set; }
    public Quotation Quotation { get; set; } = null!;

    [MaxLength(300)] public string Description { get; set; } = "";
    [Column(TypeName = "decimal(18,4)")] public decimal Quantity { get; set; } = 1;
    [MaxLength(20)] public string Unit { get; set; } = "Unit";
    [Column(TypeName = "decimal(18,2)")] public decimal Rate { get; set; }
    [Column(TypeName = "decimal(18,2)")] public decimal Amount { get; set; }
    public int SortOrder { get; set; }
}