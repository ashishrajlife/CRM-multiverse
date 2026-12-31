namespace MultiverseCRM.Data;

public static class RoleTemplates
{
    public static readonly Dictionary<string, (string Description, string DataScope, string[] Permissions)> Templates = new()
    {
        ["Admin"] = (
    "Full access to everything",
    "All",
    new[] {
        "leads.view", "leads.manage",
        "followups.view", "followups.manage",
        "deals.view", "deals.manage",
        "projects.view", "projects.manage",
        "properties.view", "properties.manage",
        "quotations.view", "quotations.manage",
        "invoices.view", "invoices.manage",
        "payments.view", "payments.manage",
        "ads.view", "ads.manage",
        "marketing.view", "marketing.manage",
        "integrations.view", "integrations.manage",
        "attendance.view", "attendance.manage",
        "sitevisits.view", "sitevisits.manage",
        "contactbook.view", "contactbook.manage",
        "users.manage", "settings.manage", "reports.view"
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
        ["Manager"] = (
            "Team management + reports",
            "Team",
            new[] {
                "leads.view", "leads.manage",
                "followups.view", "followups.manage",
                "deals.view", "deals.manage",
                "projects.view", "projects.manage",
                "properties.view", "properties.manage",
                "quotations.view", "quotations.manage",
                "invoices.view", "invoices.manage",
                "payments.view", "payments.manage",
                "ads.view", "ads.manage",
                "marketing.view", "marketing.manage",
                "sitevisits.view", "sitevisits.manage",
                "contactbook.view", "contactbook.manage",
                "reports.view"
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