using System.ComponentModel.DataAnnotations;
using MultiverseCRM.Models;

namespace MultiverseCRM.ViewModels;

public class QuotationItemInput
{
    [Required(ErrorMessage = "Item description is required."), MaxLength(300)]
    public string Description { get; set; } = "";

    [Range(0.0001, 999999999, ErrorMessage = "Quantity must be greater than 0.")]
    public decimal Quantity { get; set; } = 1;

    [MaxLength(20)] public string? Unit { get; set; } = "Unit";

    [Range(0, 999999999999, ErrorMessage = "Rate cannot be negative.")]
    public decimal Rate { get; set; }
}

public class QuotationFormModel
{
    public int Id { get; set; }

    [Range(1, int.MaxValue, ErrorMessage = "Please select a lead.")]
    public int LeadId { get; set; }

    public int? DealId { get; set; }

    public string? LeadName { get; set; }
    public string? LeadPhone { get; set; }
    public string? LeadEmail { get; set; }

    [Required] public DateTime QuotationDate { get; set; } = DateTime.UtcNow.Date;
    public DateTime? ValidUntil { get; set; }

    [MaxLength(200)] public string? ProjectName { get; set; }
    [MaxLength(50)]  public string? UnitNumber { get; set; }
    [MaxLength(30)]  public string? PropertyType { get; set; }
    [MaxLength(20)]  public string? BHK { get; set; }
    [Range(0, 999999999)] public decimal? AreaSqft { get; set; }
    [MaxLength(300)] public string? Location { get; set; }

    [Range(0, 100, ErrorMessage = "GST % must be between 0 and 100.")]
    public decimal TaxPercent { get; set; } = 5m;

    [Range(0, 999999999999, ErrorMessage = "Discount cannot be negative.")]
    public decimal Discount { get; set; }

    [MaxLength(1000)] public string? Notes { get; set; }
    [MaxLength(2000)] public string? PaymentPlan { get; set; }
    [MaxLength(2000)] public string? TermsAndConditions { get; set; }

    public List<QuotationItemInput> Items { get; set; } = new();
}

public class QuotationListViewModel
{
    public List<Quotation> Quotations { get; set; } = new();
    public int TotalCount { get; set; }
    public int FilteredCount { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 10;
    public string? SearchTerm { get; set; }
    public string ActiveStatus { get; set; } = "All";
    public string ActiveApprovalStatus { get; set; } = "All";
    public string SortBy { get; set; } = "CreatedAt";
    public string SortOrder { get; set; } = "desc";

    public decimal TotalQuotedValue { get; set; }
    public decimal AcceptedValue { get; set; }
    public int PendingApprovals { get; set; }
    public int PendingAdminApprovals {get; set;}

    public int TotalPages => Math.Max(1, (int)Math.Ceiling(FilteredCount / (double)Math.Max(1, PageSize)));
}

// ── Report ───────────────────────────────────────────────
public class QuotationReportViewModel
{
    public DateTime FromDate { get; set; } = DateTime.UtcNow.Date.AddDays(-30);
    public DateTime ToDate { get; set; } = DateTime.UtcNow.Date;

    public int TotalCount { get; set; }
    public decimal TotalValue { get; set; }
    public decimal ApprovedValue { get; set; }
    public decimal AcceptedValue { get; set; }
    public decimal AvgValue { get; set; }
    public decimal ConversionRate { get; set; }

    public List<StatusCount> ByStatus { get; set; } = new();
    public List<StatusCount> ByApproval { get; set; } = new();
    public List<MonthlyRow> Monthly { get; set; } = new();
    public List<Quotation> Recent { get; set; } = new();
}

public class StatusCount
{
    public string Label { get; set; } = "";
    public int Count { get; set; }
    public decimal Value { get; set; }
    public double Percent { get; set; }
}

public class MonthlyRow
{
    public int Year { get; set; }
    public int Month { get; set; }
    public int Count { get; set; }
    public decimal Value { get; set; }
    public string Label => new DateTime(Year, Month, 1).ToString("MMM yyyy");
}