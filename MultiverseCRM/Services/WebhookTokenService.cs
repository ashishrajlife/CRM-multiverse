using System.Security.Cryptography;

namespace MultiverseCRM.Services;

public static class WebhookTokenService
{
    /// <summary>URL-safe unique token (32 chars).</summary>
    public static string NewToken()
    {
        Span<byte> bytes = stackalloc byte[24];
        RandomNumberGenerator.Fill(bytes);
        return Convert.ToBase64String(bytes)
            .Replace("+", "-")
            .Replace("/", "_")
            .TrimEnd('=');
    }
}