using System.ComponentModel.DataAnnotations;

namespace MultiverseCRM.ViewModels;

public class RoleEditViewModel
{
    public int Id { get; set; }

    [Required, MaxLength(50)]
    public string Name { get; set; } = "";

    [MaxLength(200)]
    public string? Description { get; set; }

    public bool IsSystem { get; set; }

    public List<string> Permissions { get; set; } = new();

    public List<PermissionGroup> PermissionGroups { get; set; } = new();
}

public class PermissionOption
{
    public string Key { get; set; } = "";
    public string? Description { get; set; }
}

public class PermissionGroup
{
    public string Module { get; set; } = "";
    public string Label { get; set; } = "";
    public List<PermissionOption> Permissions { get; set; } = new();
}