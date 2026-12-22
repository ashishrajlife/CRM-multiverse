using System.Security.Cryptography;

namespace MultiverseCRM.Services;

/// <summary>
/// Centralized webhook token generator — URL-safe, cryptographically random.
/// Saare webhook tokens yahan se generate hote hain:
///   - Ads (per-ad webhook)
///   - Marketing campaigns (lead capture webhook)
///   - TenantIntegrationConfig (provider-level webhook)
/// </summary>
public static class WebhookTokenService
{
    private const int ByteLength = 24;   // 24 bytes → 32 base64url chars
    private const int MaxLength = 128;   // DB column constraint

    // Token prefixes — purely for debugging/identification in logs.
    // Format: <prefix>_<random>
    public const string AdsPrefix = "ad";
    public const string CampaignPrefix = "camp";
    public const string IntegrationPrefix = "integ";

    /// <summary>
    /// Generates a URL-safe cryptographically-random token (32 chars).
    /// No prefix. Format: [A-Za-z0-9_-]
    /// </summary>
    public static string NewToken()
    {
        Span<byte> bytes = stackalloc byte[ByteLength];
        RandomNumberGenerator.Fill(bytes);
        return Convert.ToBase64String(bytes)
            .Replace("+", "-")
            .Replace("/", "_")
            .TrimEnd('=');
    }

    /// <summary>
    /// Generates a prefixed token for easier identification in logs.
    /// Example: "ad_XyZ123..." for ads, "camp_..." for campaigns.
    /// Prefix is NOT required for security — purely for debugging.
    /// </summary>
    public static string NewToken(string? prefix)
    {
        var token = NewToken();
        if (string.IsNullOrWhiteSpace(prefix)) return token;

        var safePrefix = prefix.Trim().ToLowerInvariant();
        var maxPrefixLen = Math.Min(safePrefix.Length, 16);
        var result = $"{safePrefix[..maxPrefixLen]}_{token}";

        return result.Length > MaxLength ? result[..MaxLength] : result;
    }

    // Convenience methods — explicit intent
    public static string NewAdToken() => NewToken(AdsPrefix);
    public static string NewCampaignToken() => NewToken(CampaignPrefix);
    public static string NewIntegrationToken() => NewToken(IntegrationPrefix);

    /// <summary>
    /// Basic sanity check on token format.
    /// Accepts legacy Guid tokens (32 hex) AND new base64url tokens (with/without prefix).
    /// </summary>
    public static bool IsValidFormat(string? token)
    {
        if (string.IsNullOrWhiteSpace(token)) return false;
        if (token.Length > MaxLength) return false;

        // Allow letters, digits, hyphen, underscore (covers Guid + base64url + prefixed)
        return token.All(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_');
    }

    /// <summary>
    /// Safe short preview for logging (never log full token).
    /// </summary>
    public static string Preview(string? token, int chars = 8)
    {
        if (string.IsNullOrWhiteSpace(token)) return "(none)";
        return token.Length <= chars ? token : token[..chars] + "…";
    }
}