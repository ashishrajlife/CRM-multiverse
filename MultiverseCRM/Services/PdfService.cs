using System.Reflection;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using MultiverseCRM.Models;

namespace MultiverseCRM.Services;

public class PdfService : IPdfService
{
    private const string BrandColor = "#1e40af";
    private const string LightBg    = "#f1f5f9";
    private const string Slate      = "#475569";

    public byte[] GenerateQuotationPdf(Quotation q, Tenant tenant)
    {
        var doc = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(30);
                page.DefaultTextStyle(t => t.FontSize(9));   // Fonts.Family deprecated → skip

                page.Header().Element(Header(q, tenant));
                page.Content().Element(Content(q));
                page.Footer().Element(Footer(tenant));
            });
        });

        return doc.GeneratePdf();
    }

    // ── SAFE tenant field reader (reflection — Tenant me kuch bhi ho, break nahi hoga) ──
    private static string? T(Tenant? tenant, params string[] candidates)
    {
        if (tenant is null) return null;
        var type = tenant.GetType();
        foreach (var name in candidates)
        {
            var prop = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
            if (prop is null) continue;
            var val = prop.GetValue(tenant);
            if (val is null) continue;
            var str = val.ToString();
            if (!string.IsNullOrWhiteSpace(str)) return str.Trim();
        }
        return null;
    }

    private static string Pick(params string?[] vals) =>
        vals.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? "";

    // ── HEADER ──────────────────────────────────────────────
    private Action<IContainer> Header(Quotation q, Tenant tenant) => c =>
    {
        var name    = Pick(T(tenant, "Name", "CompanyName", "BusinessName", "Title", "LegalName"));
        var address = Pick(T(tenant, "Address", "CompanyAddress", "FullAddress", "BillingAddress", "OfficeAddress", "AddressLine1", "AddressLine"));
        var phone   = Pick(T(tenant, "Phone", "PhoneNumber", "ContactPhone", "Mobile", "ContactNumber", "PrimaryPhone"));
        var email   = Pick(T(tenant, "Email", "EmailAddress", "ContactEmail", "PrimaryEmail"));
        var gst     = Pick(T(tenant, "GstNumber", "GSTNumber", "Gstin", "GSTIN", "TaxNumber", "TaxId", "GstNo"));

        c.Column(col =>
        {
            col.Item().Row(row =>
            {
                row.RelativeItem().Column(left =>
                {
                    left.Item().Text(string.IsNullOrWhiteSpace(name) ? "Company" : name)
                        .FontSize(18).Bold().FontColor(BrandColor);

                    if (!string.IsNullOrWhiteSpace(address))
                        left.Item().Text(address).FontSize(8).FontColor(Slate);
                    if (!string.IsNullOrWhiteSpace(phone))
                        left.Item().Text($"Phone: {phone}").FontSize(8).FontColor(Slate);
                    if (!string.IsNullOrWhiteSpace(email))
                        left.Item().Text($"Email: {email}").FontSize(8).FontColor(Slate);
                    if (!string.IsNullOrWhiteSpace(gst))
                        left.Item().Text($"GSTIN: {gst}").FontSize(8).FontColor(Slate);
                });

                row.ConstantItem(150).Column(right =>
                {
                    right.Item().AlignRight().Text("QUOTATION").FontSize(20).Bold().FontColor(BrandColor);
                    right.Item().AlignRight().Text(q.QuotationNumber).FontSize(10).SemiBold();
                    right.Item().AlignRight().Text($"Date: {q.QuotationDate:dd MMM yyyy}").FontSize(8);
                    if (q.ValidUntil.HasValue)
                        right.Item().AlignRight().Text($"Valid Until: {q.ValidUntil:dd MMM yyyy}").FontSize(8);
                });
            });

            col.Item().PaddingTop(8).LineHorizontal(1.5f).LineColor(BrandColor);
        });
    };

    // ── CONTENT ─────────────────────────────────────────────
    private Action<IContainer> Content(Quotation q) => c =>
    {
        c.PaddingTop(10).Column(col =>
        {
            // BILL TO + PROPERTY
            col.Item().Row(row =>
            {
                row.RelativeItem().Background(LightBg).Padding(8).Column(b =>
                {
                    b.Item().Text("BILL TO").FontSize(8).Bold().FontColor(BrandColor);
                    b.Item().Text(q.Lead?.FullName ?? "-").FontSize(10).SemiBold();
                    if (!string.IsNullOrWhiteSpace(q.Lead?.Phone))
                        b.Item().Text($"Phone: {q.Lead.Phone}").FontSize(8);
                    if (!string.IsNullOrWhiteSpace(q.Lead?.Email))
                        b.Item().Text($"Email: {q.Lead.Email}").FontSize(8);
                });

                row.ConstantItem(10);

                row.RelativeItem().Background(LightBg).Padding(8).Column(p =>
                {
                    p.Item().Text("PROPERTY DETAILS").FontSize(8).Bold().FontColor(BrandColor);
                    if (!string.IsNullOrWhiteSpace(q.ProjectName))
                        p.Item().Text($"Project: {q.ProjectName}").FontSize(8);
                    if (!string.IsNullOrWhiteSpace(q.UnitNumber))
                        p.Item().Text($"Unit: {q.UnitNumber}").FontSize(8);
                    if (!string.IsNullOrWhiteSpace(q.PropertyType))
                        p.Item().Text($"Type: {q.PropertyType}" + (string.IsNullOrWhiteSpace(q.BHK) ? "" : $" ({q.BHK})")).FontSize(8);
                    if (q.AreaSqft.HasValue)
                        p.Item().Text($"Area: {q.AreaSqft:N0} sq.ft.").FontSize(8);
                    if (!string.IsNullOrWhiteSpace(q.Location))
                        p.Item().Text($"Location: {q.Location}").FontSize(8);
                });
            });

            // ITEMS TABLE
            col.Item().PaddingTop(12).Table(table =>
            {
                table.ColumnsDefinition(cols =>
                {
                    cols.ConstantColumn(25);
                    cols.RelativeColumn();
                    cols.ConstantColumn(40);
                    cols.ConstantColumn(45);
                    cols.ConstantColumn(70);
                    cols.ConstantColumn(80);
                });

                table.Header(h =>
                {
                    h.Cell().Background(BrandColor).Padding(5).Text("#").FontColor("#fff").Bold().FontSize(8);
                    h.Cell().Background(BrandColor).Padding(5).Text("Description").FontColor("#fff").Bold().FontSize(8);
                    h.Cell().Background(BrandColor).Padding(5).AlignRight().Text("Qty").FontColor("#fff").Bold().FontSize(8);
                    h.Cell().Background(BrandColor).Padding(5).Text("Unit").FontColor("#fff").Bold().FontSize(8);
                    h.Cell().Background(BrandColor).Padding(5).AlignRight().Text("Rate").FontColor("#fff").Bold().FontSize(8);
                    h.Cell().Background(BrandColor).Padding(5).AlignRight().Text("Amount").FontColor("#fff").Bold().FontSize(8);
                });

                int i = 1;
                foreach (var item in q.Items.OrderBy(x => x.SortOrder))
                {
                    var bg = i % 2 == 0 ? LightBg : "#ffffff";
                    table.Cell().Background(bg).Padding(5).Text(i.ToString()).FontSize(8);
                    table.Cell().Background(bg).Padding(5).Text(item.Description).FontSize(8);
                    table.Cell().Background(bg).Padding(5).AlignRight().Text(item.Quantity.ToString("N2")).FontSize(8);
                    table.Cell().Background(bg).Padding(5).Text(item.Unit ?? "-").FontSize(8);
                    table.Cell().Background(bg).Padding(5).AlignRight().Text($"Rs {item.Rate:N2}").FontSize(8);
                    table.Cell().Background(bg).Padding(5).AlignRight().Text($"Rs {item.Amount:N2}").FontSize(8);
                    i++;
                }
            });

            // TOTALS
            col.Item().PaddingTop(6).Row(row =>
            {
                row.RelativeItem();
                row.ConstantItem(220).Column(t =>
                {
                    t.Item().Row(r => { r.RelativeItem().Text("Subtotal").FontSize(9); r.ConstantItem(90).AlignRight().Text($"Rs {q.SubTotal:N2}").FontSize(9); });
                    if (q.Discount > 0)
                        t.Item().Row(r => { r.RelativeItem().Text("Discount").FontSize(9).FontColor("#dc2626"); r.ConstantItem(90).AlignRight().Text($"- Rs {q.Discount:N2}").FontSize(9).FontColor("#dc2626"); });
                    t.Item().Row(r => { r.RelativeItem().Text($"GST ({q.TaxPercent:N2}%)").FontSize(9); r.ConstantItem(90).AlignRight().Text($"Rs {q.TaxAmount:N2}").FontSize(9); });
                    t.Item().PaddingTop(4).BorderTop(1).BorderColor("#cbd5e1").Row(r =>
                    {
                        r.RelativeItem().Text("GRAND TOTAL").FontSize(11).Bold().FontColor(BrandColor);
                        r.ConstantItem(90).AlignRight().Text($"Rs {q.GrandTotal:N2}").FontSize(11).Bold().FontColor(BrandColor);
                    });
                });
            });

            // NOTES / PLAN / TERMS
            if (!string.IsNullOrWhiteSpace(q.Notes))
                col.Item().PaddingTop(12).Column(n =>
                {
                    n.Item().Text("NOTES").FontSize(8).Bold().FontColor(BrandColor);
                    n.Item().Text(q.Notes).FontSize(8).FontColor("#334155");
                });

            if (!string.IsNullOrWhiteSpace(q.PaymentPlan))
                col.Item().PaddingTop(8).Column(n =>
                {
                    n.Item().Text("PAYMENT PLAN").FontSize(8).Bold().FontColor(BrandColor);
                    n.Item().Text(q.PaymentPlan).FontSize(8).FontColor("#334155");
                });

            if (!string.IsNullOrWhiteSpace(q.TermsAndConditions))
                col.Item().PaddingTop(8).Column(n =>
                {
                    n.Item().Text("TERMS & CONDITIONS").FontSize(8).Bold().FontColor(BrandColor);
                    n.Item().Text(q.TermsAndConditions).FontSize(7.5f).FontColor("#334155");
                });
        });
    };

    // ── FOOTER ──────────────────────────────────────────────
    private Action<IContainer> Footer(Tenant tenant) => c =>
    {
        var name = Pick(T(tenant, "Name", "CompanyName", "BusinessName", "Title", "LegalName"));
        c.PaddingTop(6).BorderTop(1).BorderColor("#e2e8f0").Row(row =>
        {
            row.RelativeItem()
                .Text($"This is a computer-generated quotation. (c) {DateTime.UtcNow.Year} {(string.IsNullOrWhiteSpace(name) ? "Company" : name)}")
                .FontSize(7).FontColor("#94a3b8");
            row.ConstantItem(80).AlignRight().Text("Thank you!").FontSize(7).FontColor("#94a3b8");
        });
    };
}