using System.ComponentModel.DataAnnotations;

namespace MultiverseCRM.Models;

public class Permission
{
    public int Id { get; set; }

    [Required, MaxLength(100)]
    public string Key { get; set; } = "";  // "leads.create", "deals.delete"

    [MaxLength(200)]
    public string? Description { get; set; }

    public ICollection<RolePermission> Roles { get; set; } = new List<RolePermission>();
}