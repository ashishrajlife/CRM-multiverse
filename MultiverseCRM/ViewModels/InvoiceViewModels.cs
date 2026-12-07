using System.ComponentModel.DataAnnotations;
using MultiverseCRM.Models;

namespace MultiverseCRM.ViewModels;

public class InvoiceListViewModel
{
    public List<Invoice> Invoices { get; set; } = new();
    public int TotalCount { get; set; }
    public int FilteredCount { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 10;

    public string? SearchTerm { get; set; }
    public string ActiveStatus { get; set; } = "All";
    public string ActiveApprovalStatus { get; set; } = "All";
    public string SortBy { get; set; } = "CreatedAt";
    public string SortOrder { get; set; } = "desc";

    public decimal TotalInvoiced { get; set; }
    public decimal TotalPaid { get; set; }
    public decimal TotalOutstanding { get; set; }
    public int PendingApprovals { get; set; }
    public int OverdueCount { get; set; }
}

public class InvoiceFormModel
{
    public int Id { get; set; }
    public int DealId { get; set; }
    public int? QuotationId { get; set; }

    [MaxLength(50)] public string? InvoiceNumber { get; set; }
    public DateTime InvoiceDate { get; set; } = DateTime.UtcNow;
    public DateTime? DueDate { get; set; }

    [Range(0, 100)] public decimal TaxPercent { get; set; } = 5m;
    [Range(0, double.MaxValue)] public decimal Discount { get; set; }

    [MaxLength(1000)] public string? Notes { get; set; }
    [MaxLength(2000)] public string? TermsAndConditions { get; set; }

    public List<InvoiceItemInput> Items { get; set; } = new();
}

public class InvoiceItemInput
{
    [MaxLength(300)] public string Description { get; set; } = "";
    public decimal Quantity { get; set; } = 1;
    [MaxLength(20)] public string Unit { get; set; } = "Unit";
    public decimal Rate { get; set; }
}