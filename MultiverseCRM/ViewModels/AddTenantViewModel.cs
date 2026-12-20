using System.ComponentModel.DataAnnotations;

namespace MultiverseCRM.ViewModels;

public class AddTenantViewModel
{
    [Required, MaxLength(100)]
    public string CompanyName { get; set; } = "";

    [Required, MaxLength(100)]
    [RegularExpression("^[a-z0-9-]+$", ErrorMessage = "Only lowercase letters, numbers, and hyphens.")]
    public string Subdomain { get; set; } = "";

    [Required]
    public int PlanId { get; set; }

    public int TrialDays { get; set; } = 14;

    [Required, MaxLength(100)]
    public string AdminUsername { get; set; } = "";

    [Required, EmailAddress, MaxLength(256)]
    public string AdminEmail { get; set; } = "";

    [Required, MinLength(6)]
    public string AdminPassword { get; set; } = "";

    [Required, MaxLength(200)]
    public string AdminFullName { get; set; } = "";

    public List<PlanOption> AvailablePlans { get; set; } = new();
}

public class PlanOption
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public decimal Price { get; set; }
    public int MaxUsers { get; set; }
    public int MaxLeads { get; set; }
}