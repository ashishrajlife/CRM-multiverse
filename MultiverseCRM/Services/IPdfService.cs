using MultiverseCRM.Models;
using MultiverseCRM.ViewModels;

public interface IPdfService
{
    byte[] GenerateQuotationPdf(Quotation quotation, Tenant tenant);
    byte[] GenerateInvoicePdf(Invoice invoice, Tenant tenant, InvoicePdfOptions? options = null);
}