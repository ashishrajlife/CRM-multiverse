using System.ComponentModel.DataAnnotations;

namespace MultiverseCRM.Models;

public class Plan
{
    public int Id { get; set; }

    [Required, MaxLength(50)]
    public string Name { get; set; } = "";   // Trial, Standard, Pro, Premium

    [MaxLength(200)]
    public string? Description { get; set; }

    public decimal Price { get; set; }        // 0, 999, 2999, 9999

    public int MaxUsers { get; set; }         // 2, 5, 20, 100
    public int MaxLeads { get; set; }         // 50, 500, 5000, 999999 (unlimited)

    /// <summary>JSON — features list, e.g. ["reports","bulk_import","api_access"]</summary>
    [MaxLength(2000)]
    public string? FeaturesJson { get; set; }

    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}