using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MultiverseCRM.Models;

public class Invoice : ITenantEntity
{
    public int Id { get; set; }
    public int TenantId { get; set; }

    public int DealId { get; set; }
    public Deal Deal { get; set; } = null!;

    public int? QuotationId { get; set; }
    public Quotation? Quotation { get; set; }

    [MaxLength(50)] public string InvoiceNumber { get; set; } = "";
    public DateTime InvoiceDate { get; set; } = DateTime.UtcNow;
    public DateTime? DueDate { get; set; }

    [Column(TypeName = "decimal(18,2)")] public decimal SubTotal { get; set; }
    [Column(TypeName = "decimal(5,2)")] public decimal TaxPercent { get; set; } = 5m;
    [Column(TypeName = "decimal(18,2)")] public decimal TaxAmount { get; set; }
    [Column(TypeName = "decimal(18,2)")] public decimal Discount { get; set; }
    [Column(TypeName = "decimal(18,2)")] public decimal GrandTotal { get; set; }
    [Column(TypeName = "decimal(18,2)")] public decimal AmountPaid { get; set; }
    [Column(TypeName = "decimal(18,2)")] public decimal BalanceDue { get; set; }

    [MaxLength(20)] public string Status { get; set; } = "Draft";
    // Draft, Sent, PartiallyPaid, Paid, Overdue, Cancelled

    [MaxLength(1000)] public string? Notes { get; set; }
    [MaxLength(2000)] public string? TermsAndConditions { get; set; }

    // ═══ Approval workflow ═══
    [MaxLength(20)] public string ApprovalStatus { get; set; } = "Pending";
    [MaxLength(200)] public string? ApprovedBy { get; set; }
    public DateTime? ApprovedAt { get; set; }
    [MaxLength(500)] public string? RejectionReason { get; set; }

    // ═══ Audit ═══
    [MaxLength(128)] public string? CreatedByUserName { get; set; }
    [MaxLength(200)] public string? CreatedByDisplayName { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<InvoiceItem> Items { get; set; } = new List<InvoiceItem>();
    public ICollection<Payment> Payments { get; set; } = new List<Payment>();
}

public class InvoiceItem
{
    public int Id { get; set; }
    public int InvoiceId { get; set; }
    public Invoice Invoice { get; set; } = null!;

    [MaxLength(300)] public string Description { get; set; } = "";
    [Column(TypeName = "decimal(18,4)")] public decimal Quantity { get; set; } = 1;
    [MaxLength(20)] public string Unit { get; set; } = "Unit";
    [Column(TypeName = "decimal(18,2)")] public decimal Rate { get; set; }
    [Column(TypeName = "decimal(18,2)")] public decimal Amount { get; set; }
    public int SortOrder { get; set; }
}