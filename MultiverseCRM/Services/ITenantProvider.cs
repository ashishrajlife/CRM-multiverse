namespace MultiverseCRM.Services;

public interface ITenantProvider
{
    int TenantId { get; }
    string? Subdomain { get; }
    bool HasTenant { get; }
    void SetTenant(int tenantId, string subdomain);
}