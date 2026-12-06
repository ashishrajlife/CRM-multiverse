namespace MultiverseCRM.Services;

public interface IFileStorageService
{
   Task<string> SaveProjectImageAsync(string tenantName, string projectName, IFormFile file, CancellationToken ct = default);
    Task<string> SaveProjectDocumentAsync(string tenantName, string projectName, IFormFile file, CancellationToken ct = default);
    Task DeleteAsync(string relativePath, CancellationToken ct = default);
    bool IsValidImage(IFormFile file, out string? error);
    bool IsValidDocument(IFormFile file, out string? error);
   Task<string> SavePropertyImageAsync(int propertyId, IFormFile file, CancellationToken ct = default);
}