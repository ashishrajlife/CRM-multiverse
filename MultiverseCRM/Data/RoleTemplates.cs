namespace MultiverseCRM.Data;

public static class RoleTemplates
{
    public static readonly Dictionary<string, (string Description, int Level, string DataScope, string[] Permissions)> Templates = new()
    {
        ["Admin"] = (
            "Full access to everything",
            1,
            "All",
            new[] {
                "leads.view", "leads.create", "leads.delete", "leads.assign",
                "deals.view", "deals.manage", "deals.approve",
                "projects.view", "projects.manage",
                "users.manage", "settings.manage", "reports.view"
            }
        ),
        ["Manager"] = (
            "Team management + reports",
            2,
            "Team",
            new[] {
                "leads.view", "leads.create", "leads.delete", "leads.assign",
                "deals.view", "deals.manage", "deals.approve",
                "projects.view", "projects.manage",
                "reports.view"
            }
        ),
        ["Telecaller"] = (
            "Calls and follow-ups only",
            3,
            "Own",
            new[] { "leads.view", "leads.create" }
        ),
        ["Sales Executive"] = (
            "Leads and deals",
            3,
            "Own",
            new[] {
                "leads.view", "leads.create",
                "deals.view", "deals.manage"
            }
        ),
        ["Receptionist"] = (
            "Walk-in leads and basic info",
            3,
            "Own",
            new[] { "leads.view", "leads.create" }
        ),
    };

    public static readonly string[] DefaultSelected = new[] { "Admin" };
}