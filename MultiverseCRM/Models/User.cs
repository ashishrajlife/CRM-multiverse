using System.ComponentModel.DataAnnotations;

namespace MultiverseCRM.Models;

public class User : ITenantEntity
{
    public int Id { get; set; }

    public int TenantId { get; set; }
    public Tenant Tenant { get; set; } = null!;

    [Required, MaxLength(100)]
    public string Username { get; set; } = "";

    [Required, MaxLength(256)]
    public string Email { get; set; } = "";

    [Required]
    public string PasswordHash { get; set; } = "";  // BCrypt hash

    [Required, MaxLength(200)]
    public string FullName { get; set; } = "";

    public int RoleId { get; set; }
    public Role Role { get; set; } = null!;
    public bool IsActive { get; set; } = true;
    public bool IsSuperAdmin { get; set; } = false;
    public DateTime? LastLoginAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}