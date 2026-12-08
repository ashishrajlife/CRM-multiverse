namespace MultiverseCRM.ViewModels;

public class FinancialDashboardViewModel
{
    // Quotations
    public int TotalQuotations { get; set; }
    public int AcceptedQuotations { get; set; }
    public int PendingQuotationApprovals { get; set; }
    public decimal TotalQuotedValue { get; set; }

    // Invoices
    public int TotalInvoices { get; set; }
    public int PaidInvoices { get; set; }
    public int OverdueInvoices { get; set; }
    public int PendingInvoiceApprovals { get; set; }
    public decimal TotalInvoiced { get; set; }
    public decimal TotalCollected { get; set; }
    public decimal TotalOutstanding { get; set; }

    // Monthly trend (last 6 months)
    public List<MonthlyPoint> MonthlyRevenue { get; set; } = new();

    // Recent
    public List<RecentDoc> RecentQuotations { get; set; } = new();
    public List<RecentDoc> RecentInvoices { get; set; } = new();
}

public record MonthlyPoint(string Label, decimal Invoiced, decimal Collected);

public record RecentDoc(int Id, string Number, string? DealName, decimal Amount, string Status, DateTime Date);