using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using MultiverseCRM.Models;

namespace MultiverseCRM.Services;

public class InvoiceDocument : IDocument
{
    private readonly Invoice _i;
    private readonly Deal _deal;
    private readonly Tenant _tenant;

    public InvoiceDocument(Invoice invoice, Deal deal, Tenant tenant)
    {
        _i = invoice; _deal = deal; _tenant = tenant;
    }

    public DocumentMetadata GetMetadata() => new()
    {
        Title = $"Invoice {_i.InvoiceNumber}",
        Author = _tenant.Name
    };

    public void Compose(IDocumentContainer container)
    {
        container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(30);
            page.DefaultTextStyle(x => x.FontSize(10).FontFamily(Fonts.Calibri));

            page.Header().Column(col =>
            {
                col.Item().Row(row =>
                {
                    row.RelativeItem().Column(c =>
                    {
                        c.Item().Text(_tenant.Name).FontSize(18).Bold().FontColor(Colors.Orange.Darken2);
                        c.Item().Text($"Invoice: {_i.InvoiceNumber}").FontSize(10).FontColor(Colors.Grey.Darken1);
                        c.Item().Text($"Date: {_i.InvoiceDate:dd MMM yyyy}").FontSize(10).FontColor(Colors.Grey.Darken1);
                        if (_i.DueDate.HasValue)
                            c.Item().Text($"Due: {_i.DueDate:dd MMM yyyy}").FontSize(10).FontColor(Colors.Grey.Darken1);
                    });
                    row.ConstantItem(180).Column(c =>
                    {
                        c.Item().AlignRight().Text("TAX INVOICE").FontSize(20).Bold().FontColor(Colors.Orange.Darken2);
                        c.Item().AlignRight().Text(_tenant.ContactEmail ?? "").FontSize(9);
                    });
                });
                col.Item().PaddingTop(8).LineHorizontal(2).LineColor(Colors.Orange.Medium);
            });

            page.Content().PaddingVertical(15).Column(col =>
            {
                // Client / Property
                col.Item().Row(row =>
                {
                    row.RelativeItem().Background(Colors.Grey.Lighten4).Padding(10).Column(c =>
                    {
                        c.Item().Text("Bill To").Bold().FontSize(10);
                        c.Item().Text(_deal.Lead?.FullName ?? _deal.OwnerDisplayName ?? "—").Bold();
                        if (!string.IsNullOrWhiteSpace(_deal.Lead?.Phone)) c.Item().Text($"Phone: {_deal.Lead.Phone}").FontSize(9);
                        if (!string.IsNullOrWhiteSpace(_deal.Lead?.Email)) c.Item().Text($"Email: {_deal.Lead.Email}").FontSize(9);
                    });
                    row.ConstantItem(15);
                    row.RelativeItem().Background(Colors.Grey.Lighten4).Padding(10).Column(c =>
                    {
                        c.Item().Text("Property").Bold().FontSize(10);
                        if (!string.IsNullOrWhiteSpace(_deal.Project)) c.Item().Text(_deal.Project).Bold();
                        if (!string.IsNullOrWhiteSpace(_deal.Location)) c.Item().Text($"{_deal.Location}, {_deal.City}").FontSize(9);
                        if (!string.IsNullOrWhiteSpace(_deal.BHK)) c.Item().Text($"BHK: {_deal.BHK}").FontSize(9);
                    });
                });

                col.Item().PaddingTop(15);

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
                        foreach (var text in new[] { "#", "Description", "Qty", "Unit", "Rate", "Amount" })
                        {
                            h.Cell().Background(Colors.Orange.Darken2).Padding(6)
                                .AlignRight().Text(text).FontColor(Colors.White).Bold();
                        }
                    });

                    int i = 1;
                    foreach (var item in _i.Items.OrderBy(x => x.SortOrder))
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
                    row.ConstantItem(280).Column(c =>
                    {
                        void Line(string label, string value, bool bold = false, string? color = null)
                        {
                            c.Item().PaddingVertical(2).Row(r =>
                            {
                                r.RelativeItem().Text(label);
                                var t = r.ConstantItem(130).AlignRight().Text(value).FontSize(10);
                                if (bold) t.Bold();
                                if (color != null) t.FontColor(color);
                            });
                        }

                        Line("Subtotal", $"₹{_i.SubTotal:N2}");
                        if (_i.Discount > 0) Line("Discount", $"-₹{_i.Discount:N2}");
                        Line($"GST ({_i.TaxPercent:0.##}%)", $"₹{_i.TaxAmount:N2}");

                        c.Item().PaddingTop(4).LineHorizontal(1).LineColor(Colors.Grey.Medium);
                        c.Item().PaddingTop(4).Row(r =>
                        {
                            r.RelativeItem().Text("Grand Total").Bold().FontSize(12);
                            r.ConstantItem(130).AlignRight().Text($"₹{_i.GrandTotal:N2}").Bold().FontSize(12);
                        });

                        Line("Amount Paid", $"₹{_i.AmountPaid:N2}", color: Colors.Green.Darken2);
                        c.Item().PaddingTop(3).Row(r =>
                        {
                            r.RelativeItem().Text("Balance Due").Bold().FontSize(12);
                            r.ConstantItem(130).AlignRight()
                                .Text($"₹{_i.BalanceDue:N2}").Bold().FontSize(12)
                                .FontColor(_i.BalanceDue > 0 ? Colors.Red.Darken2 : Colors.Green.Darken2);
                        });
                    });
                });

                if (!string.IsNullOrWhiteSpace(_i.TermsAndConditions))
                {
                    col.Item().PaddingTop(20).Column(c =>
                    {
                        c.Item().Text("Terms & Conditions").Bold().FontSize(10);
                        c.Item().Text(_i.TermsAndConditions).FontSize(9).FontColor(Colors.Grey.Darken2);
                    });
                }
            });

            page.Footer().PaddingTop(10).Column(c =>
            {
                c.Item().LineHorizontal(1).LineColor(Colors.Grey.Lighten2);
                c.Item().PaddingTop(5).Row(r =>
                {
                    r.RelativeItem().Text($"Status: {_i.Status} · Approval: {_i.ApprovalStatus}")
                        .FontSize(8).FontColor(Colors.Grey.Darken1);
                    r.ConstantItem(150).AlignRight().Text(t =>
                    {
                        t.Span("Page ").FontSize(8);
                        t.CurrentPageNumber().FontSize(8);
                        t.Span(" / ").FontSize(8);
                        t.TotalPages().FontSize(8);
                    });
                });
            });
        });
    }
}