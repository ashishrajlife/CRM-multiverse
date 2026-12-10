using System.ComponentModel.DataAnnotations;

namespace MultiverseCRM.Models;

public static class IntegrationProviders
{
    public const string NinetyNineAcres = "NinetyNineAcres";
    public const string Housing = "Housing";
    public const string Meta = "Meta";
    public const string WhatsApp = "WhatsApp";
    public const string Olx = "Olx";
    public const string MagicBricks = "MagicBricks";
    public const string NoBroker = "NoBroker";
    public const string Website = "Website";

    public static readonly string[] All =
    [
        Housing,
        NinetyNineAcres,
        Meta,
        WhatsApp,
        Website,
        Olx,
        MagicBricks,
        NoBroker
    ];
}

public class TenantIntegrationConfig : ITenantEntity
{
    public int Id { get; set; }
    public int TenantId { get; set; }

    [Required, MaxLength(50)]
    public string Provider { get; set; } = string.Empty;

    public bool IsEnabled { get; set; }

    [Required, MaxLength(150)]
    public string WebhookToken { get; set; } = string.Empty;

    [MaxLength(500)]
    public string? WebhookSecret { get; set; }

    [MaxLength(250)]
    public string? VerifyToken { get; set; }

    public string? AccessToken { get; set; }

    [MaxLength(150)]
    public string? ExternalAccountId { get; set; }

    [MaxLength(500)]
    public string? ApiEndpointUrl { get; set; }

    // Default lead mapping
    public int? DefaultProjectId { get; set; }

    [MaxLength(150)]
    public string? DefaultStaff { get; set; }

    [MaxLength(100)]
    public string DefaultStatus { get; set; } = "Fresh Lead";

    [MaxLength(50)]
    public string DefaultPriority { get; set; } = "Medium";

    [MaxLength(300)]
    public string? DefaultTags { get; set; }

    public DateTime? LastSyncedAt { get; set; }
    public string? LastError { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public Tenant? Tenant { get; set; }
}

public class IntegrationInboundLog : ITenantEntity
{
    public long Id { get; set; }
    public int TenantId { get; set; }

    [Required, MaxLength(50)]
    public string Provider { get; set; } = string.Empty;

    [MaxLength(200)]
    public string? ExternalLeadId { get; set; }

    public int? CreatedLeadId { get; set; }

    [Required, MaxLength(30)]
    public string ProcessingStatus { get; set; } = "Processed"; // Processed | Duplicate | Ignored | Failed

    public string? ErrorMessage { get; set; }

    [Required]
    public string RawPayload { get; set; } = "{}";

    public DateTime ReceivedAt { get; set; } = DateTime.UtcNow;

    public Tenant? Tenant { get; set; }
    public Lead? CreatedLead { get; set; }
}