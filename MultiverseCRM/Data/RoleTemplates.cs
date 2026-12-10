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
                "quotations.view", "quotations.manage", "quotations.approve",
                "financial.view", "financial.manage", "financial.approve",
                "ads.view", "ads.manage",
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
                "quotations.view", "quotations.manage", "quotations.approve",
                "financial.view", "financial.manage", "financial.approve",
                "ads.view", "ads.manage",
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
                "deals.view", "deals.manage",
                "quotations.view", "quotations.manage",
                "financial.view", "financial.manage",
                "ads.view"
                // approve aur ads.manage nahi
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

    public static int GetLevel(string? roleName)
    {
        if (string.IsNullOrWhiteSpace(roleName)) return 3;
        return Templates.TryGetValue(roleName.Trim(), out var tpl) ? tpl.Level : 3;
    }
}