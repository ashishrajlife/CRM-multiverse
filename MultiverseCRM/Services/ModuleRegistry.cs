namespace MultiverseCRM.Services;

/// <summary>
/// One row per sidebar module. This is the ONLY place where module rules live.
/// Three gates, always in this order:
///   1) Feature    -> does the tenant's PLAN include it?   (null = every plan)
///   2) Permission -> does the user's ROLE have the key?    (null = no permission needed)
///   3) MaxLevel   -> hierarchy: 1 = Admin ... 4 = Receptionist/Telecaller.
///                    (bypassed when Permission is explicitly configured)
/// </summary>
public sealed record ModuleDef(
    string Key,
    string Controller,
    string Label,
    string Icon,
    string? Feature,
    string? Permission,
    int MaxLevel,
    string Group,               // "Core" | "Financial" | "Addon"
    string Action = "Index");

public static class ModuleRegistry
{
    public static readonly IReadOnlyList<ModuleDef> All = new List<ModuleDef>
    {
        // ── Core ───────────────────────────────────────────────
        new("Dashboard",  "Dashboard",  "Dashboard",  "bi-grid-1x2",     null, "leads.view",      4, "Core"),
        new("Leads",      "Leads",      "Leads",      "bi-funnel",       null, "leads.view",      4, "Core"),
        new("FollowUps",  "FollowUps",  "Follow-ups", "bi-alarm",        null, "followups.view",  4, "Core"),
        new("Deals",      "Deals",      "Deals",      "bi-briefcase",    null, "deals.view",      3, "Core"),
        new("Projects",   "Projects",   "Projects",   "bi-folder2-open", null, "projects.view",   3, "Core"),
        new("Properties", "Properties", "Properties", "bi-house",        null, "properties.view", 3, "Core"),

        // ── Financial (plan feature: Financial) ────────────────
        new("Quotations", "Quotations", "Quotations", "bi-file-earmark-text", "Financial", "quotations.view", 3, "Financial"),
        new("Invoices",   "Invoices",   "Invoices",   "bi-receipt",           "Financial", "invoices.view",   3, "Financial"),
        new("Payments",   "Payments",   "Payments",   "bi-cash-coin",         "Financial", "payments.view",   2, "Financial"),

        // ── Plan add-ons ───────────────────────────────────────
        new("Integrations", "Integrations", "Integrations",    "bi-plug",              "Integrations", "integrations.view", 2, "Addon"),
        new("Marketing",    "Marketing",    "Marketing",       "bi-megaphone",         "Marketing",    "marketing.view",    2, "Addon"),
        new("Ads",          "Ads",          "Ads & Analytics", "bi-graph-up-arrow",    "Ads",          "ads.view",          2, "Addon"),
        new("Attendance",   "Attendance",   "HR/Attendance",   "bi-calendar-check",    "Attendance",   "attendance.view",   2, "Addon"),
        new("SiteVisits",   "SiteVisit",    "Site Visits",     "bi-geo-alt",           "SiteVisits",   "sitevisits.view",   3, "Addon"),
        new("CallBook",     "ContactBook",  "Contact Book",    "bi-telephone-inbound", "CallBook",     "contactbook.view",  4, "Addon"),

        // ── Settings ───────────────────────────────────────────
        new("Settings", "Users", "Settings", "bi-gear", null, "users.view", 1, "Settings"),
    };
    private static readonly Dictionary<string, ModuleDef> ByKey =
        All.ToDictionary(m => m.Key, StringComparer.OrdinalIgnoreCase);

    public static ModuleDef? Find(string key) =>
        ByKey.TryGetValue(key, out var m) ? m : null;
}