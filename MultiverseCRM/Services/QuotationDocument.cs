using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using MultiverseCRM.Models;

namespace MultiverseCRM.Services;

public class QuotationDocument : IDocument
{
    private readonly Quotation _q;
    private readonly Deal _deal;
    private readonly Tenant _tenant;

    public QuotationDocument(Quotation q, Deal deal, Tenant tenant)
    {
        _q = q;
        _deal = deal;
        _tenant = tenant;
    }

    public DocumentMetadata GetMetadata() => new()
    {
        Title = $"Quotation {_q.QuotationNumber}",
        Author = _tenant.Name
    };

    public void Compose(IDocumentContainer container)
    {
        container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(30);
            page.DefaultTextStyle(x => x.FontSize(10).FontFamily(Fonts.Calibri));

            page.Header().Element(ComposeHeader);
            page.Content().Element(ComposeContent);
            page.Footer().Element(ComposeFooter);
        });
    }

    private void ComposeHeader(IContainer container)
    {
        container.Column(col =>
        {
            col.Item().Row(row =>
            {
                row.RelativeItem().Column(c =>
                {
                    c.Item().Text(_tenant.Name).FontSize(18).Bold().FontColor(Colors.Blue.Darken2);
                    c.Item().Text($"Quotation: {_q.QuotationNumber}").FontSize(10).FontColor(Colors.Grey.Darken1);
                    c.Item().Text($"Date: {_q.QuotationDate:dd MMM yyyy}").FontSize(10).FontColor(Colors.Grey.Darken1);
                    if (_q.ValidUntil.HasValue)
                        c.Item().Text($"Valid Until: {_q.ValidUntil:dd MMM yyyy}").FontSize(10).FontColor(Colors.Grey.Darken1);
                });

                row.ConstantItem(180).Column(c =>
                {
                    c.Item().AlignRight().Text("QUOTATION").FontSize(20).Bold().FontColor(Colors.Blue.Darken2);
                    c.Item().AlignRight().Text(_tenant.ContactEmail ?? "").FontSize(9).FontColor(Colors.Grey.Darken1);
                });
            });

            col.Item().PaddingTop(8).LineHorizontal(2).LineColor(Colors.Blue.Medium);
        });
    }

    private void ComposeContent(IContainer container)
    {
        container.PaddingVertical(15).Column(col =>
        {
            // Client block
            col.Item().Row(row =>
            {
                row.RelativeItem().Background(Colors.Grey.Lighten4).Padding(10).Column(c =>
                {
                    c.Item().Text("Prepared For").Bold().FontSize(10).FontColor(Colors.Grey.Darken2);
                    c.Item().Text(_deal.Lead?.FullName ?? _deal.OwnerDisplayName ?? "—").FontSize(11).Bold();
                    if (!string.IsNullOrWhiteSpace(_deal.Lead?.Phone))
                        c.Item().Text($"Phone: {_deal.Lead.Phone}").FontSize(9);
                    if (!string.IsNullOrWhiteSpace(_deal.Lead?.Email))
                        c.Item().Text($"Email: {_deal.Lead.Email}").FontSize(9);
                });

                row.ConstantItem(15);

                row.RelativeItem().Background(Colors.Grey.Lighten4).Padding(10).Column(c =>
                {
                    c.Item().Text("Property Details").Bold().FontSize(10).FontColor(Colors.Grey.Darken2);
                    if (!string.IsNullOrWhiteSpace(_deal.Project))
                        c.Item().Text(_deal.Project).FontSize(11).Bold();
                    if (!string.IsNullOrWhiteSpace(_deal.Location))
                        c.Item().Text($"{_deal.Location}, {_deal.City}").FontSize(9);
                    if (!string.IsNullOrWhiteSpace(_deal.BHK))
                        c.Item().Text($"BHK: {_deal.BHK}").FontSize(9);
                    if (_deal.AreaSqft.HasValue)
                        c.Item().Text($"Area: {_deal.AreaSqft:N0} sqft").FontSize(9);
                });
            });

            col.Item().PaddingTop(15);

            // Items table
            col.Item().Table(table =>
            {
                table.ColumnsDefinition(cols =>
                {
                    cols.ConstantColumn(30);
                    cols.RelativeColumn();
                    cols.ConstantColumn(60);
                    cols.ConstantColumn(60);
                    cols.ConstantColumn(90);
                    cols.ConstantColumn(100);
                });

                table.Header(h =>
                {
                    h.Cell().Background(Colors.Blue.Darken2).Padding(6)
                        .Text("#").FontColor(Colors.White).Bold();
                    h.Cell().Background(Colors.Blue.Darken2).Padding(6)
                        .Text("Description").FontColor(Colors.White).Bold();
                    h.Cell().Background(Colors.Blue.Darken2).Padding(6)
                        .AlignRight().Text("Qty").FontColor(Colors.White).Bold();
                    h.Cell().Background(Colors.Blue.Darken2).Padding(6)
                        .AlignRight().Text("Unit").FontColor(Colors.White).Bold();
                    h.Cell().Background(Colors.Blue.Darken2).Padding(6)
                        .AlignRight().Text("Rate").FontColor(Colors.White).Bold();
                    h.Cell().Background(Colors.Blue.Darken2).Padding(6)
                        .AlignRight().Text("Amount").FontColor(Colors.White).Bold();
                });

                int i = 1;
                foreach (var item in _q.Items.OrderBy(x => x.SortOrder))
                {
                    var bg = i % 2 == 0 ? Colors.Grey.Lighten5 : Colors.White;
                    table.Cell().Background(bg).Padding(6).Text(i.ToString());
                    table.Cell().Background(bg).Padding(6).Text(item.Description);
                    table.Cell().Background(bg).Padding(6).AlignRight().Text(item.Quantity.ToString("N2"));
                    table.Cell().Background(bg).Padding(6).AlignRight().Text(item.Unit);
                    table.Cell().Background(bg).Padding(6).AlignRight().Text($"₹{item.Rate:N2}");
                    table.Cell().Background(bg).Padding(6).AlignRight().Text($"₹{item.Amount:N2}");
                    i++;
                }
            });

            col.Item().PaddingTop(15).Row(row =>
            {
                row.RelativeItem();
                row.ConstantItem(260).Column(c =>
                {
                    void Row(string label, string value, bool bold = false, string? color = null)
                    {
                        c.Item().PaddingVertical(2).Row(r =>
                        {
                            r.RelativeItem().Text(label).FontSize(10);
                            r.ConstantItem(120).AlignRight().Text(value).FontSize(10).Bold();
                        });
                    }

                    Row("Subtotal", $"₹{_q.SubTotal:N2}");
                    if (_q.Discount > 0) Row("Discount", $"-₹{_q.Discount:N2}");
                    Row($"GST ({_q.TaxPercent:0.##}%)", $"₹{_q.TaxAmount:N2}");

                    c.Item().PaddingTop(4).LineHorizontal(1).LineColor(Colors.Grey.Medium);
                    c.Item().PaddingTop(4).Row(r =>
                    {
                        r.RelativeItem().Text("Grand Total").Bold().FontSize(12);
                        r.ConstantItem(120).AlignRight()
                            .Text($"₹{_q.GrandTotal:N2}").Bold().FontSize(12)
                            .FontColor(Colors.Blue.Darken2);
                    });
                });
            });

            if (!string.IsNullOrWhiteSpace(_q.Notes) || !string.IsNullOrWhiteSpace(_q.TermsAndConditions))
            {
                col.Item().PaddingTop(20).Column(c =>
                {
                    if (!string.IsNullOrWhiteSpace(_q.Notes))
                    {
                        c.Item().Text("Notes").Bold().FontSize(10);
                        c.Item().Text(_q.Notes).FontSize(9).FontColor(Colors.Grey.Darken2);
                    }
                    if (!string.IsNullOrWhiteSpace(_q.TermsAndConditions))
                    {
                        c.Item().PaddingTop(8).Text("Terms & Conditions").Bold().FontSize(10);
                        c.Item().Text(_q.TermsAndConditions).FontSize(9).FontColor(Colors.Grey.Darken2);
                    }
                });
            }
        });
    }

    private void ComposeFooter(IContainer container)
    {
        container.PaddingTop(10).Column(c =>
        {
            c.Item().LineHorizontal(1).LineColor(Colors.Grey.Lighten2);
            c.Item().PaddingTop(5).Row(r =>
            {
                r.RelativeItem().Text($"Status: {_q.Status} · Approval: {_q.ApprovalStatus}")
                    .FontSize(8).FontColor(Colors.Grey.Darken1);
                r.ConstantItem(150).AlignRight()
                    .Text(t =>
                    {
                        t.Span("Page ").FontSize(8);
                        t.CurrentPageNumber().FontSize(8);
                        t.Span(" / ").FontSize(8);
                        t.TotalPages().FontSize(8);
                    });
            });
        });
    }
}