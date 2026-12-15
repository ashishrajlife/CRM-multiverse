using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MultiverseCRM.Models;

public class Invoice : ITenantEntity
{
    public int Id { get; set; }
    public int TenantId { get; set; }

    // Deal optional — manual invoice bhi ban sake
    public int? DealId { get; set; }
    public Deal? Deal { get; set; }

    public int? QuotationId { get; set; }
    public Quotation? Quotation { get; set; }

    [MaxLength(50)] public string InvoiceNumber { get; set; } = "";
    public DateTime InvoiceDate { get; set; } = DateTime.UtcNow;
    public DateTime? DueDate { get; set; }

    // ═══ Company (From) — snapshot at invoice time ═══
    [MaxLength(200)] public string? CompanyName { get; set; }
    [MaxLength(300)] public string? CompanyLogoPath { get; set; }
    [MaxLength(500)] public string? CompanyAddress { get; set; }
    [MaxLength(20)] public string? CompanyGSTIN { get; set; }
    [MaxLength(20)] public string? CompanyPAN { get; set; }
    [MaxLength(200)] public string? CompanyEmail { get; set; }
    [MaxLength(30)] public string? CompanyPhone { get; set; }

    // ═══ Customer (Bill To) — snapshot ═══
    [MaxLength(200)] public string? CustomerName { get; set; }
    [MaxLength(30)] public string? CustomerPhone { get; set; }
    [MaxLength(200)] public string? CustomerEmail { get; set; }
    [MaxLength(500)] public string? CustomerBillingAddress { get; set; }
    [MaxLength(20)] public string? CustomerGSTIN { get; set; }

    // ═══ Property / Project — snapshot ═══
    [MaxLength(200)] public string? ProjectName { get; set; }
    [MaxLength(50)] public string? UnitNumber { get; set; }
    [MaxLength(50)] public string? PropertyType { get; set; }
    [MaxLength(20)] public string? BHK { get; set; }
    [Column(TypeName = "decimal(18,2)")] public decimal? AreaSqft { get; set; }
    [MaxLength(200)] public string? Location { get; set; }
    [MaxLength(50)] public string? DealReference { get; set; }

    // ═══ Amounts ═══
    [Column(TypeName = "decimal(18,2)")] public decimal SubTotal { get; set; }
    [Column(TypeName = "decimal(5,2)")] public decimal TaxPercent { get; set; } = 5m;
    [Column(TypeName = "decimal(18,2)")] public decimal TaxAmount { get; set; }
    [Column(TypeName = "decimal(18,2)")] public decimal Discount { get; set; }
    [Column(TypeName = "decimal(18,2)")] public decimal GrandTotal { get; set; }
    [Column(TypeName = "decimal(18,2)")] public decimal AmountPaid { get; set; }
    [Column(TypeName = "decimal(18,2)")] public decimal BalanceDue { get; set; }

    [MaxLength(20)] public string Status { get; set; } = "Draft";

    [MaxLength(1000)] public string? Notes { get; set; }
    [MaxLength(2000)] public string? TermsAndConditions { get; set; }

    // ═══ Custom fields visibility (JSON array of field keys) ═══
    [MaxLength(1000)] public string? IncludedFieldsJson { get; set; }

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