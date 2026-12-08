using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MultiverseCRM.Models;

public class Payment : ITenantEntity
{
    public int Id { get; set; }
    public int TenantId { get; set; }

    public int InvoiceId { get; set; }
    public Invoice Invoice { get; set; } = null!;

    [MaxLength(50)] public string ReceiptNumber { get; set; } = "";
    public DateTime PaymentDate { get; set; } = DateTime.UtcNow;
    [Column(TypeName = "decimal(18,2)")] public decimal Amount { get; set; }

    [MaxLength(30)] public string PaymentMode { get; set; } = "Cash";
    // Cash, Cheque, NEFT, RTGS, UPI, Card, Other

    [MaxLength(100)] public string? ReferenceNumber { get; set; }
    [MaxLength(100)] public string? BankName { get; set; }
    [MaxLength(500)] public string? Notes { get; set; }

    [MaxLength(128)] public string? ReceivedByUserName { get; set; }
    [MaxLength(200)] public string? ReceivedByDisplayName { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}