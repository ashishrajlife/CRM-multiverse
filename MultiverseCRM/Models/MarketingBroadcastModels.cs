namespace MultiverseCRM.Models;

public sealed class BroadcastSettings
{
    public bool DevMode { get; set; } = true;
    public int BatchSize { get; set; } = 100;
    public int BatchDelayMs { get; set; } = 250;
    public string SenderName { get; set; } = "LeadBat CRM";
    public string SmsSenderId { get; set; } = "LEADBT";
}

public class MarketingTemplateMedia
{
    public int Id { get; set; }
    public int TenantId { get; set; }
    public int MarketingTemplateId { get; set; }

    public string MediaKind { get; set; } = "None"; // "None" | "Image" | "Document"
    public string FileName { get; set; } = "";
    public string RelativeUrl { get; set; } = "";
    public long FileSizeBytes { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

public class MarketingBroadcastJob
{
    public int Id { get; set; }
    public int TenantId { get; set; }
    public int TemplateId { get; set; }
    public string TemplateName { get; set; } = "";
    public string Channel { get; set; } = "WhatsApp"; // "WhatsApp" | "Email" | "SMS"
    public string? Subject { get; set; }
    public string MessageBody { get; set; } = "";
    public string? MediaKind { get; set; }
    public string? MediaFileName { get; set; }
    public string? MediaUrl { get; set; }

    public int? ProjectId { get; set; }
    public string? LeadStatusFilter { get; set; }

    // Queued | Processing | Completed | Cancelled | Failed
    public string Status { get; set; } = "Queued";
    public int TotalCount { get; set; }
    public int ProcessedCount { get; set; }
    public int SentCount { get; set; }
    public int FailedCount { get; set; }
    public int SkippedCount { get; set; }

    public string? CreatedBy { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? StartedAtUtc { get; set; }
    public DateTime? CompletedAtUtc { get; set; }
}

public class MarketingBroadcastLog
{
    public long Id { get; set; }
    public int JobId { get; set; }
    public int TenantId { get; set; }
    public int LeadId { get; set; }

    public string LeadName { get; set; } = "";
    public string RecipientAddress { get; set; } = ""; // Phone or Email
    public string RenderedMessage { get; set; } = "";

    // Pending | Sent | Failed | Skipped
    public string DeliveryStatus { get; set; } = "Pending";
    public string? ProviderRef { get; set; }
    public string? ErrorMessage { get; set; }
    public DateTime? SentAtUtc { get; set; }
}
public sealed class ChannelProvidersConfig
{
    public WhatsAppProviderConfig WhatsApp { get; set; } = new();
    public EmailProviderConfig Email { get; set; } = new();
    public SmsProviderConfig Sms { get; set; } = new();
}

public sealed class WhatsAppProviderConfig
{
    public bool Enabled { get; set; }
    public string ApiUrl { get; set; } = "";
    public string AccessToken { get; set; } = "";
}

public sealed class EmailProviderConfig
{
    public bool Enabled { get; set; }
    public string SmtpHost { get; set; } = "";
    public int SmtpPort { get; set; } = 587;
    public bool UseSsl { get; set; } = true;
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public string FromEmail { get; set; } = "";
    public string FromName { get; set; } = "LeadBat CRM";
}

public sealed class SmsProviderConfig
{
    public bool Enabled { get; set; }
    public string ApiUrl { get; set; } = "";
    public string AuthKey { get; set; } = "";
    public string SenderId { get; set; } = "LEADBT";
}