using System.ComponentModel.DataAnnotations;

namespace MultiverseCRM.Models;

public class Role
{
    public int Id { get; set; }
    public int TenantId { get; set; }
    public Tenant Tenant { get; set; } = null!;

    [Required, MaxLength(50)]
    public string Name { get; set; } = "Admin";   // Admin | Manager | Agent
    
    [MaxLength(200)]
    public string? Description { get; set; } 

    public bool IsSystem { get; set; }             // true = can't delete
    // Models/Role.cs mein ye 2 properties honi chahiye
    public int Level { get; set; } = 3;
    [MaxLength(20)]
    public string DataScope { get; set; } = "Own";
    public ICollection<RolePermission> Permissions { get; set; } = new List<RolePermission>();
}