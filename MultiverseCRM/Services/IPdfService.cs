using MultiverseCRM.Models;

namespace MultiverseCRM.Services;

public interface IPdfService
{
    /// <summary>
    /// Professional real-estate quotation PDF generate karta hai.
    /// Returns raw PDF bytes ready for File(...) response.
    /// </summary>
    byte[] GenerateQuotationPdf(Quotation quotation, Tenant tenant);
}