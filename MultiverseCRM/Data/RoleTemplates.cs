namespace MultiverseCRM.Data;

public static class RoleTemplates
{
    public static readonly Dictionary<string, (string Description, string DataScope, string[] Permissions)> Templates = new()
    {
        ["Admin"] = (
            "Full access to everything",
            "All",
            new[] {
                "leads.view", "leads.manage", "leads.approve",
                "followups.view", "followups.manage",
                "deals.view", "deals.manage", "deals.approve",
                "projects.view", "projects.manage",
                "properties.view", "properties.manage",
                "quotations.view", "quotations.manage", "quotations.approve",
                "invoices.view", "invoices.manage", "invoices.approve",
                "payments.view", "payments.manage", "payments.approve",
                "ads.view", "ads.manage",
                "marketing.view", "marketing.manage",
                "integrations.view", "integrations.manage",
                "attendance.view", "attendance.manage", "attendance.approve",
                "sitevisits.view", "sitevisits.manage",
                "contactbook.view", "contactbook.manage",
                "users.view", "users.manage",
                "roles.view", "roles.manage",
                "settings.manage",
                "reports.view"
            }
        ),
        ["Manager"] = (
            "Team management + approvals",
            "Team",
            new[] {
                "leads.view", "leads.manage", "leads.approve",
                "followups.view", "followups.manage",
                "deals.view", "deals.manage", "deals.approve",
                "projects.view", "projects.manage",
                "properties.view", "properties.manage",
                "quotations.view", "quotations.manage", "quotations.approve",
                "invoices.view", "invoices.manage", "invoices.approve",
                "payments.view", "payments.manage", "payments.approve",
                "ads.view", "ads.manage",
                "marketing.view", "marketing.manage",
                "attendance.view", "attendance.manage", "attendance.approve",
                "sitevisits.view", "sitevisits.manage",
                "contactbook.view", "contactbook.manage",
                "users.view",
                "reports.view"
            }
        ),
        ["Telecaller"] = (
            "Calls and follow-ups only",
            "Own",
            new[] {
                "leads.view", "leads.manage",
                "followups.view", "followups.manage",
                "contactbook.view"
            }
        ),
        ["Sales Executive"] = (
            "Leads and deals",
            "Own",
            new[] {
                "leads.view", "leads.manage",
                "followups.view", "followups.manage",
                "deals.view", "deals.manage",
                "properties.view", "properties.manage",
                "quotations.view", "quotations.manage",
                "invoices.view", "invoices.manage",
                "payments.view", "payments.manage",
                "ads.view",
                "sitevisits.view", "sitevisits.manage",
                "contactbook.view"
            }
        ),
        ["Receptionist"] = (
            "Walk-in leads and basic info",
            "Own",
            new[] {
                "leads.view", "leads.manage",
                "followups.view", "followups.manage",
                "contactbook.view"
            }
        ),
    };

    public static readonly string[] DefaultSelected = new[] { "Admin" };

    public static string GetDataScope(string? roleName)
    {
        if (string.IsNullOrWhiteSpace(roleName)) return "Own";
        return Templates.TryGetValue(roleName.Trim(), out var tpl) ? tpl.DataScope : "Own";
    }

    public static void ValidateAgainstRegistry()
    {
        var valid = PermissionRegistry.All.Select(p => p.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var (name, tpl) in Templates)
        {
            var bad = tpl.Permissions.Where(k => !valid.Contains(k)).ToArray();
            if (bad.Length > 0)
                throw new InvalidOperationException(
                    $"RoleTemplate '{name}' has unknown permissions: {string.Join(", ", bad)}");
        }
    }
}