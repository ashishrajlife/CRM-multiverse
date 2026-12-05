using System.ComponentModel.DataAnnotations;

namespace MultiverseCRM.ViewModels;

public class AddTenantViewModel
{
    // Company
    [Required, MaxLength(100)]
    public string CompanyName { get; set; } = "";

    [Required, MaxLength(100)]
    [RegularExpression("^[a-z0-9-]+$", ErrorMessage = "Only lowercase letters, numbers, and hyphens.")]
    public string Subdomain { get; set; } = "";

    [Required]
    public int PlanId { get; set; }

    public int TrialDays { get; set; } = 14;

    // Admin user
    [Required, MaxLength(100)]
    public string AdminUsername { get; set; } = "";

    [Required, EmailAddress, MaxLength(256)]
    public string AdminEmail { get; set; } = "";

    [Required, MinLength(6)]
    public string AdminPassword { get; set; } = "";

    [Required, MaxLength(200)]
    public string AdminFullName { get; set; } = "";

    // Roles to create
    public List<string> SelectedRoles { get; set; } = new() { "Admin" };

    // Super Admin role configuration
    public List<RoleTemplateOption> AvailableRoles { get; set; } = new();

    // For dropdown
    public List<PlanOption> AvailablePlans { get; set; } = new();
}

public class RoleTemplateOption
{
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
}

public class PlanOption
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public decimal Price { get; set; }
    public int MaxUsers { get; set; }
    public int MaxLeads { get; set; }
}