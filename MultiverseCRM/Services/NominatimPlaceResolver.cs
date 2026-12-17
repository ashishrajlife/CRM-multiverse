using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace MultiverseCRM.Services;

public sealed class NominatimPlaceResolver : IPunchLocationResolver
{
    private readonly HttpClient _httpClient;

    public NominatimPlaceResolver(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<string?> ResolvePlaceNameAsync(
        decimal latitude,
        decimal longitude,
        string? existingAddress,
        CancellationToken ct = default)
    {
        if (!string.IsNullOrWhiteSpace(existingAddress) && !LooksLikeCoordinates(existingAddress))
            return existingAddress.Trim();

        if (latitude == 0m && longitude == 0m)
            return string.IsNullOrWhiteSpace(existingAddress) ? "Location not captured" : existingAddress.Trim();

        try
        {
            var latStr = latitude.ToString("0.000000", CultureInfo.InvariantCulture);
            var lonStr = longitude.ToString("0.000000", CultureInfo.InvariantCulture);
            var url = $"reverse?format=jsonv2&lat={latStr}&lon={lonStr}&zoom=18&addressdetails=1";

            var res = await _httpClient.GetFromJsonAsync<NominatimReverseResponse>(url, ct);
            if (res == null)
                return existingAddress?.Trim();

            var a = res.Address;
            if (a != null)
            {
                var parts = new List<string>();
                AddDistinct(parts, a.Amenity ?? a.Building ?? a.Shop ?? a.Office ?? a.HouseNumber);
                AddDistinct(parts, a.Road ?? a.Pedestrian ?? a.Neighbourhood);
                AddDistinct(parts, a.Suburb ?? a.Residential ?? a.Quarter);
                AddDistinct(parts, a.City ?? a.Town ?? a.Municipality ?? a.County);
                AddDistinct(parts, a.State);

                if (parts.Count > 0)
                    return string.Join(", ", parts.Take(4));
            }

            if (!string.IsNullOrWhiteSpace(res.DisplayName))
            {
                var shortParts = res.DisplayName
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Take(4);
                return string.Join(", ", shortParts);
            }
        }
        catch
        {
            // Keep graceful fallback without failing punch reporting
        }

        return string.IsNullOrWhiteSpace(existingAddress) ? "Location unavailable" : existingAddress.Trim();
    }

    private static void AddDistinct(List<string> list, string? val)
    {
        if (string.IsNullOrWhiteSpace(val)) return;
        var trimmed = val.Trim();
        if (!list.Any(x => string.Equals(x, trimmed, StringComparison.OrdinalIgnoreCase)))
            list.Add(trimmed);
    }

    private static bool LooksLikeCoordinates(string text)
    {
        var cleaned = text.Replace("±", "").Replace("m", "").Replace("(", "").Replace(")", "").Trim();
        var parts = cleaned.Split(',', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2) return false;
        return double.TryParse(parts[0].Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out _) &&
               double.TryParse(parts[1].Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out _);
    }

    private sealed class NominatimReverseResponse
    {
        [JsonPropertyName("display_name")]
        public string? DisplayName { get; set; }

        [JsonPropertyName("address")]
        public NominatimAddress? Address { get; set; }
    }

    private sealed class NominatimAddress
    {
        [JsonPropertyName("house_number")]
        public string? HouseNumber { get; set; }

        [JsonPropertyName("building")]
        public string? Building { get; set; }

        [JsonPropertyName("amenity")]
        public string? Amenity { get; set; }

        [JsonPropertyName("shop")]
        public string? Shop { get; set; }

        [JsonPropertyName("office")]
        public string? Office { get; set; }

        [JsonPropertyName("road")]
        public string? Road { get; set; }

        [JsonPropertyName("pedestrian")]
        public string? Pedestrian { get; set; }

        [JsonPropertyName("neighbourhood")]
        public string? Neighbourhood { get; set; }

        [JsonPropertyName("suburb")]
        public string? Suburb { get; set; }

        [JsonPropertyName("residential")]
        public string? Residential { get; set; }

        [JsonPropertyName("quarter")]
        public string? Quarter { get; set; }

        [JsonPropertyName("city")]
        public string? City { get; set; }

        [JsonPropertyName("town")]
        public string? Town { get; set; }

        [JsonPropertyName("municipality")]
        public string? Municipality { get; set; }

        [JsonPropertyName("county")]
        public string? County { get; set; }

        [JsonPropertyName("state")]
        public string? State { get; set; }
    }
}