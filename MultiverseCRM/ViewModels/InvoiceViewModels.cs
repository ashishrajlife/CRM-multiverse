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
    public int? DealId { get; set; }
    public string DealLabel { get; set; } = "";

    // Company
    public string? CompanyName { get; set; }
    public string? CompanyLogoPath { get; set; }
    public string? CompanyAddress { get; set; }
    public string? CompanyGSTIN { get; set; }
    public string? CompanyPAN { get; set; }
    public string? CompanyEmail { get; set; }
    public string? CompanyPhone { get; set; }

    // Customer
    public string CustomerName { get; set; } = "-";
    public string? CustomerPhone { get; set; }
    public string? CustomerEmail { get; set; }
    public string? CustomerBillingAddress { get; set; }
    public string? CustomerGSTIN { get; set; }

    // Property
    public string? ProjectName { get; set; }
    public string? UnitNumber { get; set; }
    public string? PropertyType { get; set; }
    public string? BHK { get; set; }
    public decimal? AreaSqft { get; set; }
    public string? Location { get; set; }
    public string? DealReference { get; set; }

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
    public string? IncludedFieldsJson { get; set; }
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
    public int? DealId { get; set; }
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

    // Company
    public string? CompanyName { get; set; }
    public string? CompanyLogoPath { get; set; }
    public string? CompanyAddress { get; set; }
    public string? CompanyGSTIN { get; set; }
    public string? CompanyPAN { get; set; }
    public string? CompanyEmail { get; set; }
    public string? CompanyPhone { get; set; }

    // Customer
    public string? CustomerName { get; set; }
    public string? CustomerPhone { get; set; }
    public string? CustomerEmail { get; set; }
    public string? CustomerBillingAddress { get; set; }
    public string? CustomerGSTIN { get; set; }

    // Property
    public string? ProjectName { get; set; }
    public string? UnitNumber { get; set; }
    public string? PropertyType { get; set; }
    public string? BHK { get; set; }
    public decimal? AreaSqft { get; set; }
    public string? Location { get; set; }
    public string? DealReference { get; set; }
}

public class InvoicePdfOptions
{
    // Company
    public bool ShowCompanyLogo { get; set; } = true;
    public bool ShowCompanyName { get; set; } = true;
    public bool ShowCompanyGSTIN { get; set; } = true;
    public bool ShowCompanyPAN { get; set; } = true;
    public bool ShowCompanyAddress { get; set; } = true;
    public bool ShowCompanyEmail { get; set; } = true;
    public bool ShowCompanyPhone { get; set; } = true;

    // Customer
    public bool ShowCustomerName { get; set; } = true;
    public bool ShowCustomerPhone { get; set; } = true;
    public bool ShowCustomerEmail { get; set; } = true;
    public bool ShowCustomerGSTIN { get; set; } = true;
    public bool ShowCustomerBillingAddress { get; set; } = true;

    // Property
    public bool ShowProjectName { get; set; } = true;
    public bool ShowUnitNumber { get; set; } = true;
    public bool ShowPropertyType { get; set; } = true;
    public bool ShowBHK { get; set; } = true;
    public bool ShowAreaSqft { get; set; } = true;
    public bool ShowLocation { get; set; } = true;
    public bool ShowDealReference { get; set; } = true;

    // Invoice
    public bool ShowInvoiceNumber { get; set; } = true;
    public bool ShowInvoiceDate { get; set; } = true;
    public bool ShowDueDate { get; set; } = true;

    // Items
    public bool ShowItemsTable { get; set; } = true;
    public bool ShowDescription { get; set; } = true;
    public bool ShowQuantity { get; set; } = true;
    public bool ShowUnitCol { get; set; } = true;
    public bool ShowRate { get; set; } = true;
    public bool ShowAmount { get; set; } = true;

    // Totals
    public bool ShowSubTotal { get; set; } = true;
    public bool ShowDiscount { get; set; } = true;
    public bool ShowTax { get; set; } = true;
    public bool ShowGrandTotal { get; set; } = true;
    public bool ShowAmountPaid { get; set; } = true;
    public bool ShowBalanceDue { get; set; } = true;

    // Additional information
    public bool ShowAmountInWords { get; set; } = true;
    public bool ShowPaymentStatus { get; set; } = true;
    public bool ShowApprovalStatus { get; set; } = true;
    public bool ShowNotes { get; set; } = true;
    public bool ShowTerms { get; set; } = true;
    public bool ShowSignature { get; set; } = true;
    public bool ShowThankYou { get; set; } = true;

    public static InvoicePdfOptions FromFields(IEnumerable<string>? fields)
    {
        // Old invoices without saved field configuration: all ON.
        if (fields == null)
            return new InvoicePdfOptions();

        var set = fields.ToHashSet(StringComparer.OrdinalIgnoreCase);

        // Support old saved group-level configurations.
        bool oldCompany = set.Contains("CompanyDetails") &&
            !set.Any(x => new[] { "CompanyName", "CompanyGSTIN", "CompanyPAN",
                "CompanyAddress", "CompanyEmail", "CompanyPhone", "CompanyLogo" }
                .Contains(x, StringComparer.OrdinalIgnoreCase));

        bool oldCustomer = set.Contains("CustomerDetails") &&
            !set.Any(x => new[] { "CustomerName", "CustomerPhone", "CustomerEmail",
                "CustomerGSTIN", "CustomerBillingAddress" }
                .Contains(x, StringComparer.OrdinalIgnoreCase));

        bool oldProperty = set.Contains("PropertyDetails") &&
            !set.Any(x => new[] { "ProjectName", "UnitNumber", "PropertyType",
                "BHK", "AreaSqft", "Location", "DealReference" }
                .Contains(x, StringComparer.OrdinalIgnoreCase));

        return new InvoicePdfOptions
        {
            ShowCompanyLogo = set.Contains("CompanyLogo") || oldCompany,
            ShowCompanyName = set.Contains("CompanyName") || oldCompany,
            ShowCompanyGSTIN = set.Contains("CompanyGSTIN") || oldCompany,
            ShowCompanyPAN = set.Contains("CompanyPAN") || oldCompany,
            ShowCompanyAddress = set.Contains("CompanyAddress") || oldCompany,
            ShowCompanyEmail = set.Contains("CompanyEmail") || oldCompany,
            ShowCompanyPhone = set.Contains("CompanyPhone") || oldCompany,

            ShowCustomerName = set.Contains("CustomerName") || oldCustomer,
            ShowCustomerPhone = set.Contains("CustomerPhone") || oldCustomer,
            ShowCustomerEmail = set.Contains("CustomerEmail") || oldCustomer,
            ShowCustomerGSTIN = set.Contains("CustomerGSTIN") || oldCustomer,
            ShowCustomerBillingAddress = set.Contains("CustomerBillingAddress") || oldCustomer,

            ShowProjectName = set.Contains("ProjectName") || oldProperty,
            ShowUnitNumber = set.Contains("UnitNumber") || oldProperty,
            ShowPropertyType = set.Contains("PropertyType") || oldProperty,
            ShowBHK = set.Contains("BHK") || oldProperty,
            ShowAreaSqft = set.Contains("AreaSqft") || oldProperty,
            ShowLocation = set.Contains("Location") || oldProperty,
            ShowDealReference = set.Contains("DealReference") || oldProperty,

            ShowInvoiceNumber = set.Contains("InvoiceNumber"),
            ShowInvoiceDate = set.Contains("InvoiceDate"),
            ShowDueDate = set.Contains("DueDate"),

            ShowItemsTable = set.Contains("ItemsTable"),
            ShowDescription = set.Contains("Description"),
            ShowQuantity = set.Contains("Quantity"),
            ShowUnitCol = set.Contains("UnitCol"),
            ShowRate = set.Contains("Rate"),
            ShowAmount = set.Contains("Amount"),

            ShowSubTotal = set.Contains("SubTotal"),
            ShowDiscount = set.Contains("Discount"),
            ShowTax = set.Contains("Tax"),
            ShowGrandTotal = set.Contains("GrandTotal"),
            ShowAmountPaid = set.Contains("AmountPaid"),
            ShowBalanceDue = set.Contains("BalanceDue"),

            ShowAmountInWords = set.Contains("AmountInWords"),
            ShowPaymentStatus = set.Contains("PaymentStatus"),
            ShowApprovalStatus = set.Contains("ApprovalStatus"),
            ShowNotes = set.Contains("Notes"),
            ShowTerms = set.Contains("Terms"),
            ShowSignature = set.Contains("Signature"),
            ShowThankYou = set.Contains("ThankYou")
        };
    }
}