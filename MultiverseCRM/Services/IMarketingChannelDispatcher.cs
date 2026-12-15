using Microsoft.Extensions.Options;
using MultiverseCRM.Models;

namespace MultiverseCRM.Services;

public sealed record ChannelSendResult(bool Success, string? ProviderRef, string? ErrorMessage);

public interface IMarketingChannelDispatcher
{
    Task<ChannelSendResult> SendAsync(MarketingBroadcastJob job, MarketingBroadcastLog log, CancellationToken ct);
}

/// <summary>
/// Dev-mode dispatcher: simulates delivery without external API tokens/keys.
/// Swap or extend with LiveGatewayChannelDispatcher once WhatsApp/SMS/SMTP keys are available.
/// </summary>
public sealed class DevSimulatedChannelDispatcher : IMarketingChannelDispatcher
{
    private readonly BroadcastSettings _settings;

    public DevSimulatedChannelDispatcher(IOptions<BroadcastSettings> settings)
    {
        _settings = settings.Value;
    }

    public Task<ChannelSendResult> SendAsync(MarketingBroadcastJob job, MarketingBroadcastLog log, CancellationToken ct)
    {
        var prefix = (job.Channel ?? "M").Trim().FirstOrDefault('M');
        var tag = _settings.DevMode ? "DEV" : "STUB";
        return Task.FromResult(new ChannelSendResult(
            Success: true,
            ProviderRef: $"{tag}-{char.ToUpperInvariant(prefix)}-{log.Id}",
            ErrorMessage: null));
    }
}