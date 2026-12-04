using System.ComponentModel.DataAnnotations;
namespace MultiverseCRM.Models;

public class Tenant
{
    public int Id { get; set; }

    [Required, MaxLength(100)]
    public string Name { get; set; } = "";

    [Required, MaxLength(100)]
    public string Subdomain { get; set; } = "";

    [MaxLength(50)]
    public string Plan { get; set; } = "Starter";

    public bool IsActive { get; set; } = true;
    public DateTime? TrialEndsAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [MaxLength(200)]
    public string? ContactEmail { get; set; }
}