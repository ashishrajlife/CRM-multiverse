using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using MultiverseCRM.Models;

namespace MultiverseCRM.Services;

public class ReceiptDocument : IDocument
{
    private readonly Payment _p;
    private readonly Invoice _i;
    private readonly Deal _deal;
    private readonly Tenant _tenant;

    public ReceiptDocument(Payment payment, Invoice invoice, Deal deal, Tenant tenant)
    {
        _p = payment; _i = invoice; _deal = deal; _tenant = tenant;
    }

    public DocumentMetadata GetMetadata() => new()
    {
        Title = $"Receipt {_p.ReceiptNumber}",
        Author = _tenant.Name
    };

    public void Compose(IDocumentContainer container)
    {
        container.Page(page =>
        {
            page.Size(PageSizes.A5.Landscape());
            page.Margin(25);
            page.DefaultTextStyle(x => x.FontSize(10).FontFamily(Fonts.Calibri));

            page.Content().Column(col =>
            {
                col.Item().Row(r =>
                {
                    r.RelativeItem().Column(c =>
                    {
                        c.Item().Text(_tenant.Name).FontSize(16).Bold().FontColor(Colors.Green.Darken2);
                        c.Item().Text("PAYMENT RECEIPT").FontSize(9).FontColor(Colors.Grey.Darken1);
                    });
                    r.ConstantItem(160).AlignRight().Column(c =>
                    {
                        c.Item().AlignRight().Text(_p.ReceiptNumber).Bold().FontSize(12);
                        c.Item().AlignRight().Text(_p.PaymentDate.ToString("dd MMM yyyy")).FontSize(9);
                    });
                });

                col.Item().PaddingTop(10).LineHorizontal(2).LineColor(Colors.Green.Medium);

                col.Item().PaddingTop(15).Row(r =>
                {
                    r.RelativeItem().Column(c =>
                    {
                        c.Item().Text("Received From").Bold().FontSize(9).FontColor(Colors.Grey.Darken2);
                        c.Item().Text(_deal.Lead?.FullName ?? _deal.OwnerDisplayName ?? "—").Bold().FontSize(11);
                        if (!string.IsNullOrWhiteSpace(_deal.Lead?.Phone))
                            c.Item().Text(_deal.Lead.Phone).FontSize(9);
                    });

                    r.ConstantItem(160).Column(c =>
                    {
                        c.Item().Text("Amount Received").Bold().FontSize(9).FontColor(Colors.Grey.Darken2);
                        c.Item().Text($"₹{_p.Amount:N2}").Bold().FontSize(16).FontColor(Colors.Green.Darken2);
                    });
                });

                col.Item().PaddingTop(15).Background(Colors.Grey.Lighten4).Padding(10).Column(c =>
                {
                    c.Item().Row(r =>
                    {
                        r.RelativeItem().Text(t => { t.Span("Payment Mode: ").Bold(); t.Span(_p.PaymentMode); });
                        if (!string.IsNullOrWhiteSpace(_p.ReferenceNumber))
                            r.RelativeItem().Text(t => { t.Span("Reference: ").Bold(); t.Span(_p.ReferenceNumber!); });
                        if (!string.IsNullOrWhiteSpace(_p.BankName))
                            r.RelativeItem().Text(t => { t.Span("Bank: ").Bold(); t.Span(_p.BankName!); });
                    });
                    c.Item().PaddingTop(4).Text(t => { t.Span("Against Invoice: ").Bold(); t.Span(_i.InvoiceNumber); });
                    c.Item().PaddingTop(4).Row(r =>
                    {
                        r.RelativeItem().Text(t => { t.Span("Invoice Total: ").Bold(); t.Span($"₹{_i.GrandTotal:N2}"); });
                        r.RelativeItem().Text(t => { t.Span("Paid So Far: ").Bold(); t.Span($"₹{_i.AmountPaid:N2}"); });
                        r.RelativeItem().Text(t => { t.Span("Balance: ").Bold(); t.Span($"₹{_i.BalanceDue:N2}"); });
                    });
                });

                col.Item().PaddingTop(25).Row(r =>
                {
                    r.RelativeItem().Column(c =>
                    {
                        c.Item().Text($"Received by: {_p.ReceivedByDisplayName ?? "—"}").FontSize(9);
                        c.Item().PaddingTop(20).Text("________________________").FontSize(9);
                        c.Item().Text("Authorized Signature").FontSize(8).FontColor(Colors.Grey.Darken1);
                    });
                    r.ConstantItem(200).AlignRight().Column(c =>
                    {
                        c.Item().AlignRight().Text("Thank you!").FontSize(11).Bold().FontColor(Colors.Green.Darken2);
                        c.Item().AlignRight().Text(_tenant.ContactEmail ?? "").FontSize(8);
                    });
                });
            });
        });
    }
}