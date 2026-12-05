using System.ComponentModel.DataAnnotations;

namespace MultiverseCRM.ViewModels;

public class EditTenantViewModel
{
    public int Id { get; set; }

    [Required, MaxLength(100)]
    public string CompanyName { get; set; } = "";

    [Required, MaxLength(100)]
    [RegularExpression("^[a-z0-9-]+$", ErrorMessage = "Use lowercase letters, numbers, and hyphens only.")]
    public string Subdomain { get; set; } = "";

    [EmailAddress, MaxLength(200)]
    public string? ContactEmail { get; set; }

    [Required]
    public int PlanId { get; set; }

    public DateTime? TrialEndsAt { get; set; }
    public bool IsActive { get; set; }

    [Required, MaxLength(200)]
    public string AdminFullName { get; set; } = "";

    [Required, MaxLength(100)]
    public string AdminUsername { get; set; } = "";

    [Required, EmailAddress, MaxLength(256)]
    public string AdminEmail { get; set; } = "";

    public List<string> SelectedRoles { get; set; } = new() { "Admin" };
    public List<RoleTemplateOption> AvailableRoles { get; set; } = new();
    public List<PlanOption> AvailablePlans { get; set; } = new();
}
