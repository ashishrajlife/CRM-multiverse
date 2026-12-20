using System.ComponentModel.DataAnnotations;

namespace MultiverseCRM.ViewModels;

public class AddUserViewModel
{
    [Required, MaxLength(200)]
    public string FullName { get; set; } = "";

    [Required, MaxLength(100)]
    public string Username { get; set; } = "";

    [Required, EmailAddress, MaxLength(256)]
    public string Email { get; set; } = "";

    [Required, MinLength(6)]
    public string Password { get; set; } = "";

    [Required]
    public int RoleId { get; set; }

    public List<RoleOption> AvailableRoles { get; set; } = new();

    public List<string> ExtraPermissions { get; set; } = new();
    public List<PermissionGroup> PermissionGroups { get; set; } = new();
}

public class RoleOption
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
}