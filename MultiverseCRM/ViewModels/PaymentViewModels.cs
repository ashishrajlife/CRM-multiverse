namespace MultiverseCRM.ViewModels;

public class PaymentListViewModel
{
    public List<PaymentRowVm> Payments { get; set; } = new();
    public List<InvoiceDropdownVm> Invoices { get; set; } = new();

    public int TotalCount { get; set; }
    public int FilteredCount { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 10;
    public int TotalPages => Math.Max(1, (int)Math.Ceiling(FilteredCount / (double)PageSize));

    public string? SearchTerm { get; set; }
    public string ActiveMode { get; set; } = "All";

    public decimal TotalReceived { get; set; }
    public decimal ThisMonthReceived { get; set; }
    public int ReceiptCount { get; set; }
    public decimal TotalInvoiceBalanceDue { get; set; }
}

public class PaymentRowVm
{
    public int Id { get; set; }
    public string ReceiptNumber { get; set; } = "";
    public int InvoiceId { get; set; }
    public string InvoiceNumber { get; set; } = "";
    public string CustomerName { get; set; } = "-";
    public string? CustomerPhone { get; set; }
    public string? ProjectName { get; set; }
    public DateTime PaymentDate { get; set; }
    public decimal Amount { get; set; }
    public string PaymentMode { get; set; } = "UPI";
    public string? ReferenceNumber { get; set; }
    public string? BankName { get; set; }
    public string? Notes { get; set; }
    public string? ReceivedByDisplayName { get; set; }
    public decimal InvoiceGrandTotal { get; set; }
    public decimal InvoiceBalanceDue { get; set; }
}

public class InvoiceDropdownVm
{
    public int Id { get; set; }
    public string Label { get; set; } = "";
    public decimal GrandTotal { get; set; }
    public decimal AmountPaid { get; set; }
    public decimal BalanceDue { get; set; }
    public string CustomerName { get; set; } = "";
    public string? CustomerPhone { get; set; }
}

public class PaymentSaveRequest
{
    public int Id { get; set; }
    public int InvoiceId { get; set; }
    public DateTime PaymentDate { get; set; } = DateTime.UtcNow.Date;
    public decimal Amount { get; set; }
    public string PaymentMode { get; set; } = "UPI";
    public string? ReferenceNumber { get; set; }
    public string? BankName { get; set; }
    public string? Notes { get; set; }
}