using Microsoft.EntityFrameworkCore;
using MultiverseCRM.Models;

namespace MultiverseCRM.Data;

public static class LookupSeeder
{
    public static void Seed(AppDbContext db, int tenantId)
    {
        if (tenantId <= 0)
            throw new ArgumentException("A valid TenantId is required.");

        int n = 0;

        var defaults = new List<LookupOption>();

        void Add(
            string cat,
            string value,
            string? color = null,
            string? label = null,
            string? meta = null,
            bool def = false)
        {
            defaults.Add(new LookupOption
            {
                TenantId = tenantId,
                Category = cat,
                Value = value,
                Color = color,
                Label = label,
                Meta = meta,
                IsDefault = def,
                IsActive = true,
                SortOrder = ++n
            });
        }

        // ═══ STATUS — 100% distinct hues ═══
        Add("Status", "Fresh Lead",        "#4f46e5", def: true); // Indigo 243°
        Add("Status", "Contacted",         "#0284c7");             // Sky 199°
        Add("Status", "Qualified Lead",    "#7c3aed");             // Violet 262°
        Add("Status", "Visit Booked",      "#d97706");             // Amber 32°
        Add("Status", "Visit Completed",   "#0d9488");             // Teal 173°
        Add("Status", "Under Negotiation", "#e11d48");             // Rose 347°
        Add("Status", "Closed",            "#059669");             // Emerald 160°
        Add("Status", "Converted",         "#65a30d");             // Lime 84°
        Add("Status", "Follow-up",   "#0891b2");
        Add("Status", "Interested",  "#c026d3");
        Add("Status", "Negotiation", "#ea580c");

        // ═══ PRIORITY ═══
        Add("Priority", "Hot",    "#dc2626");             // Red
        Add("Priority", "Warm",   "#d97706", def: true);  // Amber
        Add("Priority", "Cold",   "#0284c7");             // Sky

        foreach (var b in new[] { "1 BHK", "2 BHK", "3 BHK", "4 BHK", "5+ BHK" })
            Add("BHK", b);

        foreach (var f in new[] { "Unfurnished", "Semi-Furnished", "Fully Furnished" })
            Add("Furnished", f);

        foreach (var l in new[] { "Buy", "Rent", "Lease", "Invest" })
            Add("LookingFor", l);

        foreach (var c in new[] { "Individual", "Corporate", "NRI", "Builder" })
            Add("CustomerType", c);

        Add("CustomerCategory", "A", label: "A (High Value)");
        Add("CustomerCategory", "B", label: "B (Medium Value)");
        Add("CustomerCategory", "C", label: "C (Low Value)");

        Add("AreaUnit", "Sqft", meta: "1", def: true);
        Add("AreaUnit", "SqM", label: "Square Meter", meta: "10.7639");
        Add("AreaUnit", "Bigha");
        Add("AreaUnit", "Angul");
        Add("AreaUnit", "Acre", meta: "43560");
        Add("AreaUnit", "Guntha", meta: "1089");

        foreach (var s in new[]
        {
            "Facebook", "Instagram", "Google Ads", "99acres",
            "MagicBricks", "Housing.com", "Walk-in", "Referral",
            "Website", "Channel Partner"
        })
            Add("Source", s);

        foreach (var s in new[]
        {
            "Meta (Facebook)", "Google", "Portal", "Offline", "Referral"
        })
            Add("PrimarySource", s);

        // Read existing values for this tenant only.
        var existing = db.LookupOptions
            .IgnoreQueryFilters()
            .Where(x => x.TenantId == tenantId)
            .Select(x => new { x.Category, x.Value })
            .ToHashSet();

        var missing = defaults
            .Where(x => !existing.Any(e =>
                e.Category == x.Category &&
                e.Value == x.Value))
            .ToList();

        if (missing.Count > 0)
        {
            db.LookupOptions.AddRange(missing);
            db.SaveChanges();
        }

        // ═══ Existing rows ka color bhi sync karo ═══
        var existingRows = db.LookupOptions
            .IgnoreQueryFilters()
            .Where(x => x.TenantId == tenantId &&
                        (x.Category == "Status" || x.Category == "Priority"))
            .ToList();

        foreach (var row in existingRows)
        {
            var match = defaults.FirstOrDefault(d =>
                d.Category == row.Category && d.Value == row.Value && d.Color != null);
            if (match != null && !string.IsNullOrWhiteSpace(match.Color))
                row.Color = match.Color;
        }
        db.SaveChanges();
    }
}