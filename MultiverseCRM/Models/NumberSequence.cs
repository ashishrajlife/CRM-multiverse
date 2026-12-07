using System.ComponentModel.DataAnnotations;

namespace MultiverseCRM.Models;

public class NumberSequence : ITenantEntity
{
    public int Id { get; set; }
    public int TenantId { get; set; }

    /// <summary>e.g. "Quotation", "Invoice", "Receipt"</summary>
    [MaxLength(50)] public string SequenceType { get; set; } = "";
    public int Year { get; set; }
    public int LastNumber { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}