using MultiverseCRM.Models;

namespace MultiverseCRM.ViewModels;

public class InvoiceListViewModel
{
    public List<InvoiceRowVm> Invoices { get; set; } = new();
    public List<DealDropdownVm> Deals { get; set; } = new();

    public int TotalCount { get; set; }
    public int FilteredCount { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 10;
    public int TotalPages => Math.Max(1, (int)Math.Ceiling(FilteredCount / (double)PageSize));

    public string? SearchTerm { get; set; }
    public string ActiveStatus { get; set; } = "All";
    public string ActiveApprovalStatus { get; set; } = "All";

    public decimal TotalBilled { get; set; }
    public decimal TotalCollected { get; set; }
    public decimal TotalBalanceDue { get; set; }
    public int OverdueCount { get; set; }
}

public class InvoiceRowVm
{
    public int Id { get; set; }
    public string InvoiceNumber { get; set; } = "";
    public int DealId { get; set; }
    public string DealLabel { get; set; } = "";
    public string CustomerName { get; set; } = "-";
    public string? CustomerPhone { get; set; }
    public string? CustomerEmail { get; set; }
    public string? ProjectName { get; set; }
    public DateTime InvoiceDate { get; set; }
    public DateTime? DueDate { get; set; }
    public decimal SubTotal { get; set; }
    public decimal TaxPercent { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal Discount { get; set; }
    public decimal GrandTotal { get; set; }
    public decimal AmountPaid { get; set; }
    public decimal BalanceDue { get; set; }
    public string Status { get; set; } = "Draft";
    public string ApprovalStatus { get; set; } = "Pending";
    public int ItemCount { get; set; }
    public string? Notes { get; set; }
    public string? TermsAndConditions { get; set; }
    public List<InvoiceItemInput> Items { get; set; } = new();
}

public class DealDropdownVm
{
    public int Id { get; set; }
    public string Label { get; set; } = "";
}

public class InvoiceItemInput
{
    public bool IsIncluded { get; set; } = true;
    public string Description { get; set; } = "";
    public decimal Quantity { get; set; } = 1;
    public string Unit { get; set; } = "Unit";
    public decimal Rate { get; set; }
}

public class InvoiceSaveRequest
{
    public int Id { get; set; }
    public int DealId { get; set; }
    public int? QuotationId { get; set; }
    public DateTime InvoiceDate { get; set; } = DateTime.UtcNow.Date;
    public DateTime? DueDate { get; set; }
    public decimal TaxPercent { get; set; } = 5m;
    public decimal Discount { get; set; }
    public decimal AmountPaid { get; set; }
    public string Status { get; set; } = "Draft";
    public string? Notes { get; set; }
    public string? TermsAndConditions { get; set; }
    public List<string> IncludedFields { get; set; } = new();
    public List<InvoiceItemInput> Items { get; set; } = new();
}

public class InvoicePdfOptions
{
    public bool ShowCustomerName { get; set; } = true;
    public bool ShowCustomerPhone { get; set; } = true;
    public bool ShowCustomerEmail { get; set; } = true;
    public bool ShowDealReference { get; set; } = true;
    public bool ShowProject { get; set; } = true;
    public bool ShowUnit { get; set; } = true;
    public bool ShowBHK { get; set; } = true;
    public bool ShowArea { get; set; } = true;
    public bool ShowLocation { get; set; } = true;
    public bool ShowInvoiceDate { get; set; } = true;
    public bool ShowDueDate { get; set; } = true;
    public bool ShowStatus { get; set; } = true;
    public bool ShowDescription { get; set; } = true;
    public bool ShowQuantity { get; set; } = true;
    public bool ShowUnitCol { get; set; } = true;
    public bool ShowRate { get; set; } = true;
    public bool ShowSubTotal { get; set; } = true;
    public bool ShowDiscount { get; set; } = true;
    public bool ShowTax { get; set; } = true;
    public bool ShowAmountPaid { get; set; } = true;
    public bool ShowBalanceDue { get; set; } = true;
    public bool ShowNotes { get; set; } = true;
    public bool ShowTerms { get; set; } = true;

    public static InvoicePdfOptions FromFields(IEnumerable<string>? fields)
    {
        if (fields == null) return new InvoicePdfOptions();
        var set = fields.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return new InvoicePdfOptions
        {
            ShowCustomerName = set.Contains("CustomerName"),
            ShowCustomerPhone = set.Contains("CustomerPhone"),
            ShowCustomerEmail = set.Contains("CustomerEmail"),
            ShowDealReference = set.Contains("DealReference"),
            ShowProject = set.Contains("Project"),
            ShowUnit = set.Contains("Unit"),
            ShowBHK = set.Contains("BHK"),
            ShowArea = set.Contains("Area"),
            ShowLocation = set.Contains("Location"),
            ShowInvoiceDate = set.Contains("InvoiceDate"),
            ShowDueDate = set.Contains("DueDate"),
            ShowStatus = set.Contains("Status"),
            ShowDescription = set.Contains("Description"),
            ShowQuantity = set.Contains("Quantity"),
            ShowUnitCol = set.Contains("UnitCol"),
            ShowRate = set.Contains("Rate"),
            ShowSubTotal = set.Contains("SubTotal"),
            ShowDiscount = set.Contains("Discount"),
            ShowTax = set.Contains("Tax"),
            ShowAmountPaid = set.Contains("AmountPaid"),
            ShowBalanceDue = set.Contains("BalanceDue"),
            ShowNotes = set.Contains("Notes"),
            ShowTerms = set.Contains("Terms")
        };
    }
}