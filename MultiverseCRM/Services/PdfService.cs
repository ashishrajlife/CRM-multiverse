using System.Reflection;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using MultiverseCRM.Models;
using MultiverseCRM.ViewModels;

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

    public byte[] GenerateInvoicePdf(Invoice inv, Tenant tenant, InvoicePdfOptions? opt = null)
{
    opt ??= new InvoicePdfOptions();

    // ─── Company details: Invoice snapshot priority, Tenant fallback ───
    var companyName = Pick(inv.CompanyName, tenant.Name);
    var companyAddress = Pick(inv.CompanyAddress, tenant.Address);
    var companyPhone = Pick(inv.CompanyPhone, tenant.Phone);
    var companyEmail = Pick(inv.CompanyEmail, tenant.BillingEmail, tenant.ContactEmail);
    var companyGST = Pick(inv.CompanyGSTIN, tenant.GSTIN);
    var companyPAN = Pick(inv.CompanyPAN, tenant.PAN);
    var companyLogo = Pick(inv.CompanyLogoPath, tenant.LogoPath);

    // ─── Customer: Invoice snapshot priority, Deal.Lead fallback ───
    var lead = inv.Deal?.Lead;
    var customerName = Pick(inv.CustomerName, lead?.FullName, "Valued Customer");
    var customerPhone = Pick(inv.CustomerPhone, lead?.Phone);
    var customerEmail = Pick(inv.CustomerEmail, lead?.Email);
    var customerAddress = Pick(inv.CustomerBillingAddress);
    var customerGST = Pick(inv.CustomerGSTIN);

    // ─── Property: Invoice snapshot priority, Deal fallback ───
    var projectName = Pick(inv.ProjectName, inv.Deal?.ProjectEntity?.Name, inv.Deal?.Project);
    var unitNumber = Pick(inv.UnitNumber, inv.Deal?.PropertyEntity?.UnitNumber);
    var propertyType = Pick(inv.PropertyType, inv.Deal?.PropertyEntity?.PropertyType);
    var bhk = Pick(inv.BHK, inv.Deal?.BHK);
    var area = inv.AreaSqft ?? inv.Deal?.AreaSqft;
    var location = Pick(inv.Location, inv.Deal?.Location, inv.Deal?.City);
    var dealRef = Pick(inv.DealReference, inv.DealId.HasValue ? $"DL-{inv.DealId:D4}" : "");

    var doc = Document.Create(container =>
    {
        container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(28);
            page.DefaultTextStyle(t => t.FontSize(9));

            // ═══ HEADER ═══
            page.Header().Column(col =>
            {
                col.Item().Row(row =>
                {
                   // Company logo
                    if (opt.ShowCompanyLogo && !string.IsNullOrWhiteSpace(companyLogo))
                    {
                        row.ConstantItem(70).Column(c =>
                        {
                            var logoPath = companyLogo.TrimStart('/');
                            try
                            {
                                c.Item().Width(60).Height(60).Image(logoPath);
                            }
                            catch
                            {
                                c.Item().Width(60).Height(60)
                                    .Background("#fff7ed")
                                    .AlignCenter().AlignMiddle()
                                    .Text(GetInitials(companyName))
                                    .FontSize(18).Bold().FontColor(BrandColor);
                            }
                        });

                        row.ConstantItem(12);
                    }

                    // Individual company fields
                    row.RelativeItem().Column(left =>
                    {
                        if (opt.ShowCompanyName)
                            left.Item().Text(companyName ?? "Company")
                                .FontSize(16).Bold().FontColor(BrandColor);

                        if (opt.ShowCompanyAddress && !string.IsNullOrWhiteSpace(companyAddress))
                            left.Item().Text(companyAddress).FontSize(8).FontColor(Slate);

                        if (opt.ShowCompanyGSTIN && !string.IsNullOrWhiteSpace(companyGST))
                            left.Item().Text($"GSTIN: {companyGST}").FontSize(8).FontColor(Slate);

                        if (opt.ShowCompanyPAN && !string.IsNullOrWhiteSpace(companyPAN))
                            left.Item().Text($"PAN: {companyPAN}").FontSize(8).FontColor(Slate);

                        if (opt.ShowCompanyEmail && !string.IsNullOrWhiteSpace(companyEmail))
                            left.Item().Text(companyEmail).FontSize(8).FontColor(Slate);

                        if (opt.ShowCompanyPhone && !string.IsNullOrWhiteSpace(companyPhone))
                            left.Item().Text(companyPhone).FontSize(8).FontColor(Slate);
                    });

                    row.ConstantItem(12);

                    // Tax Invoice + number + dates
                    row.ConstantItem(170).Column(right =>
                    {
                        right.Item().AlignRight().Text("TAX INVOICE").FontSize(18).Bold().FontColor(BrandColor);
                        if (opt.ShowInvoiceNumber)
                        right.Item().AlignRight().Text($"# {inv.InvoiceNumber}")
                            .FontSize(10).SemiBold();
                        right.Item().AlignRight().Text($"# {inv.InvoiceNumber}").FontSize(10).SemiBold();
                        if (opt.ShowInvoiceDate)
                            right.Item().AlignRight().Text($"Date: {inv.InvoiceDate:dd MMM yyyy}").FontSize(8);
                        if (opt.ShowDueDate && inv.DueDate.HasValue)
                            right.Item().AlignRight().Text($"Due: {inv.DueDate:dd MMM yyyy}").FontSize(8).Bold().FontColor("#b91c1c");
                    });
                });

                col.Item().PaddingTop(8).LineHorizontal(2).LineColor(BrandColor);
            });

            // ═══ CONTENT ═══
            page.Content().PaddingVertical(12).Column(col =>
            {
                // Bill To + Property
              bool hasBillTo =
    (opt.ShowCustomerName && !string.IsNullOrWhiteSpace(customerName) &&
        customerName != "Valued Customer") ||
    (opt.ShowCustomerPhone && !string.IsNullOrWhiteSpace(customerPhone)) ||
    (opt.ShowCustomerEmail && !string.IsNullOrWhiteSpace(customerEmail)) ||
    (opt.ShowCustomerBillingAddress && !string.IsNullOrWhiteSpace(customerAddress)) ||
    (opt.ShowCustomerGSTIN && !string.IsNullOrWhiteSpace(customerGST));
            bool hasProperty =
    (opt.ShowProjectName && !string.IsNullOrWhiteSpace(projectName)) ||
    (opt.ShowUnitNumber && !string.IsNullOrWhiteSpace(unitNumber)) ||
    (opt.ShowPropertyType && !string.IsNullOrWhiteSpace(propertyType)) ||
    (opt.ShowBHK && !string.IsNullOrWhiteSpace(bhk)) ||
    (opt.ShowAreaSqft && area.HasValue) ||
    (opt.ShowLocation && !string.IsNullOrWhiteSpace(location)) ||
    (opt.ShowDealReference && !string.IsNullOrWhiteSpace(dealRef));
                if (hasBillTo || hasProperty)
                {
                    col.Item().Row(row =>
                    {
                        if (hasBillTo)
                        {
                          row.RelativeItem().Background(LightBg).Padding(10).Column(b =>
                            {
                                b.Item().Text("BILL TO").FontSize(8).Bold().FontColor(BrandColor);

                                if (opt.ShowCustomerName && !string.IsNullOrWhiteSpace(customerName))
                                    b.Item().Text(customerName).FontSize(10.5f).SemiBold();

                                if (opt.ShowCustomerBillingAddress && !string.IsNullOrWhiteSpace(customerAddress))
                                    b.Item().Text(customerAddress).FontSize(8);

                                if (opt.ShowCustomerPhone && !string.IsNullOrWhiteSpace(customerPhone))
                                    b.Item().Text($"Mobile: {customerPhone}").FontSize(8);

                                if (opt.ShowCustomerEmail && !string.IsNullOrWhiteSpace(customerEmail))
                                    b.Item().Text($"Email: {customerEmail}").FontSize(8);

                                if (opt.ShowCustomerGSTIN && !string.IsNullOrWhiteSpace(customerGST))
                                    b.Item().Text($"GSTIN: {customerGST}").FontSize(8).Bold();
                            });
                            row.ConstantItem(10);
                        }

                        if (hasProperty)
                        {
                            row.RelativeItem().Background(LightBg).Padding(10).Column(p =>
                            {
                              p.Item().Text("PROPERTY / PROJECT").FontSize(8).Bold().FontColor(BrandColor);

                                if (opt.ShowProjectName && !string.IsNullOrWhiteSpace(projectName))
                                    p.Item().Text(projectName).FontSize(10.5f).SemiBold();

                                if (opt.ShowUnitNumber && !string.IsNullOrWhiteSpace(unitNumber))
                                    p.Item().Text($"Unit: {unitNumber}").FontSize(8);

                                if (opt.ShowPropertyType && !string.IsNullOrWhiteSpace(propertyType))
                                    p.Item().Text($"Type: {propertyType}").FontSize(8);

                                if (opt.ShowBHK && !string.IsNullOrWhiteSpace(bhk))
                                    p.Item().Text($"Configuration: {bhk}").FontSize(8);

                                if (opt.ShowAreaSqft && area.HasValue)
                                    p.Item().Text($"Area: {area:N0} sq.ft.").FontSize(8);

                                if (opt.ShowLocation && !string.IsNullOrWhiteSpace(location))
                                    p.Item().Text($"Location: {location}").FontSize(8);

                                if (opt.ShowDealReference && !string.IsNullOrWhiteSpace(dealRef))
                                    p.Item().Text($"Deal Ref: {dealRef}").FontSize(8).Bold();
                            });
                        }
                    });
                    col.Item().PaddingTop(12);
                }

                // Items table
                if (opt.ShowItemsTable &&
                    (opt.ShowDescription || opt.ShowQuantity || opt.ShowUnitCol ||
                    opt.ShowRate || opt.ShowAmount))
                {
                    col.Item().Table(table =>
                    {
                        table.ColumnsDefinition(cols =>
                        {
                            cols.ConstantColumn(25);

                            if (opt.ShowDescription) cols.RelativeColumn();
                            if (opt.ShowQuantity) cols.ConstantColumn(45);
                            if (opt.ShowUnitCol) cols.ConstantColumn(45);
                            if (opt.ShowRate) cols.ConstantColumn(75);
                            if (opt.ShowAmount) cols.ConstantColumn(85);
                        });

                        table.Header(h =>
                        {
                            h.Cell().Background(BrandColor).Padding(5)
                                .AlignCenter().Text("#").FontColor("#fff").Bold().FontSize(8);

                            if (opt.ShowDescription)
                                h.Cell().Background(BrandColor).Padding(5)
                                    .Text("Description").FontColor("#fff").Bold().FontSize(8);

                            if (opt.ShowQuantity)
                                h.Cell().Background(BrandColor).Padding(5)
                                    .AlignRight().Text("Qty").FontColor("#fff").Bold().FontSize(8);

                            if (opt.ShowUnitCol)
                                h.Cell().Background(BrandColor).Padding(5)
                                    .Text("Unit").FontColor("#fff").Bold().FontSize(8);

                            if (opt.ShowRate)
                                h.Cell().Background(BrandColor).Padding(5)
                                    .AlignRight().Text("Rate").FontColor("#fff").Bold().FontSize(8);

                            if (opt.ShowAmount)
                                h.Cell().Background(BrandColor).Padding(5)
                                    .AlignRight().Text("Amount").FontColor("#fff").Bold().FontSize(8);
                        });

                        int i = 1;

                        foreach (var item in inv.Items.OrderBy(x => x.SortOrder))
                        {
                            var bg = i % 2 == 0 ? LightBg : "#ffffff";

                            table.Cell().Background(bg).Padding(5)
                                .AlignCenter().Text(i.ToString()).FontSize(8);

                            if (opt.ShowDescription)
                                table.Cell().Background(bg).Padding(5)
                                    .Text(item.Description).FontSize(8);

                            if (opt.ShowQuantity)
                                table.Cell().Background(bg).Padding(5)
                                    .AlignRight().Text(item.Quantity.ToString("N2")).FontSize(8);

                            if (opt.ShowUnitCol)
                                table.Cell().Background(bg).Padding(5)
                                    .Text(item.Unit ?? "-").FontSize(8);

                            if (opt.ShowRate)
                                table.Cell().Background(bg).Padding(5)
                                    .AlignRight().Text($"₹{item.Rate:N2}").FontSize(8);

                            if (opt.ShowAmount)
                                table.Cell().Background(bg).Padding(5)
                                    .AlignRight().Text($"₹{item.Amount:N2}").FontSize(8);

                            i++;
                        }
                    });

                    col.Item().PaddingTop(10);
                }

                // Totals
                bool showAnyTotal =
    opt.ShowSubTotal ||
    opt.ShowDiscount ||
    opt.ShowTax ||
    opt.ShowGrandTotal ||
    opt.ShowAmountPaid ||
    opt.ShowBalanceDue;

if (showAnyTotal)
{
    col.Item().Row(row =>
    {
        row.RelativeItem();

        row.ConstantItem(280).Column(t =>
        {
            if (opt.ShowSubTotal)
                t.Item().Row(r =>
                {
                    r.RelativeItem().Text("Subtotal").FontSize(9);
                    r.ConstantItem(95).AlignRight()
                        .Text($"₹{inv.SubTotal:N2}").FontSize(9);
                });

            if (opt.ShowDiscount && inv.Discount > 0)
                t.Item().Row(r =>
                {
                    r.RelativeItem().Text("Discount").FontSize(9).FontColor("#dc2626");
                    r.ConstantItem(95).AlignRight()
                        .Text($"-₹{inv.Discount:N2}").FontSize(9).FontColor("#dc2626");
                });

            if (opt.ShowTax && inv.TaxAmount > 0)
                t.Item().Row(r =>
                {
                    r.RelativeItem().Text($"GST ({inv.TaxPercent:N2}%)").FontSize(9);
                    r.ConstantItem(95).AlignRight()
                        .Text($"₹{inv.TaxAmount:N2}").FontSize(9);
                });

            if (opt.ShowGrandTotal)
            {
                t.Item().PaddingTop(4).BorderTop(1).BorderColor("#cbd5e1")
                    .Row(r =>
                    {
                        r.RelativeItem().Text("GRAND TOTAL")
                            .FontSize(11).Bold().FontColor(BrandColor);

                        r.ConstantItem(95).AlignRight()
                            .Text($"₹{inv.GrandTotal:N2}")
                            .FontSize(11).Bold().FontColor(BrandColor);
                    });
            }

            if (opt.ShowAmountPaid && inv.AmountPaid > 0)
                t.Item().PaddingTop(3).Row(r =>
                {
                    r.RelativeItem().Text("Amount Paid").FontSize(9).FontColor("#15803d");
                    r.ConstantItem(95).AlignRight()
                        .Text($"₹{inv.AmountPaid:N2}").FontSize(9).FontColor("#15803d");
                });

            if (opt.ShowBalanceDue)
                t.Item().PaddingTop(3).BorderTop(1).BorderColor("#e2e8f0")
                    .Row(r =>
                    {
                        r.RelativeItem().Text("BALANCE DUE")
                            .FontSize(10).Bold().FontColor("#b91c1c");

                        r.ConstantItem(95).AlignRight()
                            .Text($"₹{inv.BalanceDue:N2}")
                            .FontSize(10).Bold().FontColor("#b91c1c");
                    });
        });
    });
}

                // Amount in words
                if (opt.ShowAmountInWords)
                {
                    col.Item().PaddingTop(8).Background("#fff7ed").Padding(8).Text(t =>
                    {
                        t.Span("Amount in words: ").Bold().FontSize(8.5f);
                        t.Span(AmountInWords(inv.GrandTotal)).FontSize(8.5f).FontColor("#334155");
                    });
                }

                // Payment status
                if (opt.ShowPaymentStatus || opt.ShowApprovalStatus)
                    {
                        col.Item().PaddingTop(6).Row(r =>
                        {
                            if (opt.ShowPaymentStatus)
                                r.RelativeItem().Text($"Payment Status: {inv.Status}")
                                    .FontSize(9).Bold();

                            if (opt.ShowApprovalStatus)
                                r.ConstantItem(180).AlignRight()
                                    .Text($"Approval: {inv.ApprovalStatus}")
                                    .FontSize(9).FontColor(Slate);
                        });
                    }

                // Notes
                if (opt.ShowNotes && !string.IsNullOrWhiteSpace(inv.Notes))
                {
                    col.Item().PaddingTop(12).Column(n =>
                    {
                        n.Item().Text("NOTES").FontSize(8).Bold().FontColor(BrandColor);
                        n.Item().Text(inv.Notes).FontSize(8).FontColor("#334155");
                    });
                }

                // Terms
                if (opt.ShowTerms && !string.IsNullOrWhiteSpace(inv.TermsAndConditions))
                {
                    col.Item().PaddingTop(8).Column(n =>
                    {
                        n.Item().Text("TERMS & CONDITIONS").FontSize(8).Bold().FontColor(BrandColor);
                        n.Item().Text(inv.TermsAndConditions).FontSize(7.5f).FontColor("#334155");
                    });
                }

                // Signature
                if (opt.ShowSignature)
                {
                    col.Item().PaddingTop(20).Row(r =>
                    {
                        r.RelativeItem();
                        r.ConstantItem(160).Column(s =>
                        {
                            s.Item().LineHorizontal(1).LineColor("#94a3b8");
                            s.Item().PaddingTop(3).AlignCenter().Text("Authorized Signature").FontSize(8.5f).Bold();
                            s.Item().AlignCenter().Text(string.IsNullOrWhiteSpace(companyName) ? "" : companyName).FontSize(7.5f).FontColor(Slate);
                        });
                    });
                }

                // Thank you
                if (opt.ShowThankYou)
                {
                    col.Item().PaddingTop(12).AlignCenter().Text("Thank You!").FontSize(10).Bold().FontColor(BrandColor);
                }
            });

            // ═══ FOOTER ═══
            page.Footer().Column(c =>
            {
                c.Item().LineHorizontal(1).LineColor("#e2e8f0");
                c.Item().PaddingTop(4).Row(r =>
                {
                    var footerText = $"This is a computer-generated invoice. © {DateTime.UtcNow.Year}";

                    if (opt.ShowCompanyName && !string.IsNullOrWhiteSpace(companyName))
                        footerText += $" {companyName}";

                    r.RelativeItem().Text(footerText)
                        .FontSize(7).FontColor("#94a3b8");
                    r.ConstantItem(80).AlignRight().Text(t =>
                    {
                        t.Span("Page ").FontSize(7);
                        t.CurrentPageNumber().FontSize(7);
                        t.Span(" / ").FontSize(7);
                        t.TotalPages().FontSize(7);
                    });
                });
            });
        });
    });

    return doc.GeneratePdf();
}

// ─── Helpers ───
private static string GetInitials(string? name)
{
    if (string.IsNullOrWhiteSpace(name)) return "CO";
    var parts = name.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
    if (parts.Length == 1) return parts[0].Length >= 2 ? parts[0][..2].ToUpper() : parts[0].ToUpper();
    return (parts[0][0].ToString() + parts[^1][0].ToString()).ToUpper();
}

public static string AmountInWords(decimal amount)
{
    var whole = (long)Math.Floor(amount);
    var paise = (int)Math.Round((amount - whole) * 100);
    if (whole == 0 && paise == 0) return "Zero Rupees Only";

    string words = NumberToWordsIndian(whole) + " Rupees";
    if (paise > 0) words += " and " + NumberToWordsIndian(paise) + " Paise";
    return words + " Only";
}

private static string NumberToWordsIndian(long n)
{
    if (n == 0) return "Zero";
    if (n < 0) return "Minus " + NumberToWordsIndian(-n);

    string[] ones = { "", "One", "Two", "Three", "Four", "Five", "Six", "Seven", "Eight", "Nine", "Ten",
        "Eleven", "Twelve", "Thirteen", "Fourteen", "Fifteen", "Sixteen", "Seventeen", "Eighteen", "Nineteen" };
    string[] tens = { "", "", "Twenty", "Thirty", "Forty", "Fifty", "Sixty", "Seventy", "Eighty", "Ninety" };

    string TwoDigits(long x) => x < 20 ? ones[x] : tens[x / 10] + (x % 10 > 0 ? " " + ones[x % 10] : "");

    var parts = new List<string>();
    long crore = n / 10000000; n %= 10000000;
    long lakh = n / 100000; n %= 100000;
    long thousand = n / 1000; n %= 1000;
    long hundred = n / 100; n %= 100;
    long rest = n;

    if (crore > 0) parts.Add(NumberToWordsIndian(crore) + " Crore");
    if (lakh > 0) parts.Add(TwoDigits(lakh) + " Lakh");
    if (thousand > 0) parts.Add(TwoDigits(thousand) + " Thousand");
    if (hundred > 0) parts.Add(ones[hundred] + " Hundred");
    if (rest > 0) parts.Add(TwoDigits(rest));

    return string.Join(" ", parts);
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