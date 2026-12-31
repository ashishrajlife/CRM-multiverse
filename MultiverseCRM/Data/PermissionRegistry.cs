using MultiverseCRM.Services;

namespace MultiverseCRM.Data;

public sealed record PermissionDef(string Key, string Description, string Module);

public static class PermissionRegistry
{
    public static readonly ModuleDef[] Modules = ModuleRegistry.All.ToArray();

    public static readonly PermissionDef[] All =
    {
        // ── Leads ────────────────────────────────────────
        new("leads.view",   "View leads",                        "Leads"),
        new("leads.manage", "Create/edit/delete/assign leads",   "Leads"),

        // ── FollowUps ────────────────────────────────────
        new("followups.view",   "View follow-ups",                "FollowUps"),
        new("followups.manage", "Create/edit/delete follow-ups",  "FollowUps"),

        // ── Deals ────────────────────────────────────────
        new("deals.view",   "View deals",                         "Deals"),
        new("deals.manage", "Create/edit/delete/approve deals",   "Deals"),

        // ── Projects ─────────────────────────────────────
        new("projects.view",   "View projects",                   "Projects"),
        new("projects.manage", "Create/edit/delete projects",     "Projects"),

        // ── Properties ───────────────────────────────────
        new("properties.view",   "View properties",               "Properties"),
        new("properties.manage", "Create/edit/delete properties", "Properties"),

        // ── Quotations ───────────────────────────────────
        new("quotations.view",   "View quotations",               "Quotations"),
        new("quotations.manage", "Create/edit/delete/approve quotations", "Quotations"),

        // ── Invoices ─────────────────────────────────────
        new("invoices.view",   "View invoices",                   "Invoices"),
        new("invoices.manage", "Create/edit/delete/approve invoices", "Invoices"),

        // ── Payments ─────────────────────────────────────
        new("payments.view",   "View payments",                   "Payments"),
        new("payments.manage", "Create/edit/delete payments",     "Payments"),

        // ── Ads ──────────────────────────────────────────
        new("ads.view",   "View ads",                             "Ads"),
        new("ads.manage", "Manage ads & spend",                   "Ads"),

        // ── Marketing ────────────────────────────────────
        new("marketing.view",   "View marketing",                 "Marketing"),
        new("marketing.manage", "Manage marketing",               "Marketing"),

        // ── Integrations ─────────────────────────────────
        new("integrations.view",   "View integrations",           "Integrations"),
        new("integrations.manage", "Manage integrations",         "Integrations"),

        // ── Attendance ───────────────────────────────────
        new("attendance.view",   "View attendance",               "Attendance"),
        new("attendance.manage", "Manage attendance",             "Attendance"),

        // ── SiteVisits ───────────────────────────────────
        new("sitevisits.view",   "View site visits",              "SiteVisits"),
        new("sitevisits.manage", "Manage site visits",            "SiteVisits"),

        // ── ContactBook ──────────────────────────────────
        new("contactbook.view",   "View contact book",            "CallBook"),
        new("contactbook.manage", "Manage contact book",          "CallBook"),

        // ── Admin ────────────────────────────────────────
        new("users.manage",    "Manage users & roles", "Admin"),
        new("settings.manage", "Manage settings",      "Admin"),
        new("reports.view",    "View reports",         "Admin"),
    };

    /// <summary>
    /// Backward-compat aliases: purane granular keys → naye keys.
    /// Controllers mein purane [RequirePermission("leads.create")] abhi bhi kaam karenge.
    /// </summary>
    public static readonly Dictionary<string, string[]> BackwardAliases =
        new(StringComparer.OrdinalIgnoreCase)
    {
        // Leads — create/delete/assign → manage
        ["leads.create"] = new[] { "leads.manage" },
        ["leads.delete"] = new[] { "leads.manage" },
        ["leads.assign"] = new[] { "leads.manage" },

        // Deals
        ["deals.approve"] = new[] { "deals.manage" },

        // Quotations
        ["quotations.approve"] = new[] { "quotations.manage" },

        // Invoices
        ["invoices.approve"] = new[] { "invoices.manage" },

        // Financial → Payments (legacy)
        ["financial.view"]    = new[] { "payments.view" },
        ["financial.manage"]  = new[] { "payments.manage" },
        ["financial.approve"] = new[] { "payments.manage" },

        // Legacy quotations.* → payments.* (agar abhi bhi use ho)
        ["quotations.view"]   = new[] { "payments.view" },
        ["quotations.manage"] = new[] { "payments.manage" },
    };

    /// <summary>
    /// Expand a permission key to all its alias-equivalents.
    /// Returns the key itself + all aliases (recursive — alias of alias bhi).
    /// </summary>
    public static IEnumerable<string> ExpandAliases(string key)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<string>();
        queue.Enqueue(key);

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (!seen.Add(current)) continue;
            yield return current;

            if (BackwardAliases.TryGetValue(current, out var aliases))
            {
                foreach (var alias in aliases)
                    queue.Enqueue(alias);
            }
        }
    }

    public static string[] KeysForModule(string module) =>
        All.Where(p => p.Module.Equals(module, StringComparison.OrdinalIgnoreCase))
           .Select(p => p.Key)
           .ToArray();

    public static ILookup<string, PermissionDef> GroupedByModule() =>
        All.ToLookup(p => p.Module, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Startup validation: har ModuleRegistry.Permission PermissionRegistry.All mein hona chahiye.
    /// </summary>
    public static void ValidateAgainstModules()
    {
        var permKeys = All.Select(p => p.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var missing = Modules
            .Where(m => !string.IsNullOrWhiteSpace(m.Permission))
            .Where(m => !permKeys.Contains(m.Permission!))
            .Select(m => $"{m.Key} → {m.Permission}")
            .ToArray();

        if (missing.Length > 0)
            throw new InvalidOperationException(
                $"ModuleRegistry declares permissions not in PermissionRegistry: {string.Join(", ", missing)}");
    }
}