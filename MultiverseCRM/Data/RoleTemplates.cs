namespace MultiverseCRM.Data;

public static class RoleTemplates
{
    public static readonly Dictionary<string, (string Description, string[] Permissions)> Templates = new()
    {
        ["Admin"] = (
            "Full access to everything",
            new[] {
                "leads.view", "leads.create", "leads.delete",
                "deals.view", "deals.manage",
                "projects.view", "projects.manage",
                "users.manage", "settings.manage"
            }
        ),
        ["Manager"] = (
            "Team management + reports",
            new[] {
                "leads.view", "leads.create", "leads.delete",
                "deals.view", "deals.manage",
                "projects.view", "projects.manage"
            }
        ),
        ["Telecaller"] = (
            "Calls and follow-ups only",
            new[] { "leads.view", "leads.create" }
        ),
        ["Sales Executive"] = (
            "Leads and deals",
            new[] {
                "leads.view", "leads.create",
                "deals.view", "deals.manage"
            }
        ),
        ["Receptionist"] = (
            "Walk-in leads and basic info",
            new[] { "leads.view", "leads.create" }
        ),
    };

    /// <summary>Roles jo har tenant ke liye default select hote hain</summary>
    public static readonly string[] DefaultSelected = new[] { "Admin" };
}