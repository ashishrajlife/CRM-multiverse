namespace MultiverseCRM.Services;

public class TenantProvider : ITenantProvider
{
    public int TenantId { get; private set; }
    public string? Subdomain { get; private set; }
    public bool HasTenant => TenantId > 0;

    public void SetTenant(int tenantId, string subdomain)
    {
        TenantId = tenantId;
        Subdomain = subdomain;
    }
}