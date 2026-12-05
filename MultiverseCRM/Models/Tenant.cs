using System.ComponentModel.DataAnnotations;
namespace MultiverseCRM.Models;

public class Tenant
{
    public int Id { get; set; }

    [Required, MaxLength(100)]
    public string Name { get; set; } = "";

    [Required, MaxLength(100)]
    public string Subdomain { get; set; } = "";

    public int PlanId { get; set; }
    public Plan Plan { get; set; } = null!;

    public bool IsActive { get; set; } = true;
    public DateTime? TrialEndsAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? PlanStartedAt { get; set; }

    [MaxLength(200)]
    public string? ContactEmail { get; set; }
}