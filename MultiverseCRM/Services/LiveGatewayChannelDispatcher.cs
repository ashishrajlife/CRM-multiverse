using System.Net;
using System.Net.Http.Headers;
using System.Net.Mail;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using MultiverseCRM.Models;

namespace MultiverseCRM.Services;

public sealed class LiveGatewayChannelDispatcher : IMarketingChannelDispatcher
{
    private readonly ChannelProvidersConfig _providers;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IWebHostEnvironment _env;

    public LiveGatewayChannelDispatcher(
        IOptions<ChannelProvidersConfig> providers,
        IHttpClientFactory httpClientFactory,
        IWebHostEnvironment env)
    {
        _providers = providers.Value;
        _httpClientFactory = httpClientFactory;
        _env = env;
    }

    public async Task<ChannelSendResult> SendAsync(MarketingBroadcastJob job, MarketingBroadcastLog log, CancellationToken ct)
    {
        var channel = (job.Channel ?? "").Trim().ToLowerInvariant();

        return channel switch
        {
            "whatsapp" => await SendWhatsAppAsync(job, log, ct),
            "email" => await SendEmailAsync(job, log, ct),
            "sms" => await SendSmsAsync(job, log, ct),
            _ => new ChannelSendResult(false, null, $"Unsupported channel '{job.Channel}'.")
        };
    }

    private async Task<ChannelSendResult> SendWhatsAppAsync(MarketingBroadcastJob job, MarketingBroadcastLog log, CancellationToken ct)
    {
        var wa = _providers.WhatsApp;
        if (!wa.Enabled || string.IsNullOrWhiteSpace(wa.ApiUrl) || string.IsNullOrWhiteSpace(wa.AccessToken))
            return new ChannelSendResult(false, null, "WhatsApp API not enabled/configured in appsettings.json.");

        var digits = new string((log.RecipientAddress ?? "").Where(char.IsDigit).ToArray());
        if (digits.Length == 10) digits = "91" + digits;
        if (digits.Length < 10)
            return new ChannelSendResult(false, null, "Invalid WhatsApp phone number.");

        var client = _httpClientFactory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", wa.AccessToken.Trim());

        object payload;
        if (!string.IsNullOrWhiteSpace(job.MediaUrl) && string.Equals(job.MediaKind, "Image", StringComparison.OrdinalIgnoreCase))
        {
            payload = new
            {
                messaging_product = "whatsapp",
                to = digits,
                type = "image",
                image = new { link = job.MediaUrl, caption = log.RenderedMessage }
            };
        }
        else if (!string.IsNullOrWhiteSpace(job.MediaUrl) && string.Equals(job.MediaKind, "Document", StringComparison.OrdinalIgnoreCase))
        {
            payload = new
            {
                messaging_product = "whatsapp",
                to = digits,
                type = "document",
                document = new { link = job.MediaUrl, filename = job.MediaFileName ?? "document.pdf", caption = log.RenderedMessage }
            };
        }
        else
        {
            payload = new
            {
                messaging_product = "whatsapp",
                to = digits,
                type = "text",
                text = new { body = log.RenderedMessage }
            };
        }

        var json = JsonSerializer.Serialize(payload);
        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        using var resp = await client.PostAsync(wa.ApiUrl.Trim(), content, ct);
        var respBody = await resp.Content.ReadAsStringAsync(ct);

        if (!resp.IsSuccessStatusCode)
            return new ChannelSendResult(false, null, $"WhatsApp HTTP {(int)resp.StatusCode}: {respBody}");

        return new ChannelSendResult(true, $"WA-{digits}-{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}", null);
    }

    private async Task<ChannelSendResult> SendEmailAsync(MarketingBroadcastJob job, MarketingBroadcastLog log, CancellationToken ct)
    {
        var mailCfg = _providers.Email;
        if (!mailCfg.Enabled || string.IsNullOrWhiteSpace(mailCfg.SmtpHost) || string.IsNullOrWhiteSpace(mailCfg.FromEmail))
            return new ChannelSendResult(false, null, "Email SMTP not enabled/configured in appsettings.json.");

        if (string.IsNullOrWhiteSpace(log.RecipientAddress) || !log.RecipientAddress.Contains('@'))
            return new ChannelSendResult(false, null, "Invalid recipient email address.");

        using var client = new SmtpClient(mailCfg.SmtpHost.Trim(), mailCfg.SmtpPort)
        {
            EnableSsl = mailCfg.UseSsl,
            Credentials = new NetworkCredential(mailCfg.Username, mailCfg.Password)
        };

        var subject = !string.IsNullOrWhiteSpace(job.Subject) ? job.Subject : job.TemplateName;
        using var msg = new MailMessage
        {
            From = new MailAddress(mailCfg.FromEmail.Trim(), mailCfg.FromName),
            Subject = subject,
            Body = log.RenderedMessage,
            IsBodyHtml = false
        };
        msg.To.Add(log.RecipientAddress.Trim());

        Attachment? att = null;
        try
        {
            if (!string.IsNullOrWhiteSpace(job.MediaUrl))
            {
                var rel = job.MediaUrl.TrimStart('/').Replace('/', Path.DirectorySeparatorChar);
                var abs = Path.Combine(_env.WebRootPath ?? "", rel);
                if (File.Exists(abs))
                {
                    att = new Attachment(abs);
                    if (!string.IsNullOrWhiteSpace(job.MediaFileName))
                        att.Name = job.MediaFileName;
                    msg.Attachments.Add(att);
                }
            }

            await client.SendMailAsync(msg, ct);
            return new ChannelSendResult(true, $"SMTP-{Guid.NewGuid():N}", null);
        }
        finally
        {
            att?.Dispose();
        }
    }

    private async Task<ChannelSendResult> SendSmsAsync(MarketingBroadcastJob job, MarketingBroadcastLog log, CancellationToken ct)
    {
        var sms = _providers.Sms;
        if (!sms.Enabled || string.IsNullOrWhiteSpace(sms.ApiUrl) || string.IsNullOrWhiteSpace(sms.AuthKey))
            return new ChannelSendResult(false, null, "SMS gateway not enabled/configured in appsettings.json.");

        var digits = new string((log.RecipientAddress ?? "").Where(char.IsDigit).ToArray());
        if (digits.Length == 10) digits = "91" + digits;
        if (digits.Length < 10)
            return new ChannelSendResult(false, null, "Invalid SMS phone number.");

        var client = _httpClientFactory.CreateClient();
        client.DefaultRequestHeaders.TryAddWithoutValidation("authkey", sms.AuthKey.Trim());

        var payload = new
        {
            sender = sms.SenderId,
            mobiles = digits,
            message = log.RenderedMessage
        };

        var json = JsonSerializer.Serialize(payload);
        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        using var resp = await client.PostAsync(sms.ApiUrl.Trim(), content, ct);
        var respBody = await resp.Content.ReadAsStringAsync(ct);

        if (!resp.IsSuccessStatusCode)
            return new ChannelSendResult(false, null, $"SMS HTTP {(int)resp.StatusCode}: {respBody}");

        return new ChannelSendResult(true, $"SMS-{digits}-{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}", null);
    }
}
